/// <summary>Один вид груза после местных сделок или на уже начатом маршруте.</summary>
internal readonly struct CargoLot
{
    public readonly int Amount;
    public readonly float Average;

    public CargoLot(int amount, float average)
    {
        Amount = amount;
        Average = average;
    }
}

/// <summary>
/// Рабочая копия рынка для одного варианта сделки. Цены покупки и продажи меняются
/// вместе по правилам MarketPricing. Ни снимок, ни рынок сцены не изменяются.
/// </summary>
internal sealed class MarketForecast
{
    public int Gold { get; private set; }
    private readonly GoodMarket[] _goods;
    public GoodMarket this[int good] => _goods[good];

    public MarketForecast(CitySnapshot city, int count)
    {
        Gold = city.Gold;
        _goods = new GoodMarket[count];
        for (int i = 0; i < count; i++) city.TryGetMarket(i, out _goods[i]);
    }

    public MarketForecast(MarketForecast other)
    {
        Gold = other.Gold;
        _goods = (GoodMarket[])other._goods.Clone();
    }

    // Между поставками цены восстанавливаются по количеству дорожных шагов игроков.
    public void RecoverSellPrices(int steps)
    {
        if (steps <= 0) return;
        for (int i = 0; i < _goods.Length; i++)
        {
            var row = _goods[i];
            if (row.Sell.RegenRate == 0 || row.Sell.Price == row.Sell.BasePrice) continue;
            float price = MarketPricing.Regenerate(row.Sell, steps);
            _goods[i] = new GoodMarket(row.Buy, row.Sell.WithPrice(price), row.Stock);
        }
    }

    /// <summary>Торговец продаёт только с прибылью и только за доступные городу деньги.</summary>
    public (int amount, int revenue) Sell(int good, CargoLot cargo)
    {
        var row = _goods[good];
        if (cargo.Amount <= 0 || row.Sell.Price <= 0 || Gold <= 0) return (0, 0);
        float buy = row.Buy.Price, sell = row.Sell.Price;
        int amount = 0, revenue = 0;
        while (amount < cargo.Amount)
        {
            int unit = (int)MarketPricing.UnitPrice(sell);
            if (unit <= cargo.Average || unit > Gold - revenue) break;
            revenue += unit;
            amount++;
            buy = MarketPricing.NextSellPrice(buy, row.Buy);
            sell = MarketPricing.NextSellPrice(sell, row.Sell);
        }
        Gold -= revenue;
        _goods[good] = new GoodMarket(row.Buy.WithPrice(buy), row.Sell.WithPrice(sell), row.Stock + amount);
        return (amount, revenue);
    }

    /// <summary>Применяет уже проверенную по запасу и бюджету закупку, обновляет среднюю цену груза.</summary>
    public CargoLot Buy(int good, int amount, CargoLot cargo)
    {
        var row = _goods[good];
        float buy = row.Buy.Price, sell = row.Sell.Price;
        int spent = 0;
        for (int i = 0; i < amount; i++)
        {
            spent += (int)MarketPricing.UnitPrice(buy);
            buy = MarketPricing.NextBuyPrice(buy, row.Buy);
            sell = MarketPricing.NextBuyPrice(sell, row.Sell);
        }
        Gold += spent;
        _goods[good] = new GoodMarket(row.Buy.WithPrice(buy), row.Sell.WithPrice(sell), row.Stock - amount);
        int total = cargo.Amount + amount;
        return new CargoLot(total, (cargo.Amount * cargo.Average + spent) / total);
    }
}
