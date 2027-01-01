using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Сетевая партия (стадия 3). Все компьютеры ведут одну и ту же партию «игроков за одним компьютером»:
/// хозяин нумерует команды игроков (PlayerCommands) и рассылает их, каждая машина выполняет их по порядку.
/// Старт — снимок партии хозяина в формате сохранения. В начале каждого личного хода машины сверяют
/// контрольную сумму состояния; при расхождении хозяин присылает снимок, и отставшая машина загружает его.
/// Отключение любого игрока заканчивает партию для всех (переподключение — стадия 4).
/// </summary>
public sealed class OnlineMatch : MonoBehaviour
{
    private const string ReadyMessage = "caravan.ready", StartMessage = "caravan.start",
        LoadedMessage = "caravan.loaded", PlayMessage = "caravan.play",
        CommandRequestMessage = "caravan.command-request", CommandMessage = "caravan.command",
        HashMessage = "caravan.hash", ResyncMessage = "caravan.resync", EndMessage = "caravan.end";
    private const int MaxMessageSize = 1 << 20;

    [Serializable] private sealed class StartPacket { public string[] owners; public int sequence; public string snapshot; }
    [Serializable] private sealed class HashPacket { public int turn, seat; public string hash; }
    [Serializable] private sealed class ResyncPacket { public int sequence; public string snapshot; }

    public static OnlineMatch Instance { get; private set; }
    /// <summary>Партия идёт: команды игроков проходят через хозяина.</summary>
    public static bool IsActive => Instance != null && Instance._started;
    public static int LocalSeat => Instance != null ? Instance._localSeat : -1;
    /// <summary>Сейчас ходит игрок этого компьютера (вне сетевой партии — всегда да).</summary>
    public static bool IsLocalTurn => !IsActive || GameManager.Instance == null || GameManager.Instance.ActiveSeat == LocalSeat;
    /// <summary>Снимок старта, полученный клиентом от хозяина; ApplicationFlow загружает его.</summary>
    public CaravanSaveData StartSnapshot { get; private set; }
    public bool ReadyToPlay => _started && !_ending;
    public bool IsEnding => _ending;
    /// <summary>Партия закончилась для всех: причина для экрана главного меню.</summary>
    public static event Action<string> Ended;

    private bool _isHost, _started, _ending;
    private int _localSeat = -1;
    private string[] _owners = Array.Empty<string>();
    private string[] _names = Array.Empty<string>();
    private readonly Dictionary<ulong, int> _clientSeats = new();
    private readonly Dictionary<ulong, string> _waitingClients = new();
    private readonly HashSet<int> _loadedSeats = new();
    private byte[] _startPayload;
    private int _nextSequence = 1;
    private readonly Dictionary<long, string> _hostHashes = new();
    private readonly Dictionary<long, List<(ulong client, string hash)>> _clientHashes = new();
    private readonly HashSet<ulong> _resyncTargets = new();
    private ResyncPacket _pendingResync;
    private NetworkManager _manager;
    private GameManager _game;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { Instance = null; Ended = null; }

    // ─────────────────────────────────────────────────────────────────────
    // Жизненный цикл
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Начало загрузки сетевой партии: регистрирует сообщения до того, как хозяин пришлёт снимок.</summary>
    public static OnlineMatch Begin(bool isHost)
    {
        End();
        PlayerCommands.ResetQueue(0);
        var root = new GameObject("OnlineMatch");
        DontDestroyOnLoad(root);
        Instance = root.AddComponent<OnlineMatch>();
        Instance._isHost = isHost;
        Instance.Register();
        return Instance;
    }

    /// <summary>Выход из партии: снимает маршрут команд и сообщения.</summary>
    public static void End()
    {
        if (Instance == null) return;
        var match = Instance;
        Instance = null;
        match.Release();
        Destroy(match.gameObject);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        Release();
    }

    private void Release()
    {
        _ending = true;
        if (PlayerCommands.Router == Route) PlayerCommands.Router = null;
        PlayerCommands.ResetQueue(0);
        if (_game != null) _game.SeatTurnStarted -= OnSeatTurnStarted;
        Unregister();
    }

