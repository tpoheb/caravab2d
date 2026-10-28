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

    [Header("UI выбора кубика (Старая Карта)")]
    [Tooltip("Панель с кнопками 1–6 для выбора значения кубика атаки")]
    [SerializeField] private GameObject diceChoicePanel;

    [Header("UI выбора товара (Мистический Узел)")]
    [Tooltip("Панель выбора товара для удвоения")]
    [SerializeField] private GameObject doubleGoodsPanelPrefab;
    [SerializeField] private Transform uiRoot;

    public GameState State { get; private set; } = GameState.Idle;

    /// <summary>Текущий личный ход игрока. Увеличивается после завершения ходов ИИ.</summary>
    public int TurnNumber { get; private set; }

    private GameEncounterController _encounter;
    // Создаётся после назначения Inspector-зависимостей; отдельных компонентов сцены не требует.
    private GameEncounterController Encounter => _encounter ??= new GameEncounterController(
        diceSystem, battleManager, cardManager, handManager, diceChoicePanel,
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

    private void Start()
    {
        GetUIManager().ShowEndTurnButton(false);
        playerStats.Initialize();
        _gameStarted = true;
        StartTurn();
        CheckBankruptcy();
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
        Debug.Log($"FSM: {State} -> {newState}");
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

    private void OnDrawCardButtonPressed()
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

    /// <summary>Общая кнопка продолжает текущую фазу; ход заканчивается только после постфазы.</summary>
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
        if (IsGameOver) return;
        shadowEffectManager?.ProcessTurn();
    }

    private void FinishEndTurn()
    {
        cardManager.HideEventCard();

        var ui = GetUIManager();
        ui.ClearEventText();
        ui.ShowDiceButton(false);

        SetState(GameState.WaitingForAI);
        StartCoroutine(WaitForAIAndBeginPlayerTurn());
    }

    private System.Collections.IEnumerator WaitForAIAndBeginPlayerTurn()
    {
        if (IsGameOver) yield break;
        if (AITurnManager.Instance != null)
            yield return AITurnManager.Instance.ProcessAITurnAndWait();

        while (PauseMenuController.IsPaused && !IsGameOver) yield return null;
        if (IsGameOver) yield break;

        // Начинается следующий личный ход. Вход в город не завершает его:
        // после городских действий OnPathSelected приведёт на первую клетку.
        TurnNumber++;
        SetState(GameState.Moving);
        ContinueMovement();
        GameSaveService.TryAutosave();
    }

    // ─────────────────────────────────────────────────────────────────────
    // Кубик
    // ─────────────────────────────────────────────────────────────────────

    public void OnDiceRolled(int value) => Encounter.OnDiceRolled(value);

    // ─────────────────────────────────────────────────────────────────────
    // Карты руки — UI промпты
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Показывает панель выбора числа кубика (1–6).
    /// Кнопки в панели должны вызывать OnDiceChoiceSelected(int value).
    /// Активируется картой "Старая Карта".
    /// </summary>
    public void PromptDiceChoice() => Encounter.PromptDiceChoice();

    /// <summary>
    /// Вызывается кнопкой в diceChoicePanel.
    /// </summary>
    public void OnDiceChoiceSelected(int value) => Encounter.OnDiceChoiceSelected(value);

    public bool IsChoosingDice => Encounter.IsChoosingDice;

    /// <summary>
    /// Показывает UI выбора товара для удвоения (Мистический Узел).
    /// После выбора игрок вызывает OnDoubleGoodsSelected(Item item).
    /// </summary>
    public void PromptDoubleGoods() => HandCardActions.PromptDoubleGoods(playerInventory, doubleGoodsPanelPrefab);

    /// <summary>
    /// Коллбэк для будущего UI выбора товара.
    /// Вызвать из GoodsSelectorUI когда он будет готов.
    /// </summary>
    public void OnDoubleGoodsSelected(Item item) => HandCardActions.DoubleGoods(playerInventory, item);

    // ─────────────────────────────────────────────────────────────────────
    // Движение
    // ─────────────────────────────────────────────────────────────────────

    public void OnPathSelected(PathCellInitializer path)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (State != GameState.InCity)
        {
            Debug.LogWarning($"[GameManager] Путь проигнорирован, состояние {State}");
            return;
        }
        if (path == null) { Debug.LogError("[GameManager] Путь null!"); return; }

        playerToken.StartPath(path);
        SetState(GameState.Moving);
        ContinueMovement();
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
            SetState(GameState.InCity);
        else
            SetState(GameState.DrawingCard);
    }

    private void OnArrivedAtCity(City city)
    {
        Debug.Log($"[GameManager] Прибыли в {city.CityName}.");
        SetState(GameState.InCity);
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
        if (playerInventory == null) Debug.LogWarning("[GameManager] PlayerInventory не назначен (нужен для DoubleGoods)");
    }
}
