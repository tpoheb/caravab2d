using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Главное меню, асинхронная загрузка, настройки и переходы из партии.</summary>
[DefaultExecutionOrder(-200)]
public sealed partial class ApplicationFlow : MonoBehaviour
{
    public const string GameSceneName = "TabletopCameraStudy";
    public static ApplicationFlow Instance { get; private set; }
    [SerializeField] private Texture2D _background;
    [SerializeField] private TMP_FontAsset _font;
    [SerializeField] private Sprite _buttonSprite;
    [SerializeField] private SaveGameCatalog _catalog;
    public SaveGameCatalog Catalog => _catalog;
    public bool IsBusy { get; private set; }
    public bool IsRestoring { get; private set; }
    /// <summary>Меню загружает игровую сцену и само вызовет BeginNewGame или Restore у GameSceneBootstrap.</summary>
    public bool IsLoadingSession { get; private set; }
    public bool HasOverlay => _canvasRoot != null && _canvasRoot.activeSelf;
    public bool BlocksPauseInput => HasOverlay || _escapeConsumedFrame == Time.frameCount;
    private GameObject _canvasRoot, _main, _loading, _dialog, _events;
    private MenuUIBuilder _ui;
    private SettingsMenu _settings;
    private RawImage _art;
    private Image _progress;
    private TMP_Text _loadingText, _saveText, _message;
    private Button _continue, _newGame, _dialogAccept, _dialogCancel;
    private Action _accept, _cancel;
    private string _lastSaveError;
    private bool _settingsFromGame;
    private GameObject _previousSelection;
    private float _aspect;
    private Sprite _progressSprite;
    private int _escapeConsumedFrame = -1;
    public const int MaxBots = 5;
    public int RequestedBotCount { get; private set; } = -1;
    public BotDifficulty RequestedDifficulty { get; private set; } = BotDifficulty.Normal;
    public TraderProfile[] RequestedProfiles { get; private set; }
    private GameObject _newGameSetup;
    private Button _botCountButton, _botDifficultyButton, _startGame, _seatCountButton;
    private TMP_Text _botDescription, _seatHint;
    private int _selectedBotCount = 1;
    private BotDifficulty _selectedDifficulty = BotDifficulty.Normal;
    // Игроки за одним компьютером: имена запоминаются между партиями. Проверки редактора пишут в свой ключ.
    private static string SeatNamesKey => (GameSettings.OverrideKey ?? "Caravan") + ".SeatNames";
    private int _selectedSeatCount = 1;
    private TMP_InputField[] _seatNameInputs;
    /// <summary>Имена игроков новой партии за этим компьютером; null — один игрок.</summary>
    public string[] RequestedSeatNames { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this; DontDestroyOnLoad(gameObject);
        GameSettings.Load(); BuildUI(); SubscribeOnline();
    }
    private void Start()
    {
        if (SceneManager.GetActiveScene().name == "MainMenu") ShowMainMenu();
        else _canvasRoot.SetActive(false);
    }
    private void Update()
    {
        // Кадрирование сохраняет пропорции иллюстрации на любом экране.
        float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
        if (!Mathf.Approximately(aspect, _aspect))
        {
            _aspect = aspect;
            float artAspect = (float)_background.width / _background.height;
            float width = Mathf.Min(1, aspect / artAspect), height = Mathf.Min(1, artAspect / aspect);
            _art.uvRect = new Rect((1 - width) / 2, (1 - height) / 2, width, height);
        }
        if (!HasOverlay || IsBusy || Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
        _escapeConsumedFrame = Time.frameCount;
        if (_settings.Root.activeSelf) _settings.Close();
        else if (_dialog.activeSelf) CancelDialog();
        else if (_newGameSetup.activeSelf) ShowMainMenu();
        else if (_online.Root.activeSelf) _online.Back();
    }
    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null; UnsubscribeOnline();
        if (_progressSprite != null) Destroy(_progressSprite);
    }

