using System;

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

        // Сначала продаём на месте. В следующий город попадёт только оставшийся груз.
        int projectedGold = self.Gold, cityGold = city.Gold;
        var cargo = new int[snapshot.Goods.Count];
        for (int good = 0; good < cargo.Length; good++)
        {
            cargo[good] = self.GetAmount(good);
            if (cargo[good] <= 0 || !city.TryGetMarket(good, out var market)) continue;
            var sale = PlanSale(market.Sell, cargo[good], self.GetAveragePrice(good), cityGold);
            if (sale.amount == 0) continue;
            cityGold -= sale.revenue;
            projectedGold += sale.revenue;
            cargo[good] -= sale.amount;
            intent.SellOrders.Add(new TradeOrder { Item = snapshot.Goods[good].Item, Amount = sale.amount });
        }

        if (city.Paths.Count == 0) return intent;
        int budget = (int)((long)projectedGold * BudgetPercent(_difficulty) / 100);
        var resale = new PriceCurve[cargo.Length];
        int route = -1, goodToBuy = -1, quantity = 0, routes = 0;
        double bestScore = 0;
        for (int i = 0; i < city.Paths.Count && i < city.Destinations.Count; i++)
        {
            var destination = snapshot.GetCity(city.Destinations[i]);
            if (destination == null || destination.Gold <= 0) continue;

            var (cargoProfit, goldLeft) = ForecastCargo(destination, self, cargo, resale);
            var purchase = ChoosePurchase(city, self, cargo, resale, budget, goldLeft, random);
            double profit = cargoProfit + purchase.profit;
            if (profit <= 0) continue;
            int length = i < city.RouteLengths.Count ? Math.Max(1, city.RouteLengths[i]) : 1;
            double score = profit / length;
            if (!PreferCandidate(score, bestScore, ++routes, random)) continue;
            bestScore = score;
            route = i;
            goodToBuy = purchase.good;
            quantity = purchase.amount;
        }

        // Если соседи ничего не выкупят, продолжаем путь без закупки.
        intent.SelectedPath = city.Paths[route >= 0 ? route : random.Next(city.Paths.Count)];
        if (quantity > 0)
            intent.BuyOrders.Add(new TradeOrder { Item = snapshot.Goods[goodToBuy].Item, Amount = quantity, MaxCost = budget });
        return intent;
    }

    // Сложный бот берёт лучший вариант. У остальных каждый из n подходящих вариантов равновероятен.
    private bool PreferCandidate(double score, double bestScore, int n, Random random) =>
        _difficulty == BotDifficulty.Hard ? score > bestScore : random.Next(n) == 0;

    /// <summary>Город выкупает груз в порядке товаров снимка. Все товары расходуют одну казну.</summary>
    private static (double profit, int goldLeft) ForecastCargo(CitySnapshot destination, TraderSnapshot self,
        int[] cargo, PriceCurve[] resale)
    {
        int gold = destination.Gold;
        double profit = 0;
        for (int good = 0; good < cargo.Length; good++)
        {
            resale[good] = default;
            if (!destination.TryGetMarket(good, out var market)) continue;
            var sell = market.Sell;
            if (cargo[good] == 0)
            {
                resale[good] = sell;
                continue;
            }

            float average = self.GetAveragePrice(good);
            var sale = PlanSale(sell, cargo[good], average, gold);
            gold -= sale.revenue;
            profit += sale.revenue - (double)average * sale.amount;
            // Докупаем этот товар только после полного выкупа имеющегося, по следующей цене кривой.
            if (sale.amount == cargo[good])
                resale[good] = new PriceCurve(sale.nextPrice, sell.Min, sell.Max, sell.Volatility);
        }
        return (profit, gold);
    }

    /// <summary>Бот покупает один вид товара. Каждая альтернатива использует один и тот же остаток казны.</summary>
    private (int good, int amount, int profit) ChoosePurchase(CitySnapshot city, TraderSnapshot self,
        int[] cargo, PriceCurve[] resale, int budget, int goldLeft, Random random)
    {
        (int good, int amount, int profit) choice = (-1, 0, 0);
        if (budget <= 0 || goldLeft <= 0) return choice;
        int options = 0;
        for (int good = 0; good < cargo.Length; good++)
        {
            if (resale[good].Price <= 0 || !city.TryGetMarket(good, out var source) ||
                source.Stock <= 0 || source.Buy.Price <= 0) continue;
            var (amount, profit) = PlanPurchase(source, resale[good], budget, goldLeft, cargo[good], self.GetAveragePrice(good));
            if (amount > 0 && PreferCandidate(profit, choice.profit, ++options, random))
                choice = (good, amount, profit);
        }
        return choice;
    }

    /// <summary>Одни правила продажи для текущего города и прогноза в конце дороги.</summary>
    private static (int amount, int revenue, float nextPrice) PlanSale(PriceCurve sell, int held,
        float averagePrice, int gold)
    {
        float price = sell.Price;
        int amount = 0, revenue = 0;
        while (amount < held)
        {
            int unit = (int)MarketPricing.UnitPrice(price);
            if (unit <= averagePrice || unit > gold - revenue) break;
            revenue += unit;
            amount++;
            price = MarketPricing.NextSellPrice(price, sell);
        }
        return (amount, revenue, price);
    }

    /// <summary>За каждую единицу должны суметь заплатить и бот при закупке, и город при перепродаже.</summary>
    private static (int amount, int profit) PlanPurchase(GoodMarket source, PriceCurve sell, int budget,
        int gold, int held, float averagePrice)
    {
        float buyPrice = source.Buy.Price, sellPrice = sell.Price;
        int amount = 0, spent = 0, revenue = 0;
        while (amount < source.Stock)
        {
            int buy = (int)MarketPricing.UnitPrice(buyPrice), payout = (int)MarketPricing.UnitPrice(sellPrice);
            if (buy > budget - spent || payout > gold - revenue || payout <= buy) break;
            // После докупки бот сможет продать весь товар только по цене выше новой средней.
            if (held > 0 && payout <= (averagePrice * held + spent + buy) / (held + amount + 1)) break;
            spent += buy;
            revenue += payout;
            amount++;
            buyPrice = MarketPricing.NextBuyPrice(buyPrice, source.Buy);
            sellPrice = MarketPricing.NextSellPrice(sellPrice, sell);
        }
        return (amount, revenue - spent);
    }
}
