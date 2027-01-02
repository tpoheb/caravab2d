using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Полный маршрут меню → игра → автосохранение → меню → продолжение в реальной сцене.</summary>
[InitializeOnLoad]
public static partial class GameMenuPlayModeChecks
{
    [Serializable] private sealed class SavedSceneSetup { public SceneSetup[] scenes; }
    private const string EditorSetup = "GameMenuChecks.EditorSetup";
    private const string EditorQuality = "GameMenuChecks.EditorQuality";
    private const string Running = "GameMenuChecks.Running", Stopping = "GameMenuChecks.Stopping", Deadline = "GameMenuChecks.Deadline", ExitCode = "GameMenuChecks.ExitCode";
    private const string Preferences = "Caravan.Checks.Settings";
    private static string CheckPath => Path.GetFullPath("Library/GameMenuPreview/check-autosave.json");
    private static int _stage, _nextFrame;
    private static CaravanSaveData _expected;
    private static bool _stopping;
    private static int _exitCode;
    private static int _loggedStage = -1;
    private static string _routeDestination;
    private static int _arrivalTurn;
    private static int _startMoney;
    private static Item _seatItem;
    private static CaravanSaveData _replayStart;
    private static string _replayEnd;
    private static readonly List<PlayerCommand> _recorded = new List<PlayerCommand>();
    private static void Record(PlayerCommand command) => _recorded.Add(command);
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static Keyboard _keyboard;
    private static InputSettings _originalInput, _checkInput;
    static GameMenuPlayModeChecks()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        if (!SessionState.GetBool(Running, false)) return;
        _stopping = SessionState.GetBool(Stopping, false); _exitCode = SessionState.GetInt(ExitCode, 1);
        EditorApplication.update += Tick;
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void IsolateData()
    {
        if (!SessionState.GetBool(Running, false)) return;
        Application.runInBackground = true;
        Application.logMessageReceived += OnRuntimeLog;
        GameSaveService.OverridePath = CheckPath; GameSettings.OverrideKey = Preferences;
    }
    // Без -quit: завершает редактор после проверки и выхода из Play Mode.
    public static void RunBatch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Запустите в отдельном batchmode Editor.");
        RunChecks();
    }
    [MenuItem("Tools/Проверки/Главное меню и сохранения в Play Mode")]
    public static void RunInEditor()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount)
            .Any(index => SceneManager.GetSceneAt(index).isDirty))
            throw new InvalidOperationException("Запустите вне Play Mode, сохранив открытые сцены.");
        SessionState.SetString(EditorSetup, JsonUtility.ToJson(new SavedSceneSetup { scenes = EditorSceneManager.GetSceneManagerSetup() }));
        SessionState.SetInt(EditorQuality, QualitySettings.GetQualityLevel());
        SessionState.SetBool("GameMenuChecks.RunInBackground", Application.runInBackground);
        SessionState.SetFloat("GameMenuChecks.AudioVolume", AudioListener.volume);
        RunChecks();
    }
    private static void RunChecks()
    {
        _stage = 0; _nextFrame = 0; _stopping = false; _loggedStage = -1;
        PauseMenuChecks.RunAll();
        RuntimeErrors.Clear();
        Directory.CreateDirectory(Path.GetDirectoryName(CheckPath));
        if (File.Exists(CheckPath)) File.Delete(CheckPath);
        PlayerPrefs.DeleteKey(Preferences);
        EditorSceneManager.OpenScene(GameMenuSetup.MainMenuPath);
        SessionState.SetBool(Running, true); SessionState.SetBool(Stopping, false);
        SessionState.SetFloat(Deadline, (float)EditorApplication.timeSinceStartup + 480);
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        EditorApplication.isPaused = false; EditorApplication.isPlaying = true;
    }
    private static void Tick()
    {
        try
        {
            if (_stopping)
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetBool(Running, false); PlayerPrefs.DeleteKey(Preferences); PlayerPrefs.DeleteKey(Preferences + ".SeatNames");
                    EditorApplication.update -= Tick;
                    File.WriteAllText("Library/GameMenuPreview/check-result.txt", _exitCode == 0 ? "GAME_MENU_PLAY_MODE_CHECKS_PASSED" : "GAME_MENU_PLAY_MODE_CHECKS_FAILED");
                    if (Application.isBatchMode) EditorApplication.Exit(_exitCode);
                    else
                    {
                        QualitySettings.SetQualityLevel(SessionState.GetInt(EditorQuality, 2), true);
                        Application.runInBackground = SessionState.GetBool("GameMenuChecks.RunInBackground", false);
                        AudioListener.volume = SessionState.GetFloat("GameMenuChecks.AudioVolume", 1);
                        var saved = JsonUtility.FromJson<SavedSceneSetup>(SessionState.GetString(EditorSetup, ""));
                        if (saved != null) EditorSceneManager.RestoreSceneManagerSetup(saved.scenes);
                        SessionState.EraseString(EditorSetup);
                    }
                }
                return;
            }
            Require(EditorApplication.timeSinceStartup < SessionState.GetFloat(Deadline, 0), "Таймаут проверки меню.");
            if (Application.isPlaying) EditorApplication.QueuePlayerLoopUpdate();
            if (!Application.isPlaying || Time.frameCount < Math.Max(5, _nextFrame)) return;
            if (_loggedStage != _stage) { _loggedStage = _stage; Debug.Log("GAME_MENU_CHECK_STAGE_" + _stage); }
            var flow = ApplicationFlow.Instance;
            switch (_stage)
            {
                case 0:
                    _originalInput = InputSystem.settings; _checkInput = UnityEngine.Object.Instantiate(_originalInput);
                    _checkInput.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    _checkInput.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    _checkInput.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                    InputSystem.settings = _checkInput; _keyboard = InputSystem.AddDevice<Keyboard>();
                    Require(flow != null && !Get<Button>(flow, "_continue").interactable, "Без сохранения продолжение недоступно.");
                    Capture(flow, "MainMenu.png"); flow.OpenSettings();
                    break;
                case 1:
                    var settings = Get<SettingsMenu>(flow, "_settings");
                    CheckChoiceNavigation(settings);
                    Capture(flow, "Settings.png");
                    Get<Slider>(settings, "_sound").value = .35f; Get<Slider>(settings, "_music").value = .2f;
                    settings.Root.GetComponentsInChildren<Button>().Single(button => button.name == "Качество").onClick.Invoke();
                    settings.Root.GetComponentsInChildren<Button>().Single(button => button.name == "Полный экран").onClick.Invoke();
                    Get<Button>(settings, "_apply").onClick.Invoke();
                    Require(Mathf.Approximately(AudioListener.volume, .35f) && Mathf.Approximately(GameSettings.Current.music, .2f), "Настройки звука применяются.");
                    Require(GameSettings.Current.quality == QualitySettings.GetQualityLevel() && !GameSettings.Current.fullscreen,
                        "Сохраняются качество и режим экрана.");
                    flow.RequestNewGame();
                    Require(Get<GameObject>(flow, "_newGameSetup").activeSelf && !flow.IsBusy, "Новая игра открывает настройки до загрузки.");
                    Get<Button>(flow, "_botCountButton").onClick.Invoke();
                    Get<Button>(flow, "_botDifficultyButton").onClick.Invoke();
                    Capture(flow, "NewGameSetup.png");
                    flow.ConfirmNewGame(); Capture(flow, "Loading.png");
                    break;
                case 2:
                    if (flow.IsBusy) return;
                    Require(SceneManager.GetActiveScene().name == ApplicationFlow.GameSceneName && GameManager.Instance.State == GameState.InCity,
                        "Новая игра должна открыть стартовый город.");
                    Require(GameSaveService.TryRead(out var first, out _) && first.turn == 1, "Новая партия создаёт автосохранение.");
                    Require(first.traders.Count == 2 && first.botDifficulty == BotDifficulty.Hard &&
                        AITurnManager.Instance.AiTraders.Count == 2, "Количество и сложность применяются до первого сохранения.");
                    _beforeInitiative = first;
                    CheckRoadBattles(flow.Catalog);
                    _stage = 59;
                    break;
                case 60:
                    if (!PlayerCommands.IsReady(GameManager.Instance)) return;
                    CheckBotRoadBattle(flow.Catalog);
                    StartOncomingBot(flow.Catalog);
                    break;
                case 61:
                    if (!PlayerCommands.IsReady(GameManager.Instance)) return;
                    CheckOncomingBot(flow.Catalog);
                    GameManager.Instance.RestoreSave(_beforeInitiative, flow.Catalog);
                    StartContestedVisit(flow.Catalog);
                    _stage = 49;
                    break;
                case 50:
                    if (!PlayerCommands.IsReady(GameManager.Instance)) return;
                    CheckWaitAndFinish(flow.Catalog, 2, 4);
                    break;
                case 51:
                    if (!PlayerCommands.IsReady(GameManager.Instance)) return;
                    Require(AITurnManager.Instance.AiTraders[0].IsOnPath &&
                        AITurnManager.Instance.AiTraders[1].CityVisitTurn == 3, "Первый бот уехал, очередь переходит ко второму.");
                    CheckWaitAndFinish(flow.Catalog, 3, 4);
                    break;
                case 52:
                    if (!PlayerCommands.IsReady(GameManager.Instance)) return;
                    CheckCityUnlocked(4);
                    Require(AITurnManager.Instance.AiTraders[1].IsOnPath, "Второй бот покинул город.");
                    Debug.Log("GAME_BOT_INITIATIVE_PASSED");
                    GameManager.Instance.RestoreSave(_beforeInitiative, flow.Catalog);
                    GameSaveService.TryAutosave();
                    _stage = 2;
                    CheckCityHand(PauseMenuController.Instance);
                    PrepareCaravan();
                    var city = GameSaveService.Find<CityManager>().PlayerCurrentCity;
                    CheckTrading(city);
                    var route = city.Paths.Where(path => path != null && path.CellCount >= 3).OrderBy(path => path.CellCount).First();
                    _routeDestination = route.FinishCity.CityName;
                    _arrivalTurn = GameManager.Instance.TurnNumber + route.CellCount;
                    SelectRoute(route);
                    Require(GameManager.Instance.State == GameState.DrawingCard &&
                        Get<int>(Get<PathController>(GameSaveService.Find<PlayerToken>(), "pathController"), "currentCellIndex") == 0,
                        "Выход из города сразу приводит на первую клетку.");
                    DrawType<ShadowCardData>();
                    CheckEncounterPanel(false);
                    ClickPhase(); ClickPhase(); ClickPhase();
                    break;
                case 3:
                    if (!GameManager.Instance.CanSave || GameManager.Instance.TurnNumber < 2) return;
                    Require(GameSaveService.TryRead(out var next, out _) && next.turn == 2 && next.aiTurn == 1, "После хода сохраняются игрок и очередь ИИ.");
                    DrawType<BattleCardData>();
                    CheckEncounterPanel(false);
                    RepeatBeforeReply(() => GameSaveService.Find<BattleManager>().GetUIManager().EndTurnButton.onClick.Invoke());
                    Require(GameManager.Instance.State == GameState.InBattle, "Проверяем сохранение незавершённого боя.");
                    Require(Get<Transform>(HandManager.Instance, "handTransform").gameObject.activeSelf,
                        "В дорожной встрече рука показывается автоматически.");
                    _expected = GameManager.Instance.CaptureSave(flow.Catalog);
                    EventSystem.current.SetSelectedGameObject(Get<Button>(GameSaveService.Find<BattleManager>().GetUIManager(), "endTurnButton").gameObject);
                    var pause = PauseMenuController.Instance; pause.Pause();
                    MenuPreviewCapture.Save(Get<GameObject>(pause, "_canvasRoot").GetComponent<Canvas>(), "Pause.png");
                    flow.OpenSettings();
                    break;
                case 4:
                    Require(PauseMenuController.IsPaused && Time.timeScale == 0, "Настройки из паузы не запускают игровой ход.");
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Escape)); _stage = 39;
                    break;
                case 40:
                    Require(!Get<SettingsMenu>(flow, "_settings").Root.activeSelf && PauseMenuController.IsPaused,
                        "Esc закрывает настройки без одновременного снятия паузы.");
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                    PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    Require(EventSystem.current.currentSelectedGameObject == null, "При загрузке клавиатурный фокус уходит с игровых кнопок.");
                    _stage = 4;
                    break;
                case 5:
                    if (flow.IsBusy) return;
                    Require(SceneManager.GetActiveScene().name == "MainMenu" && Get<Button>(flow, "_continue").interactable, "После выхода появляется Продолжить.");
                    Capture(flow, "MainMenuWithSave.png");
                    Require(GameSaveService.TryRead(out _expected, out _), "Сохранение доступно после выхода.");
                    flow.RequestNewGame(); flow.ConfirmNewGame(); Get<Button>(flow, "_dialogCancel").onClick.Invoke();
                    flow.ShowMainMenu();
                    Require(GameSaveService.TryRead(out var unchanged, out _) && unchanged.money == _expected.money, "Отмена новой игры сохраняет прежнюю партию.");
                    // Идентификаторы старой сцены те же, но её мировые координаты выходят за пределы доски.
                    var legacy = JsonUtility.FromJson<CaravanSaveData>(JsonUtility.ToJson(_expected));
                    legacy.playerPosition += new Vector3(1000, 500, 600);
                    foreach (var trader in legacy.traders) trader.position += new Vector3(1000, 500, 600);
                    GameSaveService.Write(legacy);
                    flow.ContinueGame();
                    break;
                case 6:
                    if (flow.IsBusy) return;
                    Require(SceneManager.GetActiveScene().name == ApplicationFlow.GameSceneName, "Продолжить загружает сцену игры.");
                    var restored = GameManager.Instance.CaptureSave(flow.Catalog); restored.savedAt = _expected.savedAt;
                    File.WriteAllText(Path.GetFullPath("Library/GameMenuPreview/expected.json"), JsonUtility.ToJson(_expected, true));
                    File.WriteAllText(Path.GetFullPath("Library/GameMenuPreview/restored.json"), JsonUtility.ToJson(restored, true));
                    Require(JsonUtility.ToJson(restored) == JsonUtility.ToJson(_expected), "Полный снимок боя, каравана, рынков, карт, ИИ и истории должен совпадать после загрузки.");
                    Require(Get<Button>(GameSaveService.Find<BattleManager>().GetUIManager(), "endTurnButton").interactable,
                        "После восстановления броска доступна экранная кнопка завершения боя.");
                    ClickPhase();
                    _expected = GameManager.Instance.CaptureSave(flow.Catalog);
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                case 7:
                    if (flow.IsBusy) return;
                    flow.ContinueGame();
                    break;
                case 8:
                    if (flow.IsBusy) return;
                    var post = GameManager.Instance.CaptureSave(flow.Catalog);
                    Require(post.phase == GameState.PostEncounter && post.money == _expected.money &&
                        post.hand.SequenceEqual(_expected.hand) && post.initiativeDelta == _expected.initiativeDelta,
                        "Загрузка результата боя не должна повторно выдавать деньги, инициативу или карту награды.");
                    CheckEncounterPanel(true);
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                case 9:
                    if (flow.IsBusy) return;
                    flow.ContinueGame();
                    break;
                case 10:
                    if (flow.IsBusy) return;
                    ClickPhase();
                    Require(GameManager.Instance.State == GameState.WaitingForAI, "Началась очередь ИИ.");
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                case 11:
                    if (flow.IsBusy) return;
                    Require(SceneManager.GetActiveScene().name == "MainMenu" && GameSaveService.TryRead(out var afterAI, out _) &&
                        afterAI.turn == 3 && afterAI.aiTurn == 2, "Выход во время ИИ дожидается целой очереди и сохраняет следующий ход.");
                    flow.ContinueGame();
                    break;
                case 12:
                    if (flow.IsBusy) return;
                    Require(GameManager.Instance.State == GameState.DrawingCard, "После ожидания ИИ восстанавливается следующая клетка.");
                    break;
                case 13:
                    if (GameManager.Instance.State == GameState.WaitingForAI) return;
                    if (GameManager.Instance.State == GameState.DrawingCard)
                    {
                        Require(GameManager.Instance.TurnNumber < _arrivalTurn, "До города число клеток должно совпадать с числом личных ходов.");
                        DrawType<ShadowCardData>();
                        ClickPhase(); ClickPhase(); ClickPhase();
                        return;
                    }
                    Require(GameManager.Instance.State == GameState.InCity &&
                        GameSaveService.Find<CityManager>().PlayerCurrentCity.CityName == _routeDestination &&
                        GameManager.Instance.TurnNumber == _arrivalTurn && !Get<PathController>(GameSaveService.Find<PlayerToken>(), "pathController").HasActivePath,
                        "Завершение дороги должно открыть город назначения в следующем личном ходе.");
                    CheckCityHand(PauseMenuController.Instance);
                    var cityEffects = GameManager.Instance.CaptureSave(flow.Catalog);
                    Require(!cityEffects.wagePenalty && cityEffects.bonusTrade == 0 && Mathf.Approximately(cityEffects.saleBoost, .25f),
                        "Реальное прибытие после загрузок применяет жалованье и переносит торговый бонус один раз.");
                    CheckTrading(GameSaveService.Find<CityManager>().PlayerCurrentCity);
                    Require(GameSaveService.Find<TradeCardModifiers>().PendingSalePriceBoost == 0, "Продажа через UI расходует городской бонус.");
                    GameSaveService.Find<TradeCardModifiers>().AddDeferredCityBonus(.05f);
                    _expected = GameManager.Instance.CaptureSave(flow.Catalog);
                    Debug.Log("GAME_ROUTE_ARRIVAL_PASSED: " + _routeDestination + ", ход " + _arrivalTurn);
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                case 14:
                    if (flow.IsBusy) return;
                    Require(Get<Button>(flow, "_continue").interactable, "Городское сохранение доступно для продолжения.");
                    flow.ContinueGame();
                    break;
                case 15:
                    if (flow.IsBusy) return;
                    var restoredCity = GameManager.Instance.CaptureSave(flow.Catalog); restoredCity.savedAt = _expected.savedAt;
                    Require(!_expected.playerVisible && !restoredCity.playerVisible, "В городе дорожная фишка должна оставаться скрытой после загрузки.");
                    // Загрузчик привязывает скрытую фишку к актуальному городу, а не к последней клетке старой дороги.
                    _expected.playerPosition = GameSaveService.Find<CityManager>().PlayerCurrentCity.transform.position;
                    File.WriteAllText("Library/GameMenuPreview/city-expected.json", JsonUtility.ToJson(_expected, true));
                    File.WriteAllText("Library/GameMenuPreview/city-restored.json", JsonUtility.ToJson(restoredCity, true));
                    Require(JsonUtility.ToJson(restoredCity) == JsonUtility.ToJson(_expected),
                        "Загрузка в следующем городе должна восстановить торговлю, команду, рынки, эффекты и историю без изменений.");
                    CheckCityHand(PauseMenuController.Instance);
                    var nextRoute = GameSaveService.Find<CityManager>().PlayerCurrentCity.Paths.First(path => path != null && path.CellCount > 0);
                    SelectRoute(nextRoute);
                    Require(GameManager.Instance.TurnNumber == _arrivalTurn && GameManager.Instance.State == GameState.DrawingCard &&
                        Get<int>(Get<PathController>(GameSaveService.Find<PlayerToken>(), "pathController"), "currentCellIndex") == 0,
                        "Городские действия и первая клетка нового пути должны принадлежать одному личному ходу.");
                    Debug.Log("GAME_ROUTE_CITY_CONTINUE_PASSED");
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                case 16:
                    // Игроки за одним компьютером: двое, без ботов, с именами.
                    if (flow.IsBusy) return;
                    flow.RequestNewGame();
                    Set(flow, "_selectedSeatCount", 2); Set(flow, "_selectedBotCount", 0);
                    var nameInputs = Get<TMP_InputField[]>(flow, "_seatNameInputs");
                    nameInputs[0].text = "Аня"; nameInputs[1].text = "Борис";
                    Invoke(flow, "RefreshNewGameSetup");
                    Require(nameInputs[1].gameObject.activeSelf && !nameInputs[2].gameObject.activeSelf,
                        "Поля имён показываются по числу игроков.");
                    Capture(flow, "HotSeatSetup.png");
                    flow.ConfirmNewGame();
                    if (Get<GameObject>(flow, "_dialog").activeSelf) Get<Button>(flow, "_dialogAccept").onClick.Invoke();
                    break;
                case 17:
                {
                    if (flow.IsBusy) return;
                    var game = GameManager.Instance;
                    Require(game.IsMultiSeat && game.SeatCount == 2 && game.ActiveSeat == 0 && game.SeatName(1) == "Борис" &&
                        game.State == GameState.InCity, "Новая партия на двоих начинается ходом первого игрока в стартовом городе.");
                    RequireHandover("Аня");
                    CheckCityCommands(game, flow.Catalog);
                    CheckOnlineStart(game, flow.Catalog);
                    var inventory = GameSaveService.Find<PlayerInventory>();
                    _startMoney = inventory.Money;
                    _seatItem = GameSaveService.Find<CityManager>().AllCities.SelectMany(city => city.RuntimeData.items).First(entry => entry.item != null).item;
                    inventory.AddItem(_seatItem, 3, 50); inventory.AddMoney(321);
                    // Повтор партии: снимок начала круга и все команды игроков до начала следующего круга.
                    _replayStart = game.CaptureSave(flow.Catalog);
                    _recorded.Clear(); PlayerCommands.Executed += Record;
                    SelectRoute(SeatRoute()); DrawAny();
                    ClickPhase(); ClickPhase(); ClickPhase();
                    break;
                }
                case 18:
                {
                    var game = GameManager.Instance;
                    if (game.ActiveSeat != 1 || !game.CanSave) return;
                    RequireHandover("Борис");
                    var inventory = GameSaveService.Find<PlayerInventory>();
                    Require(game.State == GameState.InCity && game.TurnNumber == 1,
                        "Первый ход второго игрока — прибытие в стартовый город в том же круге.");
                    Require(inventory.Money == _startMoney && inventory.GetItemStock(_seatItem) == 0,
                        "Второй игрок начинает с исходным кошельком и пустым грузом.");
                    var stored = game.StoredSeat(0);
                    Require(stored.goods.Any(good => good.id == flow.Catalog.Id(_seatItem) && good.quantity == 3) && stored.playerVisible,
                        "Состояние первого игрока сохранено на его клетке дороги.");
                    Require(GameSaveService.TryRead(out var seated, out _) && seated.seats.Count == 2 && seated.activeSeat == 1 &&
                        seated.seats[0].name == "Аня" && seated.seats[1].name == "Борис", "Автосохранение хранит обоих игроков и активное место.");
                    var before = game.CaptureSave(flow.Catalog);
                    SelectRoute(SeatRoute());
                    var after = game.CaptureSave(flow.Catalog);
                    Require(game.State == GameState.RoadBattleResult && after.roadBattles.Count == 1 &&
                        after.deck.SequenceEqual(before.deck) && after.discard.SequenceEqual(before.discard) &&
                        after.seats[0].journal.Count == before.seats[0].journal.Count + 1 &&
                        after.journal.Count == before.journal.Count + 1, "Встреча двух игроков заменяет карту и видна обоим.");
                    ClickPhase();
                    break;
                }
                case 19:
                {
                    var game = GameManager.Instance;
                    if (game.ActiveSeat != 0 || game.TurnNumber != 2 || !game.CanSave) return;
                    RequireHandover("Аня");
                    Require(GameSaveService.Find<PlayerInventory>().GetItemStock(_seatItem) == 3 && game.StoredSeat(1).started,
                        "После хода ботов первый игрок получает свой груз обратно, второй остаётся на своей дороге.");
                    Debug.Log("GAME_HOT_SEAT_ROUND_PASSED");
                    // Повтор: та же партия из снимка начала круга и записанных команд — основа сетевой партии.
                    PlayerCommands.Executed -= Record;
                    _replayEnd = GameSaveService.ComparableJson(game.CaptureSave(flow.Catalog));
                    Require(_recorded.Count >= 7, "Записаны команды обоих игроков с заменой карты боем: " + _recorded.Count);
                    game.RestoreSave(_replayStart, flow.Catalog);
                    PlayerCommands.ResetQueue(0);
                    for (int index = 0; index < _recorded.Count; index++)
                    {
                        // Как по сети: только идентификаторы, без прямых ссылок, с номерами хозяина.
                        var command = JsonUtility.FromJson<PlayerCommand>(JsonUtility.ToJson(_recorded[index]));
                        command.sequence = index + 1;
                        PlayerCommands.Enqueue(command);
                    }
                    break;
                }
                case 20:
                {
                    var game = GameManager.Instance;
                    if (SeatHandoverUI.IsShowing) SeatHandoverUI.Instance.StartTurn();
                    PlayerCommands.Pump();
                    if (PlayerCommands.PendingCount > 0 || game.TurnNumber != 2 || game.ActiveSeat != 0 || !game.CanSave ||
                        AITurnManager.Instance.IsProcessing) return;
                    if (SeatHandoverUI.IsShowing) SeatHandoverUI.Instance.StartTurn();
                    string replayed = GameSaveService.ComparableJson(game.CaptureSave(flow.Catalog));
                    File.WriteAllText("Library/GameMenuPreview/replay-expected.json", _replayEnd);
                    File.WriteAllText("Library/GameMenuPreview/replay-result.json", replayed);
                    Require(replayed == _replayEnd,
                        "Повтор команд из снимка должен дать ту же партию (Library/GameMenuPreview/replay-*.json).");
                    PlayerCommands.ResetQueue(0);
                    Debug.Log("GAME_HOT_SEAT_REPLAY_PASSED");
                    PauseMenuController.Instance.Pause(); PauseMenuController.Instance.RequestMainMenu(); PauseMenuController.Instance.ConfirmQuit();
                    break;
                }
                case 21:
                    if (flow.IsBusy) return;
                    Require(Get<Button>(flow, "_continue").interactable, "Партия на двоих доступна для продолжения.");
                    flow.ContinueGame();
                    break;
                case 22:
                {
                    if (flow.IsBusy) return;
                    var game = GameManager.Instance;
                    Require(game.IsMultiSeat && game.ActiveSeat == 0 && game.SeatName(1) == "Борис" && game.StoredSeat(1).started &&
                        GameSaveService.Find<PlayerInventory>().GetItemStock(_seatItem) == 3,
                        "Продолжение восстанавливает обоих игроков и активное место.");
                    Debug.Log("GAME_HOT_SEAT_RESTORE_PASSED");
                    Require(game.TurnNumber == 2 && Get<TMP_Text>(SeatHandoverUI.Instance, "_bannerText").text.EndsWith("круг 2"),
                        "Табло показывает загруженный круг до первого действия игрока.");
                    StartContestedVisit(flow.Catalog);
                    _stage = 52;
                    break;
                }
                case 53:
                    RequireHandover("Аня");
                    CheckWaitAndFinish(flow.Catalog, 2, 3);
                    break;
                case 54:
                {
                    var game = GameManager.Instance;
                    if (game.ActiveSeat != 1 || !game.CanSave) return;
                    RequireHandover("Борис");
                    Require(game.Initiative == 6 && game.StoredSeat(0).cityVisitTurn == 3,
                        "Бонус команды второго игрока определяет порядок даже до смены места.");
                    CheckCityUnlocked(2);
                    SelectRoute(SeatRoute()); DrawAny();
                    ClickPhase(); ClickPhase(); ClickPhase();
                    break;
                }
                case 55:
                {
                    var game = GameManager.Instance;
                    if (game.ActiveSeat != 0 || !game.CanSave) return;
                    RequireHandover("Аня");
                    CheckCityUnlocked(3);
                    Require(game.Initiative == 5 && game.StoredSeat(1).cityVisitTurn == 0, "После выезда место освобождается.");
                    Debug.Log("GAME_SEAT_INITIATIVE_PASSED");
                    _stage = 22;
                    DisconnectOnline(flow, bankruptcy: false);
                    break;
                }
                case 23:
                    if (flow.IsBusy) return;
                    CheckLocalFileAfterDisconnect();
                    flow.ContinueGame();
                    break;
                case 24:
                    if (flow.IsBusy) return;
                    DisconnectOnline(flow, bankruptcy: true);
                    break;
                case 25:
                    if (flow.IsBusy) return;
                    CheckLocalFileAfterDisconnect();
                    Debug.Log("ONLINE_DISCONNECT_SAVE_CHECKS_PASSED");
                    File.WriteAllText(CheckPath, "{broken save}"); flow.ShowMainMenu();
                    Require(!Get<Button>(flow, "_continue").interactable, "Повреждённое сохранение не разрешает продолжение.");
                    Require(RuntimeErrors.Count == 0, "Ошибки выполнения во время маршрута: " + string.Join("\n", RuntimeErrors));
                    Debug.Log("GAME_MENU_PLAY_MODE_CHECKS_PASSED"); Stop(0); return;
            }
            _stage++; _nextFrame = Time.frameCount + 8;
        }
        catch (Exception exception) { Debug.LogException(exception); Stop(1); }
    }
    private static void OnRuntimeLog(string message, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            RuntimeErrors.Add(message + "\n" + stack);
    }

    private static void ClickPhase()
    {
        var game = GameManager.Instance;
        var before = game.State;
        var button = GameSaveService.Find<BattleManager>().GetUIManager().EndTurnButton;
        Require(button.gameObject.activeInHierarchy && button.interactable, "Кнопка подтверждения фазы должна быть доступна: " + before);
        button.onClick.Invoke();
        bool valid = before == GameState.PreparingEncounter
            ? game.State == GameState.ResolvingEvent || game.State == GameState.InBattle
            : before is GameState.PostEncounter or GameState.RoadBattleResult
                ? game.State == GameState.WaitingForAI : game.State == GameState.PostEncounter;
        Require(valid, "Одно нажатие должно продвигать ровно одну фазу: " + before + " → " + game.State);
    }

    private static void SelectRoute(PathCellInitializer route)
    {
        var panel = GameSaveService.Find<CityPanel>();
        var routes = GameSaveService.Find<CityManager>().PlayerCurrentCity.Paths
            .Where(path => path != null && path.FinishCity != null).ToList();
        var buttons = Get<List<Button>>(panel, "_pathButtons");
        var button = buttons[routes.IndexOf(route)];
        Require(button.gameObject.activeInHierarchy && button.interactable, "Кнопка выбранного пути должна быть доступна.");
        button.onClick.Invoke();
        Require(!panel.gameObject.activeSelf, "Выбор пути должен закрывать панель города.");
    }

    private static void CheckTrading(City city)
    {
        var inventory = GameSaveService.Find<PlayerInventory>();
        var trade = GameSaveService.Find<TradeSystem>();
        var ui = GameSaveService.Find<TradeUIManager>();
        int turn = GameManager.Instance.TurnNumber;
        var source = Get<CityData>(city, "sourceData");
        string sourceBefore = JsonUtility.ToJson(source);
        var cityPanel = GameSaveService.Find<CityPanel>();
        Get<Button>(cityPanel, "buyGoodsButton").onClick.Invoke();
        Require(Get<GameObject>(ui, "tradePanel").activeInHierarchy && ReferenceEquals(trade.CurrentCityData, city.RuntimeData),
            "Торговая панель должна открывать общий runtime-рынок текущего города.");
        var row = ui.ActiveItemUIs.First(value => value.CityItem.stock > 0 && inventory.CanCarryItem(value.CityItem.item, 1));
        var item = row.CityItem;
        int playerMoney = inventory.Money, cityMoney = city.RuntimeData.cityGold;
        int playerStock = inventory.GetItemStock(item.item), cityStock = item.stock;
        Get<Button>(row, "buyButton").onClick.Invoke();
        int cost = playerMoney - inventory.Money;
        Require(cost > 0 && city.RuntimeData.cityGold == cityMoney + cost && item.stock == cityStock - 1 &&
            inventory.GetItemStock(item.item) == playerStock + 1,
            "Покупка через кнопку должна передавать деньги городу и одну единицу товара игроку.");
        Require(Get<TMP_Text>(row, "cityStock").text == item.stock.ToString() &&
            Get<TMP_Text>(row, "playerStock").text == (playerStock + 1).ToString(), "Покупка должна обновлять запасы в UI.");
        playerMoney = inventory.Money; cityMoney = city.RuntimeData.cityGold;
        Get<Button>(row, "sellButton").onClick.Invoke();
        int revenue = inventory.Money - playerMoney;
        Require(revenue > 0 && city.RuntimeData.cityGold == cityMoney - revenue && item.stock == cityStock &&
            inventory.GetItemStock(item.item) == playerStock, "Продажа через кнопку должна вернуть товар городу и выплатить выручку.");
        Require(JsonUtility.ToJson(source) == sourceBefore, "Сделки не должны менять исходный CityData-ассет.");
        Get<Button>(ui, "closeTradeButton").onClick.Invoke();
        Require(!Get<GameObject>(ui, "tradePanel").activeSelf && GameManager.Instance.State == GameState.InCity &&
            GameManager.Instance.TurnNumber == turn && cityPanel.gameObject.activeInHierarchy,
            "Закрытие торговли возвращает в город без расходования хода.");
        Debug.Log("GAME_ROUTE_TRADING_PASSED: " + city.CityName);
    }

    public static void CheckChoiceNavigation(SettingsMenu settings)
    {
        var before = JsonUtility.ToJson(Get<GameSettingsData>(settings, "_draft"));
        foreach (string name in new[] { "Полный экран", "Разрешение", "Качество" })
        {
            settings.Root.GetComponentsInChildren<Button>().Single(button => button.name == name + " — назад").onClick.Invoke();
            settings.Root.GetComponentsInChildren<Button>().Single(button => button.name == name + " — вперёд").onClick.Invoke();
            Require(JsonUtility.ToJson(Get<GameSettingsData>(settings, "_draft")) == before,
                "Выбор назад и вперёд должен возвращать исходное значение: " + name);
        }
        var resolutions = Get<Vector2Int[]>(settings, "_resolutions");
        foreach (var choice in new[] { (name: "Разрешение", count: resolutions.Length),
            (name: "Качество", count: QualitySettings.names.Length) })
        {
            // Полный круг в обратную сторону проверяет также переход через начало списка.
            for (int i = 0; i < choice.count; i++)
                settings.Root.GetComponentsInChildren<Button>().Single(button => button.name == choice.name + " — назад").onClick.Invoke();
            Require(JsonUtility.ToJson(Get<GameSettingsData>(settings, "_draft")) == before,
                "Обратное переключение должно замыкаться в круг: " + choice.name);
        }
    }

    public static void CheckCityHand(PauseMenuController pause)
    {
        var hand = HandManager.Instance;
        var panel = Get<Transform>(hand, "handTransform").gameObject;
        Require(!panel.activeSelf && !hand.IsCityHandOpen, "При въезде в город рука закрыта.");
        int count = hand.CardCount;
        hand.ToggleCityHand();
        Require(panel.activeSelf && hand.IsCityHandOpen, "Вызов руки должен открывать карты в городе.");
        hand.RefreshUI();
        Require(panel.activeSelf && hand.CardCount == count, "Обновление руки не закрывает её и не расходует карты.");
        var close = Get<Button>(hand, "cityCloseButton");
        Require(close != null && close.gameObject.activeInHierarchy && close.transform.parent == panel.transform &&
            close.transform.GetSiblingIndex() == panel.transform.childCount - 1,
            "Открытая рука в городе показывает кнопку закрытия поверх карт (Tools → UI → Кнопка закрытия руки).");
        close.onClick.Invoke();
        Require(!panel.activeSelf && !hand.IsCityHandOpen && hand.CardCount == count,
            "Кнопка закрытия скрывает руку, сохраняя карты.");
        hand.ToggleCityHand();
        Require(panel.activeSelf && hand.IsCityHandOpen, "После закрытия кнопкой рука снова открывается.");
        pause.Pause();
        hand.ToggleCityHand();
        Require(panel.activeSelf && hand.IsCityHandOpen,
            "Пауза блокирует переключение руки.");
        pause.Resume(); hand.ToggleCityHand();
        Require(!panel.activeSelf && !hand.IsCityHandOpen && hand.CardCount == count,
            "Повторный вызов скрывает руку, сохраняя карты.");
    }

    private static void PrepareCaravan()
    {
        var inventory = GameSaveService.Find<PlayerInventory>(); inventory.AddMoney(10000);
        var item = GameSaveService.Find<CityManager>().AllCities.SelectMany(city => city.RuntimeData.items).First(entry => entry.item != null).item;
        inventory.AddItem(item, 2, 73);
        var unit = AssetDatabase.FindAssets("t:UnitData").Select(guid => AssetDatabase.LoadAssetAtPath<UnitData>(AssetDatabase.GUIDToAssetPath(guid))).First();
        GameSaveService.Find<TeamSystem>().TryHireUnit(unit);
        var guild = AssetDatabase.FindAssets("t:GuildData").Select(guid => AssetDatabase.LoadAssetAtPath<GuildData>(AssetDatabase.GUIDToAssetPath(guid))).First();
        GameSaveService.Find<GuildSystem>().TryJoinGuild(guild);
        GameSaveService.Find<ShadowEffectManager>().ApplyTransientCard(ShadowEffectType.WagePenalty, 0);
        GameSaveService.Find<ShadowEffectManager>().ApplyTransientCard(ShadowEffectType.BonusTrade, 25);
        GameSaveService.Find<ShadowEffectManager>().ApplyTransientCard(ShadowEffectType.Attack, 4, 3);
        GameSaveService.Find<ShadowEffectManager>().ApplyTransientCard(ShadowEffectType.TeamStats, -20, 3);
        var market = GameSaveService.Find<CityManager>().AllCities[0].RuntimeData.items[0];
        market.stock += 17; market.currentBuyPrice += 12; market.UpdateDemand();
    }
    private static void DrawType<T>() where T : class, ICard
    {
        var flow = ApplicationFlow.Instance;
        var state = GameManager.Instance.CaptureSave(flow.Catalog);
        if (GameManager.Instance.State == GameState.InCity)
            GameManager.Instance.OnPathSelected(GameSaveService.Find<CityManager>().PlayerCurrentCity.Paths.First());
        for (int seed = 1; seed < 1000; seed++)
        {
            UnityEngine.Random.InitState(seed);
            var deck = new CardDeck(); deck.AddRange(state.deck.Select(flow.Catalog.Get<ICard>));
            if (!(deck.Draw() is T)) continue;
            UnityEngine.Random.InitState(seed);
            var draw = Get<Button>(GameManager.Instance, "drawCardButton");
            Require(draw.gameObject.activeInHierarchy && draw.interactable, "Кнопка вытягивания карты должна быть доступна.");
            draw.onClick.Invoke();
            Require(CardManager.Instance.CurrentCard is T, "Раскрыт ожидаемый тип карты."); return;
        }
        throw new InvalidOperationException("Не найден тип карты для проверки.");
    }
    private static void Capture(ApplicationFlow flow, string filename) =>
        MenuPreviewCapture.Save(Get<GameObject>(flow, "_canvasRoot").GetComponent<Canvas>(), filename);
    private static void RestoreInput()
    {
        Application.logMessageReceived -= OnRuntimeLog;
        if (_keyboard != null && _keyboard.added) InputSystem.RemoveDevice(_keyboard);
        if (_originalInput != null) InputSystem.settings = _originalInput;
        if (_checkInput != null) UnityEngine.Object.DestroyImmediate(_checkInput);
        _keyboard = null; _originalInput = null; _checkInput = null;
    }
    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode || !SessionState.GetBool(Running, false)) return;
        RestoreInput();
        if (!_stopping)
        {
            _stopping = true; _exitCode = 1;
            SessionState.SetBool(Stopping, true); SessionState.SetInt(ExitCode, 1);
        }
    }
    private static void Stop(int code)
    {
        RestoreInput();
        PauseMenuController.Instance?.Resume(); _stopping = true; _exitCode = code;
        SessionState.SetBool(Stopping, true); SessionState.SetInt(ExitCode, code); EditorApplication.isPlaying = false;
    }
    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    private static void Invoke(object target, string method) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);

    /// <summary>Экран передачи хода показывает имя игрока и блокирует действия до «Начать ход».</summary>
    private static void RequireHandover(string name)
    {
        var ui = SeatHandoverUI.Instance;
        Require(SeatHandoverUI.IsShowing && GameManager.IsGameplayBlocked && Get<TMP_Text>(ui, "_name").text == name,
            "Экран передачи хода показывает игрока: " + name);
        Get<Button>(ui, "_start").onClick.Invoke();
        Require(!SeatHandoverUI.IsShowing && !GameManager.IsGameplayBlocked, "«Начать ход» закрывает экран передачи.");
    }

    // Любая карта колоды: повтор партии не может воспроизвести подмену случайности через InitState.
    private static void DrawAny()
    {
        var draw = Get<Button>(GameManager.Instance, "drawCardButton");
        Require(draw.gameObject.activeInHierarchy && draw.interactable, "Кнопка вытягивания карты должна быть доступна.");
        draw.onClick.Invoke();
        Require(CardManager.Instance.CurrentCard != null, "Карта раскрыта.");
    }

    private static PathCellInitializer SeatRoute() => GameSaveService.Find<CityManager>().PlayerCurrentCity.Paths
        .Where(path => path != null && path.FinishCity != null && path.CellCount >= 2).OrderBy(path => path.CellCount).First();
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