    public void ShowMainMenu()
    {
        IsBusy = false; IsRestoring = false; IsLoadingSession = false; _settingsFromGame = false;
        _newGameSetup.SetActive(false); _online.Root.SetActive(false);
        Time.timeScale = 1; AudioListener.pause = false;
        _canvasRoot.SetActive(true); _main.SetActive(true); _loading.SetActive(false); _dialog.SetActive(false);
        _settings.Root.SetActive(false); _art.gameObject.SetActive(true);
        _events.SetActive(true); RefreshContinue(); Select(_continue.interactable ? _continue : _newGame);
    }
    private void RefreshContinue()
    {
        bool exists = GameSaveService.TryRead(out var data, out var error);
        bool finished = exists && (data.phase == GameState.GameOver || data.money <= 0);
        exists &= !finished;
        _continue.interactable = exists;
        if (exists)
        {
            string date = DateTime.TryParse(data.savedAt, out var parsed) ? parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "";
            _saveText.text = $"Автосохранение · ход {data.turn}\n{date}";
        }
        else _saveText.text = error == null ? "Ваше путешествие начинается здесь" : "Сохранение недоступно. Можно начать новую игру.";
        if (_lastSaveError != null) _saveText.text = _lastSaveError;
        else if (_notice != null) _saveText.text = _notice;
        else if (finished) _saveText.text = "Путешествие завершено. Начните новую игру.";
    }
    public void RequestNewGame()
    {
        if (IsBusy || _dialog.activeSelf) return;
        _notice = null;
        _main.SetActive(false); _newGameSetup.SetActive(true);
        UIAudioService.Play(UIAudioCue.Open);
        RefreshNewGameSetup(); Select(_botCountButton);
    }
    public void ConfirmNewGame()
    {
        if (IsBusy || !_newGameSetup.activeSelf || _dialog.activeSelf) return;
        if (GameSaveService.TryRead(out var data, out _) && data.phase != GameState.GameOver && data.money > 0)
            ShowDialog("Начать новое путешествие?\nТекущее автосохранение будет заменено.", "Новая игра", "Отмена",
                () => StartCoroutine(LoadGame(false)), () => Select(_startGame));
        else StartCoroutine(LoadGame(false));
    }
    public void ContinueGame()
    {
        if (!IsBusy && GameSaveService.TryRead(out var data, out _) &&
            data.phase != GameState.GameOver && data.money > 0)
        { _notice = null; StartCoroutine(LoadGame(true)); }
    }

    private IEnumerator LoadGame(bool resume)
    {
        CaravanSaveData saved = null;
        if (resume && !GameSaveService.TryRead(out saved, out var readError))
        { _lastSaveError = readError; RefreshContinue(); yield break; }
        string setupError = null;
        try
        {
            RequestedBotCount = resume ? saved.traders.Count : _selectedBotCount;
            RequestedDifficulty = resume ? saved.botDifficulty : _selectedDifficulty;
            RequestedProfiles = resume ? saved.traders.Select(trader => _catalog.Get<TraderProfile>(trader.profile)).ToArray() : null;
            RequestedSeatNames = resume ? null : SelectedSeatNames();
            if (resume && (RequestedProfiles.Any(profile => profile == null) ||
                !Enum.IsDefined(typeof(BotDifficulty), RequestedDifficulty)))
                throw new InvalidOperationException("Не удалось восстановить настройки ботов.");
        }
        catch (Exception exception) { setupError = exception.Message; }
        if (setupError != null)
        { _lastSaveError = setupError; ShowMainMenu(); yield break; }
        IsRestoring = true; IsLoadingSession = true;
        BeginLoading(resume ? "Возвращаемся к каравану…" : "Собираем караван…");
        _events.SetActive(false);
        yield return LoadScene(GameSceneName);
        // Сцена сообщает о готовности сама: системы связаны и боты созданы в GameSceneBootstrap.Start.
        float deadline = Time.realtimeSinceStartup + 30;
        while (!IsGameSceneReady() && Time.realtimeSinceStartup < deadline)
            yield return null;
        string error = null;
        try
        {
            var bootstrap = GameSceneBootstrap.Instance;
            if (bootstrap == null) throw new InvalidOperationException("Сцена игры не готова.");
            if (bootstrap.InitializationError != null) throw new InvalidOperationException(bootstrap.InitializationError);
            if (!bootstrap.IsInitialized) throw new InvalidOperationException("Сцена игры не готова.");
            if (AITurnManager.Instance == null || !AITurnManager.Instance.IsReady ||
                AITurnManager.Instance.AiTraders.Count != RequestedBotCount)
                throw new InvalidOperationException("Не удалось создать выбранное количество ботов.");
            if (resume) bootstrap.Restore(saved, _catalog);
            else bootstrap.BeginNewGame(RequestedSeatNames);
        }
        catch (Exception exception)
        {
            error = (resume ? "Не удалось продолжить партию: " : "Не удалось начать партию: ") + exception.Message;
            Debug.LogWarning(error);
        }
        IsLoadingSession = false;
        if (error != null)
        {
            // Не оставляем частично восстановленную партию доступной для игры.
            yield return LoadScene("MainMenu");
            _lastSaveError = error; ShowMainMenu(); yield break;
        }
        IsRestoring = false;
        if (!resume) NotifySaveResult(GameSaveService.TrySave(out error), error);
        _progress.fillAmount = 1; _loadingText.text = "Караван готов";
        yield return null;
        IsBusy = false; _canvasRoot.SetActive(false);
        if (_lastSaveError != null) ShowSaveFailure(false);
    }
    private static bool IsGameSceneReady()
    {
        var bootstrap = GameSceneBootstrap.Instance;
        return bootstrap != null && (bootstrap.IsInitialized || bootstrap.InitializationError != null);
    }