    private void Register()
    {
        _manager = NetworkManager.Singleton;
        if (_manager == null || _manager.CustomMessagingManager == null) return;
        var messages = _manager.CustomMessagingManager;
        messages.RegisterNamedMessageHandler(ReadyMessage, OnReady);
        messages.RegisterNamedMessageHandler(StartMessage, OnStart);
        messages.RegisterNamedMessageHandler(LoadedMessage, OnLoaded);
        messages.RegisterNamedMessageHandler(PlayMessage, OnPlay);
        messages.RegisterNamedMessageHandler(CommandRequestMessage, OnCommandRequest);
        messages.RegisterNamedMessageHandler(CommandMessage, OnCommand);
        messages.RegisterNamedMessageHandler(HashMessage, OnHash);
        messages.RegisterNamedMessageHandler(ResyncMessage, OnResync);
        messages.RegisterNamedMessageHandler(EndMessage, OnEnd);
        _manager.OnClientDisconnectCallback += OnClientDisconnected;
    }

    private void Unregister()
    {
        if (_manager == null) return;
        _manager.OnClientDisconnectCallback -= OnClientDisconnected;
        var messages = _manager.CustomMessagingManager;
        if (messages == null) return;
        foreach (var name in new[] { ReadyMessage, StartMessage, LoadedMessage, PlayMessage, CommandRequestMessage, CommandMessage, HashMessage, ResyncMessage, EndMessage })
            messages.UnregisterNamedMessageHandler(name);
    }

