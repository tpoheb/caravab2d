using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Сетевая комната: создание с кодом, вход по коду, список игроков и общий старт партии.
/// Партию запускает компьютер хозяина комнаты; соединение идёт через серверы Unity, порты открывать не нужно.
/// Стадия 1: все участники загружают игровую сцену вместе, но каждый играет свою локальную партию.
/// </summary>
public static class OnlineRoom
{
    public const int MaxPlayers = 4;
    public const int CodeLength = 6;
    private const string SessionType = "caravan-room";
    private const string NameKey = "name";
    private const string SettingsMessage = "caravan.match-settings";
    private const string DefaultName = "Торговец";

    public readonly struct Member
    {
        public readonly string Id, Name;
        public readonly bool IsHost, IsLocal;
        public Member(string id, string name, bool isHost, bool isLocal) { Id = id; Name = name; IsHost = isHost; IsLocal = isLocal; }
    }

    public readonly struct MatchSettings
    {
        public readonly int Bots;
        public readonly BotDifficulty Difficulty;
        public MatchSettings(int bots, BotDifficulty difficulty) { Bots = bots; Difficulty = difficulty; }
    }

    public static ISession Session { get; private set; }
    public static bool IsInRoom => Session != null;
    public static bool IsHost => Session != null && Session.IsHost;
    /// <summary>Игровая сцена загружается или открыта по команде комнаты. Сохранения в этом режиме отключены.</summary>
    public static bool IsInMatch { get; private set; }
    public static string Code => Session?.Code;
    /// <summary>Боты и сложность, выбранные хозяином. Клиенты получают их сообщением перед загрузкой сцены.</summary>
    public static MatchSettings Settings { get; private set; }

    /// <summary>Изменился состав игроков или свойства комнаты.</summary>
    public static event Action Changed;
    /// <summary>Комната потеряна не по желанию игрока; аргумент — текст для игрока.</summary>
    public static event Action<string> Closed;
    /// <summary>Комната начала загрузку игровой сцены на этом компьютере (у хозяина и у клиентов).</summary>
    public static event Action<AsyncOperation> MatchLoadStarted;

