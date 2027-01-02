using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Системы")]
    [SerializeField] private PlayerToken playerToken;
    [SerializeField] private DiceSystem diceSystem;
    [SerializeField] private BattleManager battleManager;
    [SerializeField] private CardManager cardManager;
    [SerializeField] private HandManager handManager;
    [SerializeField] private PlayerStats playerStats;
    [SerializeField] private ShadowEffectManager shadowEffectManager;
    [SerializeField] private PlayerInventory playerInventory;

    [Header("Кнопка вытянуть карту")]
    [SerializeField] private Button drawCardButton;

    public GameState State { get; private set; } = GameState.Idle;
    private GameState CityState => WaitingForCity ? GameState.WaitingInCity : GameState.InCity;

    // Комната может закрыться раньше выгрузки сцены. Режим партии сохраняется до уничтожения GameManager.
    private bool _onlineSession;
    private bool _leavingOnlineSession;
    public static bool IsOnlineSession => OnlineRoom.IsInMatch || (Instance != null && Instance._onlineSession);

    /// <summary>Текущий личный ход игрока. Увеличивается после завершения ходов ИИ.</summary>
    public int TurnNumber { get; private set; }

    private GameEncounterController _encounter;
    // Создаётся после назначения Inspector-зависимостей; отдельных компонентов сцены не требует.
    private GameEncounterController Encounter => _encounter ??= new GameEncounterController(
        diceSystem, battleManager, cardManager, handManager,
        () => State, SetState, UpdatePhaseUI, EndPlayerTurn);

    public HandCardData.PlayTiming CurrentHandTiming => Encounter.CurrentHandTiming;
    public bool CanAdvancePhase => !IsGameOver && Encounter.CanAdvancePhase;

    // ─────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        ValidateReferences();
    }

    private void OnEnable()  => Subscribe();
    private void OnDisable() => Unsubscribe();

    // Start готовит только интерфейс. Партию начинает или восстанавливает GameSceneBootstrap.
    private void Start()
    {
        GetUIManager().ShowEndTurnButton(false);
    }

    /// <summary>
    /// Новая партия: первый личный ход и прибытие в стартовый город. Вызывает GameSceneBootstrap.
    /// Несколько имён — партия на нескольких игроков за одним компьютером; ей нужен каталог сохранений.
    /// </summary>
    public void BeginNewGame(IReadOnlyList<string> seatNames = null, SaveGameCatalog catalog = null)
    {
        if (_gameStarted)
        {
            Debug.LogWarning("[GameManager] Партия уже начата — повторный старт пропущен.");
            return;
        }
        // Характеристики партии к этому моменту уже инициализировал PlayerStats в Awake.
        _onlineSession = OnlineRoom.IsInMatch;
        InitializeSeats(seatNames, catalog);
        _gameStarted = true;
        StartTurn();
        playerToken.EnterStartCity();
        CheckBankruptcy();
        SeatTurnStarted?.Invoke(_activeSeat);
    }

    internal void StopOnlineSession()
    {
        if (!_onlineSession || _leavingOnlineSession) return;
        _leavingOnlineSession = true;
        StopAllCoroutines();
        AITurnManager.Instance?.StopProcessing();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Подписки
    // ─────────────────────────────────────────────────────────────────────

    private void Subscribe()
    {
        if (playerInventory != null) playerInventory.OnMoneyChanged += CheckBankruptcy;
        if (diceSystem    != null) diceSystem.OnDiceRolled     += OnDiceRolled;
        if (playerToken   != null) playerToken.OnArrivedAtCity += OnArrivedAtCity;
        if (drawCardButton != null) drawCardButton.onClick.AddListener(OnDrawCardButtonPressed);
    }

    private void Unsubscribe()
    {
        if (playerInventory != null) playerInventory.OnMoneyChanged -= CheckBankruptcy;
        if (diceSystem    != null) diceSystem.OnDiceRolled     -= OnDiceRolled;
        if (playerToken   != null) playerToken.OnArrivedAtCity -= OnArrivedAtCity;
        if (drawCardButton != null) drawCardButton.onClick.RemoveListener(OnDrawCardButtonPressed);
    }

    // ─────────────────────────────────────────────────────────────────────
    // FSM
    // ─────────────────────────────────────────────────────────────────────

    private void SetState(GameState newState)
    {
        if (IsGameOver) return;
        GameLog.Info($"FSM: {State} -> {newState}");
        State = newState;
        HandManager.Instance?.RefreshUI();
        UpdateDrawCardButton();
        UpdatePhaseUI();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Ход
    // ─────────────────────────────────────────────────────────────────────

    private void StartTurn()
    {
        TurnNumber++;
        Encounter.ResetBattleFlag();
        SetState(GameState.InCity);
    }

    private void OnDrawCardButtonPressed() => PlayerCommands.DrawCard(this);

    /// <summary>Вытянуть карту по команде игрока; в сетевой партии выполняется на всех компьютерах.</summary>
    public void DrawCard()
    {
        if (GameManager.IsGameplayBlocked) return;
        if (State != GameState.DrawingCard)
        {
            Debug.LogWarning($"[GameManager] DrawCard проигнорирован, состояние {State}");
            return;
        }

        // Блокируем повторное вытягивание до получения сигнала раскрытия.
        SetState(GameState.Idle);
        cardManager.DrawCard();
    }

    public void OnShadowCardRevealed() => Encounter.OnShadowCardRevealed();

    public void OnBattleCardRevealed() => Encounter.OnBattleCardRevealed();

    public void OnBattleForceEnded() => Encounter.OnBattleForceEnded();

    public void OnCardCancelled() => Encounter.OnCardCancelled();

    /// <summary>Кнопка продвигает фазу или завершает ход после карты либо боя караванов.</summary>
    public void RequestEndTurn() => AdvancePhase();

    public void AdvancePhase() => Encounter.AdvancePhase();

    private void EndPlayerTurn()
    {
        if (IsGameOver) return;
        CompleteEncounter();
        if (IsGameOver) return;
        FinishEndTurn();
    }

    private void CompleteEncounter()
    {
        // Блокировка действий до выплаты штрафа, тика эффектов и запуска ИИ.
        SetState(GameState.EndingTurn);
        Encounter.CompleteEncounter();
        _roadBattles.Clear();
        if (IsGameOver) return;
        shadowEffectManager?.ProcessTurn();
    }

    private void FinishEndTurn()
    {
        cardManager.HideEventCard();

        var ui = GetUIManager();
        ui.ClearEncounterText();
        ui.ShowDiceButton(false);

        // Дальше ходит следующий игрок круга или боты (GameManager.Seats).
        SetState(GameState.WaitingForAI);
        StartCoroutine(AdvanceTurnOrder());
    }

    // ─────────────────────────────────────────────────────────────────────
    // Кубик
    // ─────────────────────────────────────────────────────────────────────

    public void OnDiceRolled(int value) => Encounter.OnDiceRolled(value);

    // ─────────────────────────────────────────────────────────────────────
    // Движение
    // ─────────────────────────────────────────────────────────────────────

    public void OnPathSelected(PathCellInitializer path) => TrySelectPath(path);

    public void WaitInCity()
    {
        if (IsGameplayBlocked || State != GameState.WaitingInCity || !WaitingForCity) return;
        SetState(GameState.EndingTurn);
        GameSaveService.Find<CityPanel>()?.ClosePanel();
        shadowEffectManager?.ProcessTurn();
        if (!IsGameOver) FinishEndTurn();
    }

    /// <summary>Выход из города на путь. false — путь не принят, панель города должна остаться открытой.</summary>
    public bool TrySelectPath(PathCellInitializer path)
    {
        if (GameManager.IsGameplayBlocked) return false;
        if (State != GameState.InCity)
        {
            Debug.LogWarning($"[GameManager] Путь проигнорирован, состояние {State}");
            return false;
        }
        if (path == null) { Debug.LogError("[GameManager] Путь null!"); return false; }

        var seat = StoredSeat(_activeSeat);
        if (seat != null) seat.cityVisitTurn = 0;
        playerToken.StartPath(path);
        SetState(GameState.Moving);
        ContinueMovement();
        return true;
    }

    public void ContinueMovement()
    {
        if (GameManager.IsGameplayBlocked) return;
        if (State != GameState.Moving)
        {
            Debug.LogWarning($"[GameManager] ContinueMovement прерван, состояние {State}");
            return;
        }

        bool reachedCity = playerToken.AdvanceToken();

        if (reachedCity)
            SetState(CityState);
        else
        {
            ResolveRoadMeetings(_activeSeat);
            if (IsGameOver) return;
            SetState(_roadBattles.Count > 0 ? GameState.RoadBattleResult : GameState.DrawingCard);
        }
    }

    private void OnArrivedAtCity(City city)
    {
        LeaveRoad(_activeSeat);
        GameLog.Info($"[GameManager] Прибыли в {city.CityName}.");
        SetState(CityState);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Обратная совместимость
    // ─────────────────────────────────────────────────────────────────────

    public void CompleteEventPhase()
    {
        if (State == GameState.ResolvingEvent) AdvancePhase();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────

    private void UpdateDrawCardButton()
    {
        if (drawCardButton != null)
            drawCardButton.gameObject.SetActive(State == GameState.DrawingCard);
    }

    private void UpdatePhaseUI()
    {
        var ui = battleManager != null ? GetUIManager() : null;
        if (State == GameState.RoadBattleResult) ui?.DisplayRoadBattles(_roadBattles);
        ui?.ShowPhase(State, cardManager != null && cardManager.CurrentCard is BattleCardData, CanAdvancePhase);
    }

    private BattleUIManager GetUIManager() => battleManager.GetUIManager();

    private void ValidateReferences()
    {
        if (playerToken    == null) Debug.LogError("[GameManager] PlayerToken не назначен");
        if (diceSystem     == null) Debug.LogError("[GameManager] DiceSystem не назначен");
        if (battleManager  == null) Debug.LogError("[GameManager] BattleManager не назначен");
        if (cardManager    == null) Debug.LogError("[GameManager] CardManager не назначен");
        if (drawCardButton == null) Debug.LogWarning("[GameManager] DrawCardButton не назначен");
        if (playerInventory == null) Debug.LogWarning("[GameManager] PlayerInventory не назначен (нужен для проверки банкротства)");
    }
}
