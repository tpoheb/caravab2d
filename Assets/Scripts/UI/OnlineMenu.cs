using System;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Панель «Сетевая игра» главного меню: создание комнаты, вход по коду друга и ожидание игроков.
/// Загрузку партии по команде хозяина показывает ApplicationFlow, эта панель только скрывается.
/// </summary>
public sealed class OnlineMenu : IDisposable
{
    private const string PlayerNameKey = "Online.PlayerName";
    private const string EntryHint =
        "Партию ведёт компьютер создателя комнаты. Связь идёт через серверы Unity — настраивать роутер не нужно.";

    public GameObject Root { get; }
    private readonly GameObject _entry, _room;
    private readonly TMP_InputField _name, _code;
    private const string CopyLabel = "Копировать";
    private readonly Button _create, _join, _back, _leave, _start, _bots, _difficulty, _copy;
    private int _copyVersion;
    private readonly TMP_Text _entryStatus, _roomCode, _players, _hostNote, _roomStatus;
    private readonly Action _closed;
    private int _botCount = 1;
    private BotDifficulty _botDifficulty = BotDifficulty.Normal;
    private bool _busy;
    private string _roomMessage;

    public OnlineMenu(Transform parent, MenuUIBuilder ui, Action closed)
    {
        _closed = closed;
        Root = MenuUIBuilder.Rect("OnlineMenu", parent, Vector2.zero, Vector2.zero).gameObject;
        MenuUIBuilder.Stretch((RectTransform)Root.transform);
        var panel = ui.Panel("OnlinePanel", Root.transform, Vector2.zero, new Vector2(760, 760));

        // Вход: имя, новая комната или код друга.
        _entry = Section(panel, "EntryView");
        var entry = _entry.transform;
        ui.Label(entry, "Сетевая игра", new Vector2(0, 315), new Vector2(690, 60), 38, gold: true).name = "EntryTitle";
        ui.Label(entry, "Имя в игре", new Vector2(0, 245), new Vector2(580, 36), 20, gold: true).name = "NameCaption";
        _name = ui.Input(entry, "NameInput", "Как вас называть", new Vector2(0, 192), new Vector2(580, 62), 20);
        _name.text = PlayerPrefs.GetString(PlayerNameKey, "");
        _create = ui.Button(entry, "Создать комнату", new Vector2(0, 102), new Vector2(580, 66), Create);
        _create.name = "CreateButton";
        ui.Label(entry, "или войдите по коду друга", new Vector2(0, 25), new Vector2(580, 36), 20, gold: true).name = "JoinCaption";
        _code = ui.Input(entry, "CodeInput", "Код", new Vector2(-150, -42), new Vector2(280, 62), OnlineRoom.CodeLength);
        _code.onValidateInput = (text, index, character) =>
            OnlineRoom.IsCodeCharacter(character) ? char.ToUpperInvariant(character) : '\0';
        _code.onSubmit.AddListener(_ => Join());
        _join = ui.Button(entry, "Войти", new Vector2(150, -42), new Vector2(280, 66), Join);
        _join.name = "JoinButton";
        _entryStatus = ui.Label(entry, EntryHint, new Vector2(0, -160), new Vector2(680, 120), 21);
        _entryStatus.name = "EntryStatus";
        _back = ui.Button(entry, "Назад", new Vector2(0, -300), new Vector2(300, 66), Back);
        _back.name = "BackButton";

        // Комната: код, игроки, настройки хозяина и старт.
        _room = Section(panel, "RoomView");
        var room = _room.transform;
        ui.Label(room, "Комната", new Vector2(0, 315), new Vector2(690, 60), 38, gold: true).name = "RoomTitle";
        _roomCode = ui.Label(room, "", new Vector2(-95, 248), new Vector2(480, 56), 34, gold: true);
        _roomCode.name = "RoomCode";
        _copy = ui.Button(room, CopyLabel, new Vector2(235, 248), new Vector2(200, 56), CopyCode);
        _copy.name = "CopyCodeButton";
        ui.Label(room, $"Сообщите код друзьям. В комнате до {OnlineRoom.MaxPlayers} игроков.", new Vector2(0, 200),
            new Vector2(690, 36), 19).name = "RoomHint";
        _players = ui.Label(room, "", new Vector2(0, 95), new Vector2(620, 170), 24, TextAlignmentOptions.TopLeft);
        _players.name = "PlayerList"; _players.richText = false;
        _bots = ui.Button(room, "", new Vector2(0, -35), new Vector2(580, 60), () =>
        { _botCount = (_botCount + 1) % (ApplicationFlow.MaxBots + 1); RefreshRoom(); });
        _bots.name = "BotCountButton";
        _difficulty = ui.Button(room, "", new Vector2(0, -105), new Vector2(580, 60), () =>
        {
            _botDifficulty = _botDifficulty == BotDifficulty.Easy ? BotDifficulty.Normal :
                _botDifficulty == BotDifficulty.Normal ? BotDifficulty.Hard : BotDifficulty.Easy;
            RefreshRoom();
        });
        _difficulty.name = "BotDifficultyButton";
        _hostNote = ui.Label(room, "Ботов и сложность выбирает хозяин комнаты.\nЖдём, когда он начнёт партию.",
            new Vector2(0, -70), new Vector2(660, 90), 21);
        _hostNote.name = "ClientNote";
        _roomStatus = ui.Label(room, "", new Vector2(0, -190), new Vector2(680, 80), 21, gold: true);
        _roomStatus.name = "RoomStatus";
        _leave = ui.Button(room, "Покинуть", new Vector2(-175, -300), new Vector2(300, 66), Back);
        _leave.name = "LeaveButton";
        _start = ui.Button(room, "Начать", new Vector2(175, -300), new Vector2(300, 66), StartMatch);
        _start.name = "StartButton";

        // Имена объектов английские независимо от текста интерфейса.
        int index = 0;
        foreach (Transform child in Root.GetComponentsInChildren<Transform>(true))
            if (child.name.Any(character => character > 127)) child.name = $"OnlineElement_{index++}";

        OnlineRoom.Changed += OnRoomChanged;
        OnlineRoom.Closed += OnRoomClosed;
        Root.SetActive(false);
    }

