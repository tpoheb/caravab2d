using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Управляет ИИ-торговцами. Не имеет своего цикла —
/// GameManager ждёт завершения всех ИИ перед следующим ходом игрока.
/// </summary>
public partial class AITurnManager : MonoBehaviour
{
    public static AITurnManager Instance { get; private set; }

    [Header("ИИ торговцы")]
    [SerializeField] private TraderProfile[] aiProfiles;
    [SerializeField] private City[]          aiStartCities;

    [Header("Экономика")]
    [SerializeField] private WorldEconomy worldEconomy;

    [Header("Настройки")]
    [Tooltip("Пауза между анимацией шага ИИ и следующим действием")]
    [SerializeField] private float stepDelay = 0.3f;

    private TurnQueue      _turnQueue;
    private List<AITrader> _aiTraders = new List<AITrader>();
    private bool           _isProcessing;

    public float StepDelay => stepDelay;
    public BotDifficulty Difficulty { get; private set; } = BotDifficulty.Normal;

    // ------------------------------------------------------------------
    // Unity
    // ------------------------------------------------------------------

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        InitAiTraders();
        InitTurnQueue();
    }

    // ------------------------------------------------------------------
    // Инициализация
    // ------------------------------------------------------------------

    private void InitAiTraders()
    {
        var flow = ApplicationFlow.Instance;
        Difficulty = flow != null ? flow.RequestedDifficulty : BotDifficulty.Normal;
        var profiles = flow != null && flow.RequestedProfiles != null ? flow.RequestedProfiles : aiProfiles;
        int count = flow != null && flow.RequestedBotCount >= 0 ? flow.RequestedBotCount : (profiles?.Length ?? 0);
        if (count > 0 && (profiles == null || profiles.Length == 0))
            throw new System.InvalidOperationException("Не настроены профили ботов.");
        for (int i = 0; i < count; i++)
        {
            var profile = profiles[i % profiles.Length];
            var startCity = aiStartCities != null && aiStartCities.Length > 0
                ? aiStartCities[i % aiStartCities.Length] : null;

            if (profile == null || profile.tokenPrefab == null)
            {
                Debug.LogError($"[AITurnManager] Не настроен профиль или префаб бота {i + 1}.");
                continue;
            }

            var go     = Instantiate(profile.tokenPrefab);
            go.name    = $"AITrader_{i + 1}";
            var trader = go.GetComponent<AITrader>();

            if (trader == null)
            {
                Debug.LogError($"[AITurnManager] Префаб '{profile.tokenPrefab.name}' не содержит AITrader.");
                Destroy(go);
                continue;
            }

            trader.Initialize(profile, startCity, worldEconomy, Difficulty, i + 1);
            if (startCity != null) go.transform.position = startCity.transform.position;
            _aiTraders.Add(trader);

            Debug.Log($"[AITurnManager] Создан ИИ: {profile.displayName} в городе {startCity?.CityName ?? "NULL"}");
        }
    }

    private void InitTurnQueue()
    {
        var traders = new List<ITrader>(_aiTraders);
        _turnQueue  = new TurnQueue(traders, worldEconomy);

        _turnQueue.OnTurnStarted  += t => Debug.Log($"[TurnQueue] Ход {t} начался");
        _turnQueue.OnTurnResolved += t => Debug.Log($"[TurnQueue] Ход {t} завершён");
    }

    // ------------------------------------------------------------------
    // Вызывается из GameManager.RequestEndTurn()
    // ------------------------------------------------------------------

    /// <summary>
    /// Запускает один ход всех ИИ.
    /// GameManager вызывает это сразу после того как обработал ход игрока.
    /// </summary>
    public void ProcessAITurn()
    {
        if (GameManager.IsGameOverActive) return;
        if (_isProcessing)
        {
            Debug.LogWarning("[AITurnManager] Ход уже обрабатывается — пропускаем.");
            return;
        }

        StartCoroutine(ProcessAITurnAndWait());
    }

    public IEnumerator ProcessAITurnAndWait()
    {
        if (GameManager.IsGameOverActive) yield break;
        while (_isProcessing) yield return null;
        if (_turnQueue == null) yield break;
        _isProcessing = true;
        try
        {
            yield return _turnQueue.ProcessTurnCoroutine();
        }
        finally
        {
            _isProcessing = false;
        }
    }
    // ------------------------------------------------------------------
    // Доступ
    // ------------------------------------------------------------------

    public IReadOnlyList<AITrader> AiTraders => _aiTraders;

    public void StopForGameOver()
    {
        StopAllCoroutines();
        _isProcessing = false;
    }
}
