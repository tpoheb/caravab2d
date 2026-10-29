using System;
using System.Collections.Generic;

public enum BotDifficulty { Normal = 0, Easy = 1, Hard = 2 }

/// <summary>Прежняя стратегия торговли и случайного пути, использующая только копию рынка.</summary>
public class AiStrategy
{
    private readonly Random _random = new Random(Guid.NewGuid().GetHashCode());
    private readonly BotDifficulty _difficulty;

    public AiStrategy(TraderProfile profile, WorldEconomy economy, BotDifficulty difficulty = BotDifficulty.Normal)
    { _difficulty = difficulty; }

    public TurnIntent Evaluate(GameSnapshot snapshot, AITrader trader)
    {
        var intent = new TurnIntent { Trader = trader };
        var city = snapshot.GetCity(trader.CurrentCity);
        if (city == null) return intent;
        int projectedGold = trader.Gold;

        foreach (var goodId in snapshot.AllGoods)
        {
            int held = trader.Inventory.GetAmount(goodId);
            float sellPrice = city.GetSellPrice(goodId);
            if (held > 0 && sellPrice > trader.GetAveragePurchasePrice(goodId))
            {
                intent.SellOrders.Add(new TradeOrder { GoodId = goodId, Amount = held });
                projectedGold += (int)Math.Round(sellPrice * held);
            }
        }

        int budgetPercent = _difficulty == BotDifficulty.Easy ? 8 : _difficulty == BotDifficulty.Hard ? 30 : 15;
        int budget = (int)((long)projectedGold * budgetPercent / 100);
        if (_difficulty == BotDifficulty.Hard)
        {
            PlanProfitableRoute(snapshot, trader, city, budget, intent);
            return intent;
        }
        var affordableGoods = new List<string>();
        foreach (var goodId in snapshot.AllGoods)
        {
            float price = city.GetPrice(goodId);
            if (city.GetStock(goodId) > 0 && price > 0 && price <= budget)
                affordableGoods.Add(goodId);
        }
        if (affordableGoods.Count > 0)
        {
            string goodId = affordableGoods[_random.Next(affordableGoods.Count)];
            int amount = Math.Min((int)Math.Floor(budget / city.GetPrice(goodId)), city.GetStock(goodId));
            if (amount > 0) intent.BuyOrders.Add(new TradeOrder { GoodId = goodId, Amount = amount });
        }

        if (city.Paths.Count > 0) intent.SelectedPath = city.Paths[_random.Next(city.Paths.Count)];
        return intent;
    }

    private void PlanProfitableRoute(GameSnapshot snapshot, AITrader trader, CitySnapshot city,
        int budget, TurnIntent intent)
    {
        if (city.Paths.Count == 0) return;
        int bestRoute = _random.Next(city.Paths.Count);
        double bestScore = 0;
        string bestGood = null;
        int bestAmount = 0;
        for (int i = 0; i < city.Paths.Count && i < city.Destinations.Count; i++)
        {
            var destination = snapshot.GetCity(city.Destinations[i]);
            if (destination == null) continue;
            double cargoProfit = 0, purchaseProfit = 0;
            string purchaseGood = null;
            int purchaseAmount = 0;
            foreach (string good in snapshot.AllGoods)
            {
                float sale = destination.GetSellPrice(good);
                // Уже проданный на этом ходу груз не учитываем второй раз.
                bool sold = intent.SellOrders.Exists(order => order.GoodId == good);
                if (!sold) cargoProfit += trader.Inventory.GetAmount(good) *
                    Math.Max(0, sale - trader.GetAveragePurchasePrice(good));
                float price = city.GetPrice(good);
                if (price <= 0 || sale <= price) continue;
                int amount = Math.Min(city.GetStock(good), (int)Math.Floor(budget / price));
                double profit = amount * (sale - price);
                if (profit <= purchaseProfit) continue;
                purchaseProfit = profit; purchaseGood = good; purchaseAmount = amount;
            }
            int length = i < city.RouteLengths.Count ? Math.Max(1, city.RouteLengths[i]) : 1;
            double score = (cargoProfit + purchaseProfit) / length;
            if (score <= bestScore) continue;
            bestScore = score; bestRoute = i; bestGood = purchaseGood; bestAmount = purchaseAmount;
        }
        intent.SelectedPath = city.Paths[bestRoute];
        if (bestGood != null && bestAmount > 0)
            intent.BuyOrders.Add(new TradeOrder { GoodId = bestGood, Amount = bestAmount });
    }
}
