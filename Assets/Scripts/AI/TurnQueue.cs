using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>ИИ исполняют торговлю и движение по очереди, в порядке списка участников.</summary>
public class TurnQueue
{
    private readonly List<ITrader> _traders;
    private readonly WorldEconomy _economy;
    public int TurnNumber { get; private set; }
    public event Action<int> OnTurnStarted;
    public event Action<int> OnTurnResolved;
    public void RestoreTurnNumber(int turn) => TurnNumber = turn;

    public TurnQueue(List<ITrader> traders, WorldEconomy economy)
    {
        _traders = new List<ITrader>(traders);
        _economy = economy;
    }

    public IEnumerator ProcessTurnCoroutine()
    {
        while (PauseMenuController.IsPaused && !GameManager.IsGameOverActive) yield return null;
        if (GameManager.IsGameOverActive) yield break;
        TurnNumber++;
        OnTurnStarted?.Invoke(TurnNumber);
        var active = _traders.Where(t => t is not AITrader bot || !bot.IsEliminated).ToList();
        if (active.Count == 0)
        {
            OnTurnResolved?.Invoke(TurnNumber);
            yield break;
        }

        var aiTraders = active.OfType<AITrader>().ToList();
        // Общая очередь уже назначила места людям и ботам. При отдельном запуске ИИ
        // распределяем ещё не назначенные места между прибывающими ботами.
        var visits = new CityInitiative(TurnNumber);
        visits.AddBots(aiTraders);
        visits.Assign();
        foreach (var trader in aiTraders) trader.PrepareTurn();
        // Зерно хода берётся из GameRandom на главном потоке. Его состояние входит в сохранение,
        // поэтому после загрузки боты принимают те же решения.
        int seed = GameRandom.Range(0, int.MaxValue);
        var snapshot = _economy.TakeSnapshot(aiTraders, TurnNumber, seed);
        if (snapshot.Cities.Count == 0)
        {
            Debug.LogWarning("[TurnQueue] В снимке нет городов.");
            OnTurnResolved?.Invoke(TurnNumber);
            yield break;
        }

        // Один снимок для всех планов. Исполнение строго последовательное.
        var tasks = active.Select(trader => Task.Run(() => trader.PlanTurn(snapshot))).ToArray();
        var planning = Task.WhenAll(tasks);
        while (!planning.IsCompleted || PauseMenuController.IsPaused)
        {
            if (GameManager.IsGameOverActive) yield break;
            yield return null;
        }
        if (GameManager.IsGameOverActive) yield break;
        if (planning.IsFaulted) _ = planning.Exception;

        var intents = new TurnIntent[tasks.Length];
        for (int i = 0; i < tasks.Length; i++)
        {
            if (tasks[i].IsFaulted) Debug.LogException(tasks[i].Exception);
            else if (!tasks[i].IsCanceled) intents[i] = tasks[i].Result;
        }

        // Первичные решения независимы. Согласуем их на копиях рынков до первой реальной сделки.
        if (aiTraders.Count > 1)
        {
            var competition = Task.Run(() => TradeCompetition.Resolve(snapshot, intents));
            while (!competition.IsCompleted || PauseMenuController.IsPaused)
            {
                if (GameManager.IsGameOverActive) yield break;
                yield return null;
            }
            if (competition.IsFaulted)
            {
                Debug.LogException(competition.Exception);
                OnTurnResolved?.Invoke(TurnNumber);
                yield break;
            }
        }

        var claims = new PathClaims();
        foreach (var intent in intents)
        {
            while (PauseMenuController.IsPaused && !GameManager.IsGameOverActive) yield return null;
            if (GameManager.IsGameOverActive) yield break;
            // Ранее прошедший караван мог разорить следующего бота уже после планирования.
            if (intent == null || intent.Trader is AITrader { IsEliminated: true }) continue;
            // Последняя проверка для всех ITrader, включая тех, кто задаёт маршрут вручную.
            if (intent.Departs && intent.SelectedPath != null && !claims.TryClaim(intent.SelectedPath))
            {
                intent.BlockedPath = intent.SelectedPath;
                intent.SelectedPath = null;
                intent.Departs = false;
                intent.BuyOrders.Clear();
            }
            if (intent.BlockedPath != null && intent.Trader is AITrader blockedTrader)
                blockedTrader.NotifyPathBlocked(intent.BlockedPath);

            intent.Trader.ExecuteTrade(intent, _economy);
            yield return intent.Trader.ExecuteMovement(intent);
        }
        while (PauseMenuController.IsPaused && !GameManager.IsGameOverActive) yield return null;
        if (GameManager.IsGameOverActive) yield break;
        OnTurnResolved?.Invoke(TurnNumber);
    }
}
