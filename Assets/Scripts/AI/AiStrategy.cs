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

    public TurnIntent Evaluate(GameSnapshot snapshot, TraderSnapshot self, Random random)
    {
        var intent = new TurnIntent { Trader = self.Trader };
        var city = snapshot.GetCity(self.CurrentCity);
        if (city == null) return intent;

        // Продажа: пока следующая единица дороже средней цены покупки и город может заплатить.
        int projectedGold = self.Gold, cityGold = city.Gold;
        var soldAmounts = new Dictionary<int, int>();
        for (int good = 0; good < snapshot.Goods.Count; good++)
        {
            int held = self.GetAmount(good);
            if (held <= 0 || !city.TryGetMarket(good, out var market)) continue;
            int amount = ProfitableSale(market.Sell, held, self.GetAveragePrice(good));
            amount = MarketPricing.MaxSellQuantity(market.Sell, cityGold, amount);
            if (amount <= 0) continue;
            int revenue = MarketPricing.QuoteSell(market.Sell, amount);
            cityGold -= revenue;
            projectedGold += revenue;
            soldAmounts[good] = amount;
            intent.SellOrders.Add(new TradeOrder { Item = snapshot.Goods[good].Item, Amount = amount });
        }

        int budget = (int)((long)projectedGold * BudgetPercent(_difficulty) / 100);
        if (_difficulty == BotDifficulty.Hard)
        {
            PlanProfitableRoute(snapshot, self, city, budget, soldAmounts, random, intent);
            return intent;
        }

        // Лёгкий и обычный бот: случайный доступный товар и случайная дорога.
        var affordable = new List<int>();
        for (int good = 0; good < snapshot.Goods.Count; good++)
            if (city.TryGetMarket(good, out var market) && market.Stock > 0 && market.Buy.Price > 0 &&
                MarketPricing.UnitPrice(market.Buy.Price) <= budget)
                affordable.Add(good);
        if (affordable.Count > 0)
        {
            int good = affordable[random.Next(affordable.Count)];
            city.TryGetMarket(good, out var market);
            int amount = MarketPricing.MaxBuyQuantity(market.Buy, budget, market.Stock);
            if (amount > 0)
                intent.BuyOrders.Add(new TradeOrder { Item = snapshot.Goods[good].Item, Amount = amount, MaxCost = budget });
        }

        if (city.Paths.Count > 0) intent.SelectedPath = city.Paths[random.Next(city.Paths.Count)];
        return intent;
    }

    /// <summary>Сложный бот: соседний город с наибольшей ожидаемой прибылью на клетку пути.</summary>
    private static void PlanProfitableRoute(GameSnapshot snapshot, TraderSnapshot self, CitySnapshot city,
        int budget, Dictionary<int, int> soldAmounts, Random random, TurnIntent intent)
    {
        if (city.Paths.Count == 0) return;
        int bestRoute = random.Next(city.Paths.Count);
        double bestScore = 0;
        int bestGood = -1, bestAmount = 0;
        for (int i = 0; i < city.Paths.Count && i < city.Destinations.Count; i++)
        {
            var destination = snapshot.GetCity(city.Destinations[i]);
            if (destination == null) continue;
            double cargoProfit = 0, purchaseProfit = 0;
            int purchaseGood = -1, purchaseAmount = 0;
            for (int good = 0; good < snapshot.Goods.Count; good++)
            {
                if (!destination.TryGetMarket(good, out var target)) continue;

                // Груз, оставшийся после продажи здесь, оценивается по кривой продажи в городе назначения.
                int cargo = self.GetAmount(good) - (soldAmounts.TryGetValue(good, out var sold) ? sold : 0);
                if (cargo > 0)
                    cargoProfit += Math.Max(0, MarketPricing.QuoteSell(target.Sell, cargo) - cargo * self.GetAveragePrice(good));

                if (!city.TryGetMarket(good, out var source)) continue;
                var (amount, profit) = BestPurchase(source.Buy, source.Stock, target.Sell, budget);
                if (amount <= 0 || profit <= purchaseProfit) continue;
                purchaseProfit = profit; purchaseGood = good; purchaseAmount = amount;
            }
            int length = i < city.RouteLengths.Count ? Math.Max(1, city.RouteLengths[i]) : 1;
            double score = (cargoProfit + purchaseProfit) / length;
            if (score <= bestScore) continue;
            bestScore = score; bestRoute = i; bestGood = purchaseGood; bestAmount = purchaseAmount;
        }
        intent.SelectedPath = city.Paths[bestRoute];
        if (bestGood >= 0 && bestAmount > 0)
            intent.BuyOrders.Add(new TradeOrder { Item = snapshot.Goods[bestGood].Item, Amount = bestAmount, MaxCost = budget });
    }

    /// <summary>Сколько единиц продать: пока цена следующей единицы выше средней цены покупки.</summary>
    private static int ProfitableSale(PriceCurve sell, int held, float averagePrice)
    {
        float price = sell.Price;
        int amount = 0;
        while (amount < held && MarketPricing.UnitPrice(price) > averagePrice)
        {
            amount++;
            price = MarketPricing.NextSellPrice(price, sell);
        }
        return amount;
    }

    /// <summary>Закупка под перепродажу: пока следующая единица дешевле выручки за неё и хватает бюджета.</summary>
    private static (int amount, double profit) BestPurchase(PriceCurve buy, int stock, PriceCurve sell, int budget)
    {
        float buyPrice = buy.Price, sellPrice = sell.Price;
        int amount = 0, spent = 0;
        double profit = 0;
        while (amount < stock)
        {
            float unitBuy = MarketPricing.UnitPrice(buyPrice), unitSell = MarketPricing.UnitPrice(sellPrice);
            if (unitSell <= unitBuy || spent + unitBuy > budget) break;
            spent += (int)unitBuy;
            profit += unitSell - unitBuy;
            amount++;
            buyPrice = MarketPricing.NextBuyPrice(buyPrice, buy);
            sellPrice = MarketPricing.NextSellPrice(sellPrice, sell);
        }
        return (amount, profit);
    }
}