    private IEnumerator LoadScene(string name)
    {
        float started = Time.realtimeSinceStartup;
        var operation = SceneManager.LoadSceneAsync(name);
        operation.allowSceneActivation = false;
        while (operation.progress < .9f || Time.realtimeSinceStartup - started < .65f)
        { _progress.fillAmount = operation.progress; yield return null; }
        _progress.fillAmount = .9f; operation.allowSceneActivation = true;
        while (!operation.isDone) yield return null;
    }

    public void OpenSettings()
    {
        if (IsBusy) return;
        _settingsFromGame = GameManager.Instance != null &&
            GameManager.Instance.gameObject.scene == SceneManager.GetActiveScene();
        _previousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        _canvasRoot.SetActive(true); _main.SetActive(false); _loading.SetActive(false); _dialog.SetActive(false);
        _art.gameObject.SetActive(!_settingsFromGame);
        _settings.Open(() =>
        {
            if (_settingsFromGame) { _canvasRoot.SetActive(false); EventSystem.current?.SetSelectedGameObject(_previousSelection); }
            else { _main.SetActive(true); Select(_newGame); }
        });
    }
    public void LeaveGame(bool quit)
    {
        if (IsBusy) return;
        // Сетевая партия не сохраняется: выход только покидает комнату.
        StartCoroutine(GameManager.IsOnlineSession ? LeaveOnlineMatch(quit) : SaveAndLeave(quit));
    }
    private IEnumerator SaveAndLeave(bool quit)
    {
        BeginLoading("Сохраняем путешествие…");
        // Середина хода ИИ не является снимком целого мира. Заканчиваем очередь под экраном загрузки.
        PauseMenuController.Instance?.Resume();
        EventSystem.current?.SetSelectedGameObject(null);
        float deadline = Time.realtimeSinceStartup + 30;
        while (GameManager.Instance != null && !GameManager.Instance.CanSave && Time.realtimeSinceStartup < deadline) yield return null;
        bool saved = GameSaveService.TrySave(out var error); NotifySaveResult(saved, error);
        if (!saved) { IsBusy = false; ShowSaveFailure(quit); yield break; }
        if (quit) { QuitApplication(); yield break; }
        yield return LoadScene("MainMenu"); ShowMainMenu();
    }
    private void ShowSaveFailure(bool quit)
    {
        _canvasRoot.SetActive(true); _main.SetActive(false); _loading.SetActive(false); _art.gameObject.SetActive(false);
        PauseMenuController.Instance?.Pause();
        ShowDialog(_lastSaveError + "\nПартия остаётся открытой.", "Повторить", "Остаться",
            () => LeaveGame(quit), () => { _canvasRoot.SetActive(false); PauseMenuController.Instance?.Pause(); });
    }
    public void NotifySaveResult(bool success, string error) => _lastSaveError = success ? null : error;
    public void QuitFromMenu() { if (!IsBusy) QuitApplication(); }
    private static void QuitApplication()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
    private void BeginLoading(string text)
    {
        _newGameSetup.SetActive(false); _online.Root.SetActive(false);
        IsBusy = true; _canvasRoot.SetActive(true); _main.SetActive(false); _dialog.SetActive(false);
        _settings.Root.SetActive(false); _art.gameObject.SetActive(true); _loading.SetActive(true);
        _loadingText.text = text; _progress.fillAmount = 0;
        EventSystem.current?.SetSelectedGameObject(null);
    }
    private void ShowDialog(string text, string accept, string cancel, Action action, Action canceled)
    {
        _message.text = text; _dialogAccept.GetComponentInChildren<TMP_Text>().text = accept;
        _dialogCancel.GetComponentInChildren<TMP_Text>().text = cancel;
        _accept = action; _cancel = canceled; _dialog.SetActive(true); Select(_dialogCancel);
        UIAudioService.Play(UIAudioCue.Open);
        _dialogCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = _dialogAccept, selectOnRight = _dialogAccept };
        _dialogAccept.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = _dialogCancel, selectOnRight = _dialogCancel };
    }
    private void CancelDialog() { UIAudioService.SetPanelActive(_dialog, false); var action = _cancel; _cancel = null; _accept = null; action?.Invoke(); }
    private static void Select(Button button) => EventSystem.current?.SetSelectedGameObject(button.gameObject);

    private void BuildUI()
    {
        _events = new GameObject("Ввод главного меню");
        _events.SetActive(false); _events.transform.SetParent(transform, false);
        _events.AddComponent<EventSystem>(); _events.AddComponent<InputSystemUIInputModule>();
        _canvasRoot = new GameObject("Главное меню — Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvasRoot.transform.SetParent(transform, false);
        var canvas = _canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 3000;
        var scaler = _canvasRoot.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = .5f;
        _ui = new MenuUIBuilder(_font, _buttonSprite);
        var artRect = MenuUIBuilder.Rect("Караван на закате", _canvasRoot.transform, Vector2.zero, Vector2.zero);
        MenuUIBuilder.Stretch(artRect); _art = artRect.gameObject.AddComponent<RawImage>(); _art.texture = _background;
        var shade = MenuUIBuilder.Image("Затемнение", _canvasRoot.transform, Vector2.zero, Vector2.zero, new Color(.03f, .02f, .01f, .3f));
        MenuUIBuilder.Stretch(shade.rectTransform);
        _main = MenuUIBuilder.Rect("Главное меню", _canvasRoot.transform, Vector2.zero, Vector2.zero).gameObject;
        MenuUIBuilder.Stretch((RectTransform)_main.transform);
        Title(_main.transform);
        var panel = _ui.Panel("Дорога зовёт", _main.transform, new Vector2(0, -122), new Vector2(490, 548));
        _continue = _ui.Button(panel, "Продолжить", new Vector2(0, 176), new Vector2(410, 66), ContinueGame);
        _newGame = _ui.Button(panel, "Новая игра", new Vector2(0, 93), new Vector2(410, 66), RequestNewGame);
        _ui.Button(panel, "Сетевая игра", new Vector2(0, 10), new Vector2(410, 66), OpenOnline).name = "OnlineGameButton";
        _ui.Button(panel, "Настройки", new Vector2(0, -73), new Vector2(410, 66), OpenSettings);
        _ui.Button(panel, "Выйти", new Vector2(0, -156), new Vector2(410, 66), QuitFromMenu);
        _saveText = _ui.Label(panel, "", new Vector2(0, -232), new Vector2(450, 60), 18, gold: true);
        _ui.Label(_main.transform, "КАРАВАНЫ · ТОРГОВЛЯ · ПРИКЛЮЧЕНИЯ", new Vector2(0, -470), new Vector2(1400, 45), 21, gold: true);
        _loading = MenuUIBuilder.Rect("Загрузка", _canvasRoot.transform, Vector2.zero, Vector2.zero).gameObject;
        MenuUIBuilder.Stretch((RectTransform)_loading.transform); Title(_loading.transform);
        var loadingPanel = _ui.Panel("Сборы в дорогу", _loading.transform, new Vector2(0, -370), new Vector2(980, 200));
        _loadingText = _ui.Label(loadingPanel, "Собираем караван…", new Vector2(0, 55), new Vector2(900, 45), 27);
        var track = MenuUIBuilder.Image("Прогресс", loadingPanel, Vector2.zero, new Vector2(860, 12), new Color(.3f, .24f, .16f));
        _progress = MenuUIBuilder.Image("Загрузка сцены", track.transform, Vector2.zero, Vector2.zero, MenuUIBuilder.Gold);
        _progressSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), new Vector2(.5f, .5f));
        _progress.sprite = _progressSprite;
        MenuUIBuilder.Stretch(_progress.rectTransform); _progress.type = Image.Type.Filled; _progress.fillMethod = Image.FillMethod.Horizontal; _progress.fillAmount = 0;
        _ui.Label(loadingPanel, "Каждая дорога — новая история.", new Vector2(0, -55), new Vector2(900, 45), 20, gold: true);
        BuildNewGameSetup();
        _online = new OnlineMenu(_canvasRoot.transform, _ui, ShowMainMenu);
        _settings = new SettingsMenu(_canvasRoot.transform, _ui);
        _dialog = MenuUIBuilder.Rect("Подтверждение", _canvasRoot.transform, Vector2.zero, Vector2.zero).gameObject;
        MenuUIBuilder.Stretch((RectTransform)_dialog.transform);
        var blocker = _dialog.AddComponent<Image>(); blocker.color = new Color(0, 0, 0, .7f);
        var dialogPanel = _ui.Panel("Решение", _dialog.transform, Vector2.zero, new Vector2(760, 340));
        _message = _ui.Label(dialogPanel, "", new Vector2(0, 60), new Vector2(690, 155), 27);
        _dialogCancel = _ui.Button(dialogPanel, "Отмена", new Vector2(-175, -85), new Vector2(300, 65), CancelDialog);
        _dialogAccept = _ui.Button(dialogPanel, "Подтвердить", new Vector2(175, -85), new Vector2(300, 65),
            () => { _dialog.SetActive(false); var action = _accept; _accept = null; _cancel = null; action?.Invoke(); });
        _dialog.SetActive(false); _loading.SetActive(false);
    }
    private void BuildNewGameSetup()
    {
        _newGameSetup = MenuUIBuilder.Rect("NewGameSetup", _canvasRoot.transform, Vector2.zero, Vector2.zero).gameObject;
        MenuUIBuilder.Stretch((RectTransform)_newGameSetup.transform);
        var panel = _ui.Panel("NewGamePanel", _newGameSetup.transform, Vector2.zero, new Vector2(760, 880));
        _ui.Label(panel, "Новое путешествие", new Vector2(0, 375), new Vector2(690, 60), 38, gold: true).name = "SetupTitle";
        _seatCountButton = _ui.Button(panel, "", new Vector2(0, 290), new Vector2(580, 62), () =>
        { _selectedSeatCount = _selectedSeatCount % GameManager.MaxSeats + 1; RefreshNewGameSetup(); });
        _seatCountButton.name = "SeatCountButton";
        _seatHint = _ui.Label(panel, "Вы играете один. Чтобы играть по очереди за одним компьютером, добавьте игроков.",
            new Vector2(0, 172), new Vector2(660, 80), 21);
        _seatHint.name = "SeatHint";
        string[] savedNames = PlayerPrefs.GetString(SeatNamesKey, "").Split('\n');
        _seatNameInputs = new TMP_InputField[GameManager.MaxSeats];
        for (int seat = 0; seat < GameManager.MaxSeats; seat++)
        {
            var position = new Vector2(seat % 2 == 0 ? -150 : 150, seat < 2 ? 210 : 136);
            var input = _ui.Input(panel, "SeatNameInput" + (seat + 1), GameManager.DefaultSeatName(seat), position, new Vector2(280, 58), 20);
            input.text = seat < savedNames.Length ? savedNames[seat] : "";
            _seatNameInputs[seat] = input;
        }
        _botCountButton = _ui.Button(panel, "", new Vector2(0, 45), new Vector2(580, 62), () =>
        { _selectedBotCount = (_selectedBotCount + 1) % (MaxBots + 1); RefreshNewGameSetup(); });
        _botCountButton.name = "BotCountButton";
        _botDifficultyButton = _ui.Button(panel, "", new Vector2(0, -35), new Vector2(580, 62), () =>
        {
            _selectedDifficulty = _selectedDifficulty == BotDifficulty.Easy ? BotDifficulty.Normal :
                _selectedDifficulty == BotDifficulty.Normal ? BotDifficulty.Hard : BotDifficulty.Easy;
            RefreshNewGameSetup();
        });
        _botDifficultyButton.name = "BotDifficultyButton";
        _botDescription = _ui.Label(panel, "", new Vector2(0, -140), new Vector2(660, 120), 23);
        _botDescription.name = "BotDescription";
        _ui.Label(panel, "Нажмите на параметр, чтобы изменить его", new Vector2(0, -228), new Vector2(680, 40), 19, gold: true).name = "SetupHint";
        var back = _ui.Button(panel, "Назад", new Vector2(-175, -345), new Vector2(300, 66), ShowMainMenu);
        back.name = "BackButton";
        _startGame = _ui.Button(panel, "Начать", new Vector2(175, -345), new Vector2(300, 66), ConfirmNewGame);
        _startGame.name = "StartGameButton";
        // Новые элементы используют английские имена, независимо от текста локализации.
        int index = 0;
        foreach (Transform child in _newGameSetup.GetComponentsInChildren<Transform>(true))
            if (child != _newGameSetup.transform && child.name.Any(character => character > 127)) child.name = $"SetupElement_{index++}";
        _newGameSetup.SetActive(false);
    }
    /// <summary>Имена выбранных игроков (пустое поле — «Игрок N») и запоминание их для следующей партии.</summary>
    private string[] SelectedSeatNames()
    {
        PlayerPrefs.SetString(SeatNamesKey, string.Join("\n", _seatNameInputs.Select(input => input.text.Replace("\n", " ").Trim())));
        PlayerPrefs.Save();
        if (_selectedSeatCount <= 1) return null;
        return Enumerable.Range(0, _selectedSeatCount).Select(seat =>
        {
            string name = _seatNameInputs[seat].text.Trim();
            return name.Length == 0 ? GameManager.DefaultSeatName(seat) : name;
        }).ToArray();
    }
    private void RefreshNewGameSetup()
    {
        _seatCountButton.GetComponentInChildren<TMP_Text>().text = $"Игроков за этим компьютером: {_selectedSeatCount}";
        for (int seat = 0; seat < _seatNameInputs.Length; seat++)
            _seatNameInputs[seat].gameObject.SetActive(_selectedSeatCount > 1 && seat < _selectedSeatCount);
        _seatHint.gameObject.SetActive(_selectedSeatCount <= 1);
        _botCountButton.GetComponentInChildren<TMP_Text>().text = $"Количество ботов: {_selectedBotCount}";
        string level = _selectedDifficulty == BotDifficulty.Easy ? "Лёгкая" :
            _selectedDifficulty == BotDifficulty.Hard ? "Сложная" : "Обычная";
        _botDifficultyButton.GetComponentInChildren<TMP_Text>().text = "Сложность: " + level;
        _botDifficultyButton.interactable = _selectedBotCount > 0;
        _botDescription.text = _selectedBotCount == 0 ? "Путешествие без торговцев-соперников." :
            _selectedDifficulty == BotDifficulty.Easy ? "Небольшие закупки: до 8% денег.\nСлучайный выбор товара и дороги." :
            _selectedDifficulty == BotDifficulty.Hard ? "Закупки до 30% денег. Выбор товара и соседнего города по ожидаемой прибыли за ход пути." :
            "Закупки до 15% денег.\nСлучайный выбор товара и дороги.";
    }
    private void Title(Transform parent)
    {
        var title = _ui.Label(parent, "1000 ДОРОГ", new Vector2(0, 350), new Vector2(1450, 140), 110, gold: true);
        title.characterSpacing = 9;
        title.gameObject.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, .9f);
        _ui.Label(parent, "ПУТЬ КАРАВАНА", new Vector2(0, 258), new Vector2(1000, 55), 29);
    }
}