    public void Dispose()
    {
        OnlineRoom.Changed -= OnRoomChanged;
        OnlineRoom.Closed -= OnRoomClosed;
    }

    public void Open()
    {
        Root.SetActive(true);
        if (OnlineRoom.IsInRoom) ShowRoom(null);
        else ShowEntry(null);
    }

    /// <summary>Esc и кнопки «Назад»/«Покинуть»: из комнаты — к входу, со входа — в главное меню.</summary>
    public void Back()
    {
        if (_busy) return;
        if (OnlineRoom.IsInRoom) { Leave(); return; }
        Root.SetActive(false);
        _closed?.Invoke();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Действия
    // ─────────────────────────────────────────────────────────────────────

    private async void Create()
    {
        if (_busy) return;
        string playerName = RememberName();
        SetBusy(true, "Создаём комнату…");
        try
        {
            await OnlineRoom.CreateAsync(playerName);
            if (Root != null) ShowRoom(null);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Online] Не удалось создать комнату: " + exception);
            if (Root != null) ShowEntry(OnlineRoom.Describe(exception));
        }
    }

    private async void Join()
    {
        if (_busy || !_entry.activeSelf) return;
        string code = OnlineRoom.NormalizeCode(_code.text);
        if (code.Length == 0) { ShowEntry("Введите код комнаты, который сообщил друг."); Select(_code); return; }
        string playerName = RememberName();
        SetBusy(true, "Входим в комнату " + code + "…");
        try
        {
            await OnlineRoom.JoinAsync(code, playerName);
            if (Root != null) ShowRoom(null);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Online] Не удалось войти в комнату: " + exception);
            if (Root != null) ShowEntry(OnlineRoom.Describe(exception));
        }
    }

    private async void Leave()
    {
        SetBusy(true, "Покидаем комнату…");
        await OnlineRoom.LeaveAsync();
        if (Root != null) ShowEntry(null);
    }

    private async void StartMatch()
    {
        if (_busy || !OnlineRoom.IsHost) return;
        SetBusy(true, "Начинаем партию…");
        try
        {
            await OnlineRoom.StartMatchAsync(_botCount, _botDifficulty);
            // Дальше загрузку показывает ApplicationFlow по событию комнаты.
            if (Root != null) ShowRoom(null);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Online] Не удалось начать партию: " + exception);
            if (Root != null && OnlineRoom.IsInRoom) ShowRoom(OnlineRoom.Describe(exception));
        }
    }

    /// <summary>Код комнаты в системный буфер обмена; друг вставляет его в поле входа через Ctrl+V.</summary>
    private async void CopyCode()
    {
        string code = OnlineRoom.Code;
        if (string.IsNullOrEmpty(code)) return;
        GUIUtility.systemCopyBuffer = code;
        var label = _copy.GetComponentInChildren<TMP_Text>();
        label.text = "Скопировано";
        int version = ++_copyVersion;
        await Task.Delay(1500);
        if (label != null && version == _copyVersion) label.text = CopyLabel;
    }

    private string RememberName()
    {
        string playerName = OnlineRoom.NormalizeName(_name.text);
        _name.text = playerName;
        PlayerPrefs.SetString(PlayerNameKey, playerName);
        PlayerPrefs.Save();
        return playerName;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Отображение
    // ─────────────────────────────────────────────────────────────────────

    private void ShowEntry(string message)
    {
        _busy = false;
        _entry.SetActive(true); _room.SetActive(false);
        _entryStatus.text = message ?? EntryHint;
        RefreshEntry();
        Select(_create);
    }

    private void ShowRoom(string message)
    {
        _busy = false; _roomMessage = message;
        _entry.SetActive(false); _room.SetActive(true);
        RefreshRoom();
        Select(OnlineRoom.IsHost && _start.interactable ? _start : OnlineRoom.IsHost ? _bots : _leave);
    }

    private void SetBusy(bool busy, string message)
    {
        _busy = busy;
        if (_room.activeSelf) { _roomMessage = message; RefreshRoom(); }
        else { _entryStatus.text = message; RefreshEntry(); }
    }

    private void RefreshEntry()
    {
        _create.interactable = _join.interactable = _back.interactable = !_busy;
        _name.interactable = _code.interactable = !_busy;
    }

    private void RefreshRoom()
    {
        var members = OnlineRoom.Members();
        bool host = OnlineRoom.IsHost;
        _roomCode.text = "Код комнаты: " + (OnlineRoom.Code ?? "…");
        _copy.interactable = !string.IsNullOrEmpty(OnlineRoom.Code);
        _players.text = $"Игроки {members.Count} из {OnlineRoom.MaxPlayers}\n" + string.Join("\n",
            members.Select((member, index) => $"{index + 1}. {member.Name}" +
                (member.IsHost ? " — хозяин" : "") + (member.IsLocal ? " (вы)" : "")));

        _bots.gameObject.SetActive(host); _difficulty.gameObject.SetActive(host);
        _start.gameObject.SetActive(host); _hostNote.gameObject.SetActive(!host);
        ((RectTransform)_leave.transform).anchoredPosition = new Vector2(host ? -175 : 0, -300);
        _bots.GetComponentInChildren<TMP_Text>().text = $"Количество ботов: {_botCount}";
        string level = _botDifficulty == BotDifficulty.Easy ? "Лёгкая" :
            _botDifficulty == BotDifficulty.Hard ? "Сложная" : "Обычная";
        _difficulty.GetComponentInChildren<TMP_Text>().text = "Сложность ботов: " + level;
        _bots.interactable = !_busy;
        _difficulty.interactable = !_busy && _botCount > 0;
        _start.interactable = !_busy && members.Count >= 2;
        _leave.interactable = !_busy;
        _roomStatus.text = _roomMessage ?? (host && members.Count < 2 ? "Ждём хотя бы одного игрока, чтобы начать." : "");
    }

    private void OnRoomChanged()
    {
        if (Root != null && Root.activeSelf && _room.activeSelf) RefreshRoom();
    }

    private void OnRoomClosed(string reason)
    {
        if (Root != null && Root.activeSelf) ShowEntry(reason);
    }

    private static GameObject Section(Transform parent, string name)
    {
        var rect = MenuUIBuilder.Rect(name, parent, Vector2.zero, Vector2.zero);
        MenuUIBuilder.Stretch(rect);
        return rect.gameObject;
    }

    private static void Select(Selectable target)
    {
        if (target != null && target.gameObject.activeInHierarchy) EventSystem.current?.SetSelectedGameObject(target.gameObject);
    }
}
