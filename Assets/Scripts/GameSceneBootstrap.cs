using System;
using UnityEngine;

/// <summary>
/// Точка сборки игровой сцены: связывает системы и запускает партию в явном порядке.
/// Правило сцены: Awake компонентов готовит только их собственное состояние, Start — интерфейс;
/// создание ботов, новая партия и восстановление сохранения выполняются только здесь.
/// Порядок 1000: Start bootstrap вызывается после Start остальных компонентов сцены.
/// </summary>
[DefaultExecutionOrder(1000)]
public sealed class GameSceneBootstrap : MonoBehaviour
{
    public static GameSceneBootstrap Instance { get; private set; }

    [Header("Системы партии")]
    [SerializeField] private GameManager gameManager;
    [SerializeField] private AITurnManager aiTurnManager;

    /// <summary>Системы связаны и боты созданы: можно начинать новую партию или восстанавливать сохранение.</summary>
    public bool IsInitialized { get; private set; }

    /// <summary>Причина неудачного запуска сцены; меню возвращает игрока назад с этим текстом.</summary>
    public string InitializationError { get; private set; }

    /// <summary>Партия начата или восстановлена; повторный запуск в этой сцене запрещён.</summary>
    public bool IsSessionStarted { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("[GameSceneBootstrap] Второй bootstrap в сцене отключён.", this);
            Destroy(this);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        try
        {
            if (gameManager == null) throw new InvalidOperationException("GameManager не назначен в GameSceneBootstrap.");
            // Состав ботов задаёт меню; при прямом запуске сцены — Inspector AITurnManager.
            var flow = ApplicationFlow.Instance;
            if (aiTurnManager != null)
                aiTurnManager.Initialize(flow != null ? flow.RequestedBotCount : -1,
                    flow != null ? flow.RequestedDifficulty : BotDifficulty.Normal,
                    flow != null ? flow.RequestedProfiles : null);
            IsInitialized = true;
        }
        catch (Exception exception)
        {
            InitializationError = exception.Message;
            Debug.LogException(exception);
            return;
        }

        // Загрузкой из меню управляет ApplicationFlow: он сам вызовет BeginNewGame или Restore.
        // Прямой запуск сцены в Editor начинает новую партию сразу.
        var driver = ApplicationFlow.Instance;
        if (driver == null || !driver.IsLoadingSession) BeginNewGame();
    }

    /// <summary>Новая партия: первый ход и прибытие в стартовый город. Несколько имён — игроки за одним компьютером.</summary>
    public void BeginNewGame(System.Collections.Generic.IReadOnlyList<string> seatNames = null)
    {
        RequireNotStarted();
        IsSessionStarted = true;
        gameManager.BeginNewGame(seatNames, ApplicationFlow.Instance != null ? ApplicationFlow.Instance.Catalog : null);
    }

    /// <summary>Проверяет и восстанавливает сохранение; стартовое прибытие новой партии не выполняется.</summary>
    public void Restore(CaravanSaveData data, SaveGameCatalog catalog)
    {
        RequireNotStarted();
        GameSaveService.Validate(data, catalog);
        IsSessionStarted = true;
        gameManager.RestoreSave(data, catalog);
    }

    private void RequireNotStarted()
    {
        if (!IsInitialized)
            throw new InvalidOperationException("Сцена игры не готова: " + (InitializationError ?? "инициализация не завершена") + ".");
        if (IsSessionStarted)
            throw new InvalidOperationException("Партия в этой сцене уже начата.");
    }
}
