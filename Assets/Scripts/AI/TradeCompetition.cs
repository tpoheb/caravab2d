using System;
using System.Collections.Generic;

/// <summary>Состояние рынка и груза после запланированной торговли одного бота.</summary>
internal sealed class TradeForecast
{
    public readonly AiStrategy Strategy;
    public readonly int Order;
    public readonly int Initiative;
    public readonly bool Waiting;
    public readonly CitySnapshot Origin;
    public readonly MarketForecast Source;
    public readonly CargoLot[] Cargo;
    public CitySnapshot Destination;
    public int Turns;
    public PathCellInitializer Departure;

    public TradeForecast(TraderSnapshot trader, int order, int goods, AiStrategy strategy = null,
        CitySnapshot origin = null, MarketForecast source = null)
    {
        Strategy = strategy;
        Order = order;
        Initiative = trader.Initiative;
        Waiting = trader.WaitingInCity;
        Origin = origin;
        Source = source;
        Cargo = new CargoLot[goods];
        for (int i = 0; i < goods; i++)
            Cargo[i] = new CargoLot(trader.GetAmount(i), trader.GetAveragePrice(i));
    }
}

/// <summary>
/// Прогноз на один ход. Время прибытия определяет очерёдность поставок,
/// порядок в очереди разрешает ничьи и определяет, кто первым занимает дорогу.
/// Все вычисления идут на копиях, ссылки Unity сравниваются только по идентичности.
/// </summary>
internal sealed class TradeCompetition
{
    private readonly GameSnapshot _snapshot;
    private readonly TradeForecast[] _plans;

    public TradeCompetition(GameSnapshot snapshot)
    {
        _snapshot = snapshot;
        _plans = new TradeForecast[snapshot.Traders.Count];
        for (int i = 0; i < _plans.Length; i++)
        {
            var trader = snapshot.Traders[i];
            if ((!trader.OnPath && !trader.WaitingInCity) || ReferenceEquals(trader.Destination, null)) continue;
            _plans[i] = new TradeForecast(trader, i, snapshot.Goods.Count)
            {
                Destination = snapshot.GetCity(trader.Destination),
                Turns = trader.TurnsToArrival
            };
        }
    }

    public TradeForecast Start(TraderSnapshot trader, AiStrategy strategy, CitySnapshot city)
    {
        int order = 0;
        while (order < _plans.Length && !ReferenceEquals(_snapshot.Traders[order], trader)) order++;
        return new TradeForecast(trader, order, _snapshot.Goods.Count, strategy, city, MarketBefore(city, order));
    }

    // На месте видны сделки предыдущих ботов. К моменту прибытия завершатся все сделки текущего хода.
    private MarketForecast MarketBefore(CitySnapshot city, int order)
    {
        for (int i = order - 1; i >= 0; i--)
            if (_plans[i]?.Origin == city) return new MarketForecast(_plans[i].Source);
        return new MarketForecast(city, _snapshot.Goods.Count);
    }

    public bool IsClaimed(PathCellInitializer path, int order)
    {
        for (int i = 0; i < order; i++)
            if (ReferenceEquals(_plans[i]?.Departure, path)) return true;
        return false;
    }

    // Уже ожидающие получили свои места раньше всех новых прибытий.
    private static int CompareVisits(TradeForecast a, TradeForecast b)
    {
        if (a.Waiting != b.Waiting) return a.Waiting ? -1 : 1;
        if (a.Turns != b.Turns) return a.Turns.CompareTo(b.Turns);
        if (a.Initiative != b.Initiative) return b.Initiative.CompareTo(a.Initiative);
        return a.Order.CompareTo(b.Order);
    }

    public MarketForecast AtArrival(CitySnapshot city, TradeForecast candidate, int length, out int serviceTurn)
    {
        var market = MarketBefore(city, _plans.Length);
        var earlier = new List<TradeForecast>();
        candidate.Turns = length;
        foreach (var plan in _plans)
        {
            if (plan == null || plan.Order == candidate.Order || plan.Destination != city) continue;
            if (CompareVisits(plan, candidate) < 0) earlier.Add(plan);
        }
        earlier.Sort(CompareVisits);
        int previousTurn = 0;
        int afterPlayers = _snapshot.AfterWaitingPlayers(city.City);
        foreach (var plan in earlier)
        {
            int visit = plan.Waiting ? plan.Turns : Math.Max(afterPlayers, Math.Max(previousTurn + 1, plan.Turns));
            market.RecoverSellPrices(_snapshot.PlayerSteps(previousTurn, visit));
            previousTurn = visit;
            for (int good = 0; good < plan.Cargo.Length && market.Gold > 0; good++)
                market.Sell(good, plan.Cargo[good]);
        }
        serviceTurn = Math.Max(afterPlayers, Math.Max(previousTurn + 1, length));
        market.RecoverSellPrices(_snapshot.PlayerSteps(previousTurn, serviceTurn));
        return market;
    }

    /// <summary>Уточняем параллельные планы в порядке очереди, независимо от порядка завершения задач.</summary>
    public static void Resolve(GameSnapshot snapshot, TurnIntent[] intents)
    {
        var competition = new TradeCompetition(snapshot);
        int departures = 0;
        foreach (var intent in intents)
        {
            var plan = intent?.Forecast;
            if (plan == null) continue;
            competition._plans[plan.Order] = plan;
            departures++;
        }
        if (departures < 2) return;

        // Более короткий путь у позднего участника может изменить выбор предыдущего.
        // Уточняем цепочку таких изменений, сохраняя зерно каждого бота при повторной оценке.
        for (int pass = 0; pass <= departures; pass++)
        {
            bool changed = false;
            for (int i = 0; i < intents.Length; i++)
            {
                var previous = intents[i]?.Forecast;
                if (previous == null) continue;
                var trader = snapshot.Traders[previous.Order];
                var next = previous.Strategy.Evaluate(snapshot, trader, new Random(trader.Seed), competition);
                changed |= !SameDecision(intents[i], next);
                intents[i] = next;
                competition._plans[previous.Order] = next.Forecast;
            }
            // После первого прохода известны также цены сделок в общих городах отправления.
            if (pass > 0 && !changed) break;
        }
    }

    private static bool SameDecision(TurnIntent a, TurnIntent b) =>
        ReferenceEquals(a.SelectedPath, b.SelectedPath) &&
        SameOrders(a.BuyOrders, b.BuyOrders) && SameOrders(a.SellOrders, b.SellOrders);

    private static bool SameOrders(List<TradeOrder> a, List<TradeOrder> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!ReferenceEquals(a[i].Item, b[i].Item) || a[i].Amount != b[i].Amount) return false;
        return true;
    }
}
