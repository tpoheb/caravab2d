using System;
using System.Collections.Generic;

public enum BotDifficulty { Normal = 0, Easy = 1, Hard = 2 }

/// <summary>
/// Торговая стратегия бота. Работает только с копией мира (GameSnapshot) и снимком своего торговца,
/// живые объекты и Unity API не читает. Цены считаются по той же кривой, что у игрока (MarketPricing):
/// каждая следующая единица партии дороже при покупке и дешевле при продаже.
/// </summary>
public class AiStrategy
{
    private readonly BotDifficulty _difficulty;

    public AiStrategy(BotDifficulty difficulty = BotDifficulty.Normal) => _difficulty = difficulty;

    /// <summary>Доля прогнозируемого капитала, которую бот тратит на закупку.</summary>
    public static int BudgetPercent(BotDifficulty difficulty) =>
        difficulty == BotDifficulty.Easy ? 8 : difficulty == BotDifficulty.Hard ? 30 : 15;

    public TurnIntent Evaluate(GameSnapshot snapshot, TraderSnapshot self, Random random) =>
        Evaluate(snapshot, self, random, new TradeCompetition(snapshot));

    internal TurnIntent Evaluate(GameSnapshot snapshot, TraderSnapshot self, Random random, TradeCompetition competition)
    {
        var intent = new TurnIntent { Trader = self.Trader };
        var city = snapshot.GetCity(self.CurrentCity);
        if (city == null) return intent;

        // Местные продажи выполняются и тогда, когда все дороги уже заняты.
        var plan = competition.Start(self, this, city);
        intent.Forecast = plan;
        int projectedGold = self.Gold;
        for (int good = 0; good < plan.Cargo.Length; good++)
        {
            var held = plan.Cargo[good];
            var sale = plan.Source.Sell(good, held);
            if (sale.amount == 0) continue;
            projectedGold += sale.revenue;
            plan.Cargo[good] = new CargoLot(held.Amount - sale.amount, held.Average);
            intent.SellOrders.Add(new TradeOrder { Item = snapshot.Goods[good].Item, Amount = sale.amount });
        }

        int budget = (int)((long)projectedGold * BudgetPercent(_difficulty) / 100);
        var resale = new PriceCurve[plan.Cargo.Length];
        var available = new List<int>(city.Paths.Count);
        int route = -1, goodToBuy = -1, quantity = 0, routes = 0;
        double bestScore = 0;
        for (int i = 0; i < city.Paths.Count; i++)
        {
            var path = city.Paths[i];
            if (ReferenceEquals(path, null)) continue;
            if (competition.IsClaimed(path, plan.Order))
            {
                intent.BlockedPath ??= path;
                continue;
            }
            available.Add(i);
            if (i >= city.Destinations.Count) continue;
            var destination = snapshot.GetCity(city.Destinations[i]);
            if (destination == null) continue;

            int length = city.RouteLength(i);
            var market = competition.AtArrival(destination, plan, length, out int serviceTurn);
            if (market.Gold <= 0) continue;
            double cargoProfit = ForecastCargo(market, plan.Cargo, resale);
            var purchase = ChoosePurchase(plan.Source, plan.Cargo, resale, budget, market.Gold, random);
            double profit = cargoProfit + purchase.profit;
            if (profit <= 0) continue;
            double score = profit / serviceTurn;
            if (!PreferCandidate(score, bestScore, ++routes, random)) continue;
            bestScore = score;
            route = i;
            goodToBuy = purchase.good;
            quantity = purchase.amount;
        }

        if (available.Count == 0) return intent;
        // Если соседи ничего не выкупят, продолжаем путь по свободной дороге без закупки.
        if (route < 0) route = available[random.Next(available.Count)];
        intent.BlockedPath = null;
        intent.Departs = true;
        intent.SelectedPath = plan.Departure = city.Paths[route];
        plan.Turns = city.RouteLength(route);
        if (route < city.Destinations.Count) plan.Destination = snapshot.GetCity(city.Destinations[route]);
        if (quantity > 0)
        {
            plan.Cargo[goodToBuy] = plan.Source.Buy(goodToBuy, quantity, plan.Cargo[goodToBuy]);
            intent.BuyOrders.Add(new TradeOrder { Item = snapshot.Goods[goodToBuy].Item, Amount = quantity, MaxCost = budget });
        }
        return intent;
    }

    // Сложный бот берёт лучший вариант. У остальных каждый из n подходящих вариантов равновероятен.
    private bool PreferCandidate(double score, double bestScore, int n, Random random) =>
        _difficulty == BotDifficulty.Hard ? score > bestScore : random.Next(n) == 0;

    /// <summary>Город выкупает груз в порядке товаров снимка. Все товары расходуют одну казну.</summary>
    private static double ForecastCargo(MarketForecast market, CargoLot[] cargo, PriceCurve[] resale)
    {
        double profit = 0;
        for (int good = 0; good < cargo.Length; good++)
        {
            var sale = market.Sell(good, cargo[good]);
            profit += sale.revenue - (double)cargo[good].Average * sale.amount;
            // Докупаем этот товар только после полного выкупа имеющегося, по следующей цене кривой.
            resale[good] = sale.amount == cargo[good].Amount ? market[good].Sell : default;
        }
        return profit;
    }

    /// <summary>Бот покупает один вид товара. Каждая альтернатива использует один и тот же остаток казны.</summary>
    private (int good, int amount, int profit) ChoosePurchase(MarketForecast city, CargoLot[] cargo,
        PriceCurve[] resale, int budget, int goldLeft, Random random)
    {
        (int good, int amount, int profit) choice = (-1, 0, 0);
        if (budget <= 0 || goldLeft <= 0) return choice;
        int options = 0;
        for (int good = 0; good < cargo.Length; good++)
        {
            var source = city[good];
            if (resale[good].Price <= 0 || source.Stock <= 0 || source.Buy.Price <= 0) continue;
            var (amount, profit) = PlanPurchase(source, resale[good], budget, goldLeft, cargo[good]);
            if (amount > 0 && PreferCandidate(profit, choice.profit, ++options, random))
                choice = (good, amount, profit);
        }
        return choice;
    }

    /// <summary>За каждую единицу должны суметь заплатить и бот при закупке, и город при перепродаже.</summary>
    private static (int amount, int profit) PlanPurchase(GoodMarket source, PriceCurve sell, int budget,
        int gold, CargoLot held)
    {
        float buyPrice = source.Buy.Price, sellPrice = sell.Price;
        int amount = 0, spent = 0, revenue = 0;
        while (amount < source.Stock)
        {
            int buy = (int)MarketPricing.UnitPrice(buyPrice), payout = (int)MarketPricing.UnitPrice(sellPrice);
            if (buy > budget - spent || payout > gold - revenue || payout <= buy) break;
            // После докупки бот сможет продать весь товар только по цене выше новой средней.
            if (held.Amount > 0 && payout <= (held.Average * held.Amount + spent + buy) / (held.Amount + amount + 1)) break;
            spent += buy;
            revenue += payout;
            amount++;
            buyPrice = MarketPricing.NextBuyPrice(buyPrice, source.Buy);
            sellPrice = MarketPricing.NextSellPrice(sellPrice, sell);
        }
        return (amount, revenue - spent);
    }
}