    private static NetworkManager _hookedManager;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Session = null; IsInMatch = false; Settings = default; _hookedManager = null;
        Changed = null; Closed = null; MatchLoadStarted = null;
        Application.quitting -= OnQuitting;
        Application.quitting += OnQuitting;
    }

    // Запрос выхода успевает уйти не всегда; иначе сервис сам удалит игрока по тайм-ауту.
    private static void OnQuitting()
    {
        if (Session != null) _ = LeaveAsync();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Вход и выход
    // ─────────────────────────────────────────────────────────────────────

    public static async Task CreateAsync(string playerName)
    {
        RequireOutsideRoom();
        await PrepareAsync();
        var options = new SessionOptions
        {
            Type = SessionType,
            MaxPlayers = MaxPlayers,
            // Комната не видна в списках: в неё входят только по коду.
            IsPrivate = true,
            PlayerProperties = PlayerProperties(playerName),
        }.WithRelayNetwork();
        Attach(await MultiplayerService.Instance.CreateSessionAsync(options));
    }

    public static async Task JoinAsync(string code, string playerName)
    {
        RequireOutsideRoom();
        code = NormalizeCode(code);
        if (code.Length == 0) throw new ArgumentException("Введите код комнаты.");
        await PrepareAsync();
        var options = new JoinSessionOptions { Type = SessionType, PlayerProperties = PlayerProperties(playerName) };
        Attach(await MultiplayerService.Instance.JoinSessionByCodeAsync(code, options));
    }

    /// <summary>Выход по желанию игрока. Хозяин закрывает комнату для всех. Не бросает исключений.</summary>
    public static async Task LeaveAsync()
    {
        var session = Session;
        if (session == null) return;
        Detach();
        try
        {
            if (session.IsHost) await session.AsHost().DeleteAsync();
            else await session.LeaveAsync();
        }
        catch (Exception exception) { Debug.LogWarning("[Online] Комната закрыта с ошибкой: " + exception.Message); }
        finally { OnlineNetwork.ShutdownIfRunning(); }
    }

    private static async Task PrepareAsync()
    {
        await OnlineServices.EnsureSignedInAsync();
        HookNetwork(OnlineNetwork.EnsureNetworkManager());
        // Комната того же типа, оставшаяся от прерванной попытки, не даст создать или найти новую.
        foreach (var stale in MultiplayerService.Instance.Sessions.Values.Where(value => value.Type == SessionType).ToList())
        {
            try { await stale.LeaveAsync(); }
            catch (Exception exception) { Debug.LogWarning("[Online] Не удалось покинуть старую комнату: " + exception.Message); }
        }
    }

    private static void RequireOutsideRoom()
    {
        if (Session != null) throw new InvalidOperationException("Вы уже находитесь в комнате.");
    }

    // ─────────────────────────────────────────────────────────────────────
    // Старт партии
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Хозяин закрывает вход в комнату и загружает игровую сцену у всех участников.</summary>
    public static async Task StartMatchAsync(int bots, BotDifficulty difficulty)
    {
        if (!IsHost) throw new InvalidOperationException("Начать партию может только хозяин комнаты.");
        if (IsInMatch) return;
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || manager.SceneManager == null)
            throw new InvalidOperationException("Сетевое соединение ещё не готово. Попробуйте через пару секунд.");
        if (Session.PlayerCount < 2) throw new InvalidOperationException("Для сетевой партии нужен хотя бы ещё один игрок.");
        if (manager.ConnectedClientsIds.Count < Session.PlayerCount)
            throw new InvalidOperationException("Не все игроки подключились. Подождите пару секунд.");

        var host = Session.AsHost();
        host.IsLocked = true;
        await host.SavePropertiesAsync();
        if (Session == null || !Session.IsHost) throw new InvalidOperationException("Комната закрыта.");

        Settings = new MatchSettings(bots, difficulty);
        // Тот же канал доставки, что у событий сцен: клиент получит настройки раньше команды загрузки.
        using (var writer = new FastBufferWriter(sizeof(int) * 2, Allocator.Temp))
        {
            writer.WriteValueSafe(bots);
            writer.WriteValueSafe((int)difficulty);
            manager.CustomMessagingManager.SendNamedMessageToAll(SettingsMessage, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        var status = manager.SceneManager.LoadScene(ApplicationFlow.GameSceneName, LoadSceneMode.Single);
        if (status == SceneEventProgressStatus.Started) return;
        host.IsLocked = false;
        try { await host.SavePropertiesAsync(); } catch (Exception exception) { Debug.LogWarning("[Online] " + exception.Message); }
        throw new InvalidOperationException("Не удалось начать загрузку партии: " + status + ".");
    }

    // ─────────────────────────────────────────────────────────────────────
    // Состояние для интерфейса
    // ─────────────────────────────────────────────────────────────────────

    public static IReadOnlyList<Member> Members()
    {
        var members = new List<Member>();
        if (Session == null) return members;
        string localId = Session.CurrentPlayer?.Id;
        foreach (var player in Session.Players)
            members.Add(new Member(player.Id, NameOf(player), player.Id == Session.Host, player.Id == localId));
        return members;
    }

    /// <summary>Код комнаты: латинские буквы и цифры в верхнем регистре.</summary>
    public static string NormalizeCode(string code) =>
        new string((code ?? "").Where(IsCodeCharacter).Select(char.ToUpperInvariant).ToArray());

    public static bool IsCodeCharacter(char character) =>
        character < 128 && char.IsLetterOrDigit(character);

    public static string NormalizeName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length > 20) name = name.Substring(0, 20).Trim();
        return name.Length == 0 ? DefaultName : name;
    }

    /// <summary>Понятный игроку текст ошибки сетевой операции.</summary>
    public static string Describe(Exception exception)
    {
        if (exception is AggregateException aggregate && aggregate.InnerException != null) exception = aggregate.InnerException;
        if (exception is SessionException session)
        {
            switch (session.Error)
            {
                case SessionError.SessionNotFound:
                case SessionError.InvalidSessionIdentifier:
                case SessionError.SessionDeleted:
                    return "Комната с таким кодом не найдена.";
                case SessionError.Forbidden:
                    return "В комнату нельзя войти: она заполнена или партия уже началась.";
                case SessionError.RateLimitExceeded:
                    return "Слишком много запросов. Подождите несколько секунд.";
                case SessionError.NetworkSetupFailed:
                case SessionError.NetworkManagerStartFailed:
                    return "Не удалось установить соединение с другими игроками.";
            }
            return "Сетевая ошибка: " + session.Message;
        }
        if (exception is ServicesInitializationException || exception is RequestFailedException)
            return "Нет связи с сетевыми службами Unity: " + exception.Message;
        if (exception is ArgumentException || exception is InvalidOperationException) return exception.Message;
        return "Сетевая ошибка: " + exception.Message;
    }

    private static Dictionary<string, PlayerProperty> PlayerProperties(string playerName) =>
        new Dictionary<string, PlayerProperty>
        {
            [NameKey] = new PlayerProperty(NormalizeName(playerName), VisibilityPropertyOptions.Member),
        };

    private static string NameOf(IReadOnlyPlayer player) =>
        player.Properties != null && player.Properties.TryGetValue(NameKey, out var property) &&
        !string.IsNullOrWhiteSpace(property?.Value) ? property.Value : DefaultName;

    // ─────────────────────────────────────────────────────────────────────
    // События комнаты и сети
    // ─────────────────────────────────────────────────────────────────────

    private static void Attach(ISession session)
    {
        Session = session; IsInMatch = false;
        session.Changed += RaiseChanged;
        session.PlayerJoined += OnPlayerEvent;
        session.PlayerHasLeft += OnPlayerEvent;
        session.PlayerPropertiesChanged += RaiseChanged;
        session.SessionHostChanged += OnHostChanged;
        session.Deleted += OnDeleted;
        session.RemovedFromSession += OnRemoved;
        session.StateChanged += OnStateChanged;
        GameLog.Info($"[Online] Комната {session.Code}: {(session.IsHost ? "хозяин" : "участник")}, игроков {session.PlayerCount}.");
        RaiseChanged();
    }

    private static void Detach()
    {
        var session = Session;
        if (session == null) return;
        session.Changed -= RaiseChanged;
        session.PlayerJoined -= OnPlayerEvent;
        session.PlayerHasLeft -= OnPlayerEvent;
        session.PlayerPropertiesChanged -= RaiseChanged;
        session.SessionHostChanged -= OnHostChanged;
        session.Deleted -= OnDeleted;
        session.RemovedFromSession -= OnRemoved;
        session.StateChanged -= OnStateChanged;
        Session = null; IsInMatch = false;
    }

    private static void RaiseChanged() => Changed?.Invoke();
    private static void OnPlayerEvent(string playerId) => RaiseChanged();
    private static void OnDeleted() => Lose("Хозяин закрыл комнату.");
    private static void OnRemoved() => Lose("Вы больше не участник этой комнаты.");

    // Партию ведёт компьютер хозяина; передача этой роли другому игроку не поддерживается.
    private static void OnHostChanged(string hostId) => Lose("Хозяин покинул комнату.");

    private static void OnStateChanged(SessionState state)
    {
        if (state == SessionState.Disconnected || state == SessionState.Deleted)
            Lose("Связь с комнатой потеряна.");
    }

    /// <summary>Комната потеряна: освобождаем её, останавливаем сеть и сообщаем интерфейсу.</summary>
    private static void Lose(string reason)
    {
        var session = Session;
        if (session == null) return;
        Detach();
        Debug.LogWarning("[Online] " + reason);
        _ = LeaveLostAsync(session);
        Closed?.Invoke(reason);
    }

    private static async Task LeaveLostAsync(ISession session)
    {
        try { await session.LeaveAsync(); }
        catch (Exception exception) { GameLog.Info("[Online] Выход из потерянной комнаты: " + exception.Message); }
        finally { OnlineNetwork.ShutdownIfRunning(); }
    }

    private static void HookNetwork(NetworkManager manager)
    {
        if (_hookedManager == manager) return;
        _hookedManager = manager;
        manager.OnClientStarted += OnNetworkStarted;
        manager.OnClientStopped += OnNetworkStopped;
    }

    private static void OnNetworkStarted()
    {
        // SceneManager и CustomMessagingManager создаются заново при каждом запуске сети.
        var manager = NetworkManager.Singleton;
        if (manager == null) return;
        manager.SceneManager.OnSceneEvent += OnSceneEvent;
        manager.CustomMessagingManager.RegisterNamedMessageHandler(SettingsMessage, OnSettingsMessage);
    }

    private static void OnNetworkStopped(bool wasHost)
    {
        // Свой выход уже отсоединил комнату; сюда доходит только неожиданная остановка.
        Lose(wasHost ? "Сетевая игра остановлена." : "Связь с хозяином партии потеряна.");
    }

    private static void OnSettingsMessage(ulong senderId, FastBufferReader reader)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || manager.IsServer || senderId != NetworkManager.ServerClientId) return;
        reader.ReadValueSafe(out int bots);
        reader.ReadValueSafe(out int difficulty);
        Settings = new MatchSettings(Mathf.Clamp(bots, 0, ApplicationFlow.MaxBots),
            Enum.IsDefined(typeof(BotDifficulty), difficulty) ? (BotDifficulty)difficulty : BotDifficulty.Normal);
    }

    private static void OnSceneEvent(SceneEvent sceneEvent)
    {
        var manager = NetworkManager.Singleton;
        if (Session == null || manager == null) return;
        if (sceneEvent.SceneEventType != SceneEventType.Load || sceneEvent.ClientId != manager.LocalClientId) return;
        if (sceneEvent.SceneName != ApplicationFlow.GameSceneName) return;
        IsInMatch = true;
        MatchLoadStarted?.Invoke(sceneEvent.AsyncOperation);
    }
}