    private void Update()
    {
        if (!_started || _ending || _game == null) return;
        if (_pendingResync != null)
        {
            // Снимок загружается в устойчивой фазе: не посреди движения, хода ИИ или паузы.
            if (PlayerCommands.IsReady(_game)) ApplyResync();
            return;
        }
        PlayerCommands.Pump();
        if (_isHost && _resyncTargets.Count > 0 && PlayerCommands.IsReady(_game)) SendResyncs();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Старт
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Хозяин: места по составу комнаты (порядок входа). Возвращает имена мест для новой партии.</summary>
    public IReadOnlyList<string> PrepareHostSeats(IReadOnlyList<OnlineRoom.Member> members)
    {
        _owners = members.Select(member => member.Id).ToArray();
        _names = members.Select(member => member.Name).ToArray();
        _localSeat = Array.IndexOf(_owners, members.First(member => member.IsLocal).Id);
        return _names;
    }

    /// <summary>Хозяин: партия начата, снимок старта готов для клиентов.</summary>
    public void HostStarted(GameManager game, CaravanSaveData snapshot)
    {
        var packet = new StartPacket { owners = _owners, sequence = 0, snapshot = JsonUtility.ToJson(snapshot) };
        _startPayload = Pack(JsonUtility.ToJson(packet));
        Activate(game);
        _loadedSeats.Add(_localSeat);
        foreach (var client in _waitingClients) SendStart(client.Key, client.Value);
        _waitingClients.Clear();
    }

    /// <summary>Клиент: сцена загружена, просим у хозяина снимок старта.</summary>
    public void SendReady()
    {
        string playerId = OnlineRoom.Session?.CurrentPlayer?.Id ?? "";
        Send(ReadyMessage, NetworkManager.ServerClientId, Encoding.UTF8.GetBytes(playerId));
    }

    /// <summary>Клиент: снимок старта загружен в сцену.</summary>
    public void ClientStarted(GameManager game)
    {
        if (_localSeat < 0) throw new InvalidOperationException("В снимке нет места этого игрока.");
        Activate(game);
        Send(LoadedMessage, NetworkManager.ServerClientId, Array.Empty<byte>());
    }

    private void Activate(GameManager game)
    {
        _game = game;
        _game.SeatTurnStarted += OnSeatTurnStarted;
        PlayerCommands.Router = Route;
    }

    private void OnReady(ulong sender, FastBufferReader reader)
    {
        if (!_isHost || _ending || _started || sender == NetworkManager.ServerClientId) return;
        string playerId = Encoding.UTF8.GetString(ReadBytes(reader));
        // Быстрый клиент может запросить снимок ещё до назначения мест на хозяине.
        if (_startPayload == null) _waitingClients[sender] = playerId;
        else SendStart(sender, playerId);
    }

    private void SendStart(ulong sender, string playerId)
    {
        int seat = Array.IndexOf(_owners, playerId);
        if (seat < 0 || seat == _localSeat || _clientSeats.ContainsValue(seat) || _clientSeats.ContainsKey(sender)) return;
        _clientSeats[sender] = seat;
        Send(StartMessage, sender, _startPayload);
    }

    private void OnStart(ulong sender, FastBufferReader reader)
    {
        if (_isHost || _ending || StartSnapshot != null || sender != NetworkManager.ServerClientId) return;
        var packet = JsonUtility.FromJson<StartPacket>(Unpack(ReadBytes(reader)));
        _owners = packet.owners ?? Array.Empty<string>();
        _localSeat = Array.IndexOf(_owners, OnlineRoom.Session?.CurrentPlayer?.Id ?? "");
        // Команды новее снимка уже могли попасть в очередь. Очистка нужна лишь при создании матча.
        PlayerCommands.RewindTo(packet.sequence);
        StartSnapshot = JsonUtility.FromJson<CaravanSaveData>(packet.snapshot);
    }

    // Клиент подтверждает именно восстановление снимка, а не только загрузку сцены.
    private void OnLoaded(ulong sender, FastBufferReader reader)
    {
        if (!_isHost || _ending || _started || !_clientSeats.TryGetValue(sender, out int seat)) return;
        _loadedSeats.Add(seat);
        if (_loadedSeats.Count != _owners.Length) return;
        SendToClients(PlayMessage, Array.Empty<byte>());
        _started = true;
    }

    private void OnPlay(ulong sender, FastBufferReader reader)
    {
        if (!_isHost && !_ending && _game != null && sender == NetworkManager.ServerClientId)
            _started = true;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Команды
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Маршрут команд (PlayerCommands.Router): команду отдаёт только ходящий игрок этого компьютера.</summary>
    private bool Route(PlayerCommand command)
    {
        if (!_started || _ending) return true;
        if (command.seat != _localSeat || _game.ActiveSeat != _localSeat) return true;
        if (_isHost) Accept(command);
        else Send(CommandRequestMessage, NetworkManager.ServerClientId, Encoding.UTF8.GetBytes(JsonUtility.ToJson(command)));
        return true;
    }

    private void OnCommandRequest(ulong sender, FastBufferReader reader)
    {
        if (!_isHost || !ReadyToPlay) return;
        var command = JsonUtility.FromJson<PlayerCommand>(Encoding.UTF8.GetString(ReadBytes(reader)));
        // Хозяин принимает команду только для места, которым управляет отправитель.
        if (command == null || !_clientSeats.TryGetValue(sender, out int seat) || command.seat != seat) return;
        Accept(command);
    }

    /// <summary>Хозяин: номер команды, рассылка клиентам и постановка в свою очередь.</summary>
    private void Accept(PlayerCommand command)
    {
        command.sequence = _nextSequence++;
        command.Target = null;
        SendToClients(CommandMessage, Encoding.UTF8.GetBytes(JsonUtility.ToJson(command)));
        PlayerCommands.Enqueue(command);
    }

    private void OnCommand(ulong sender, FastBufferReader reader)
    {
        if (_isHost || sender != NetworkManager.ServerClientId) return;
        var command = JsonUtility.FromJson<PlayerCommand>(Encoding.UTF8.GetString(ReadBytes(reader)));
        if (command != null) PlayerCommands.Enqueue(command);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Сверка состояния
    // ─────────────────────────────────────────────────────────────────────

    private void OnSeatTurnStarted(int seat)
    {
        if (!_started || _ending) return;
        string hash = StateHash();
        long key = Key(_game.TurnNumber, seat);
        if (_isHost)
        {
            _hostHashes[key] = hash;
            if (_clientHashes.TryGetValue(key, out var waiting))
            {
                foreach (var entry in waiting) Compare(entry.client, hash, entry.hash);
                _clientHashes.Remove(key);
            }
            // Старые записи не нужны: расхождение проверяется в пределах нескольких ходов.
            foreach (var stale in _hostHashes.Keys.Where(value => value < key - 64).ToList()) _hostHashes.Remove(stale);
        }
        else
        {
            var packet = new HashPacket { turn = _game.TurnNumber, seat = seat, hash = hash };
            Send(HashMessage, NetworkManager.ServerClientId, Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet)));
        }
    }

    private void OnHash(ulong sender, FastBufferReader reader)
    {
        if (!_isHost || !_started) return;
        var packet = JsonUtility.FromJson<HashPacket>(Encoding.UTF8.GetString(ReadBytes(reader)));
        long key = Key(packet.turn, packet.seat);
        if (_hostHashes.TryGetValue(key, out var own)) Compare(sender, own, packet.hash);
        else
        {
            if (!_clientHashes.TryGetValue(key, out var list)) _clientHashes[key] = list = new List<(ulong, string)>();
            list.Add((sender, packet.hash));
        }
    }

    private void Compare(ulong client, string host, string other)
    {
        if (host == other) return;
        Debug.LogWarning($"[Онлайн] Состояние игрока {client} разошлось с хозяином; отправляем снимок партии.");
        _resyncTargets.Add(client);
    }

    private void SendResyncs()
    {
        var packet = new ResyncPacket { sequence = PlayerCommands.LastSequence, snapshot = JsonUtility.ToJson(CaptureState()) };
        byte[] payload = Pack(JsonUtility.ToJson(packet));
        foreach (var client in _resyncTargets)
            if (_manager != null && _manager.ConnectedClientsIds.Contains(client)) Send(ResyncMessage, client, payload);
        _resyncTargets.Clear();
    }

    private void OnResync(ulong sender, FastBufferReader reader)
    {
        if (_isHost || sender != NetworkManager.ServerClientId) return;
        _pendingResync = JsonUtility.FromJson<ResyncPacket>(Unpack(ReadBytes(reader)));
    }

    private void ApplyResync()
    {
        var packet = _pendingResync;
        _pendingResync = null;
        var data = JsonUtility.FromJson<CaravanSaveData>(packet.snapshot);
        _game.RestoreSave(data, ApplicationFlow.Instance.Catalog);
        PlayerCommands.RewindTo(packet.sequence);
        Debug.LogWarning($"[Онлайн] Загружен снимок хозяина (команда {packet.sequence}).");
    }

    private CaravanSaveData CaptureState()
    {
        var data = _game.CaptureSave(ApplicationFlow.Instance.Catalog);
        data.savedAt = null;
        return data;
    }

    private string StateHash() => Hash128.Compute(GameSaveService.ComparableJson(CaptureState())).ToString();
    private static long Key(int turn, int seat) => (long)turn * 8 + seat;

    // ─────────────────────────────────────────────────────────────────────
    // Конец партии
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Хозяин сам выходит из партии: остальные узнают причину до закрытия комнаты.</summary>
    public void NotifyLeaving()
    {
        if (_isHost && !_ending) SendToClients(EndMessage, Encoding.UTF8.GetBytes("Хозяин завершил партию."));
        _ending = true;
    }

    private void OnClientDisconnected(ulong client)
    {
        if (!_isHost || _ending || client == NetworkManager.ServerClientId) return;
        string name = _clientSeats.TryGetValue(client, out int seat) && seat < _names.Length ? _names[seat] : "Игрок";
        EndForAll($"Игрок «{name}» отключился.");
    }

    private void EndForAll(string reason)
    {
        if (_ending) return;
        SendToClients(EndMessage, Encoding.UTF8.GetBytes(reason));
        _ending = true;
        Ended?.Invoke(reason);
    }

    private void OnEnd(ulong sender, FastBufferReader reader)
    {
        if (_isHost || sender != NetworkManager.ServerClientId || _ending) return;
        _ending = true;
        Ended?.Invoke(Encoding.UTF8.GetString(ReadBytes(reader)));
    }

    // ─────────────────────────────────────────────────────────────────────
    // Передача
    // ─────────────────────────────────────────────────────────────────────

    private void SendToClients(string message, byte[] payload)
    {
        if (_manager == null || !_manager.IsServer) return;
        var clients = _manager.ConnectedClientsIds.Where(id => id != NetworkManager.ServerClientId).ToList();
        if (clients.Count == 0) return;
        using var writer = Write(payload);
        _manager.CustomMessagingManager.SendNamedMessage(message, clients, writer, NetworkDelivery.ReliableFragmentedSequenced);
    }

    private void Send(string message, ulong client, byte[] payload)
    {
        if (_manager == null || _manager.CustomMessagingManager == null || !_manager.IsListening) return;
        using var writer = Write(payload);
        _manager.CustomMessagingManager.SendNamedMessage(message, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
    }

    private static FastBufferWriter Write(byte[] payload)
    {
        var writer = new FastBufferWriter(payload.Length + 16, Allocator.Temp, MaxMessageSize);
        writer.WriteValueSafe(payload);
        return writer;
    }

    private static byte[] ReadBytes(FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte[] payload);
        return payload;
    }

    // Снимок партии — десятки килобайт JSON; сжатие уменьшает его в несколько раз.
    private static byte[] Pack(string text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            gzip.Write(bytes, 0, bytes.Length);
        }
        return output.ToArray();
    }

    private static string Unpack(byte[] payload)
    {
        using var input = new GZipStream(new MemoryStream(payload), CompressionMode.Decompress);
        using var reader = new StreamReader(input, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
