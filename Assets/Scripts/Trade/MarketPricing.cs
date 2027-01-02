using System;

/// <summary>Цена одного товара в городе: копия для расчёта, без ссылок на рынок.</summary>
public readonly struct PriceCurve
{
    public readonly float Price, Min, Max, Volatility, BasePrice, RegenRate;

    public PriceCurve(float price, float min, float max, float volatility, float basePrice = 0, float regenRate = 0)
    {
        Price = price; Min = min; Max = max; Volatility = volatility;
        BasePrice = basePrice; RegenRate = regenRate;
    }

    public PriceCurve WithPrice(float price) => new PriceCurve(price, Min, Max, Volatility, BasePrice, RegenRate);
}

/// <summary>
/// Общая ценовая кривая рынка для игрока и ИИ: каждая следующая единица партии
/// дороже при покупке у города и дешевле при продаже городу.
/// Расчёт использует только System.Math и безопасен для фонового планирования ИИ;
/// ApplyPurchase / ApplySale меняют рынок и вызываются только на главном потоке.
/// </summary>
public static class MarketPricing
{
    public static PriceCurve BuyCurve(CityData.CityItem item) =>
        new PriceCurve(item.currentBuyPrice, item.minBuyPrice, item.maxBuyPrice, item.volatility, item.baseBuyPrice, item.regenRate);

    public static PriceCurve SellCurve(CityData.CityItem item) =>
        new PriceCurve(item.currentSellPrice, item.minSellPrice, item.maxSellPrice, item.volatility, item.baseSellPrice, item.regenRate);

    /// <summary>Восстановление после шагов игроков. Каждый шаг округляется так же, как в игровом мире.</summary>
    public static float Regenerate(PriceCurve curve, int steps = 1)
    {
        float price = curve.Price;
        for (int i = 0; i < steps; i++)
        {
            float next = price + (curve.BasePrice - price) * curve.RegenRate;
            next = Math.Min(curve.Max, Math.Max(curve.Min, next));
            if (next == price) break;
            price = next;
        }
        return price;
    }

    public static float NextBuyPrice(float price, PriceCurve curve) => Math.Min(curve.Max, price * (1f + curve.Volatility));
    public static float NextSellPrice(float price, PriceCurve curve) => Math.Max(curve.Min, price * (1f - curve.Volatility));

    /// <summary>Цена одной единицы в монетах: округление каждой единицы отдельно, не меньше 1.</summary>
    public static float UnitPrice(float price) => Math.Max(1f, (float)Math.Round(price));

    /// <summary>Стоимость покупки партии. unitPrice — модификаторы игрока (торг, скидки) к цене единицы.</summary>
    public static int QuoteBuy(PriceCurve curve, int quantity, Func<float, float> unitPrice = null)
    {
        float price = curve.Price, total = 0f;
        for (int i = 0; i < quantity; i++)
        {
            total += UnitPrice(unitPrice != null ? unitPrice(price) : price);
            price = NextBuyPrice(price, curve);
        }
        return (int)Math.Round(total);
    }

    /// <summary>Выручка за продажу партии. unitPrice — модификаторы игрока (торг, бонусы) к цене единицы.</summary>
    public static int QuoteSell(PriceCurve curve, int quantity, Func<float, float> unitPrice = null)
    {
        float price = curve.Price, total = 0f;
        for (int i = 0; i < quantity; i++)
        {
            total += UnitPrice(unitPrice != null ? unitPrice(price) : price);
            price = NextSellPrice(price, curve);
        }
        return (int)Math.Round(total);
    }

    /// <summary>Наибольшая партия, которую можно купить на budget, не больше limit единиц.</summary>
    public static int MaxBuyQuantity(PriceCurve curve, int budget, int limit)
    {
        float price = curve.Price;
        int spent = 0, quantity = 0;
        while (quantity < limit)
        {
            int unit = (int)UnitPrice(price);
            if (spent + unit > budget) break;
            spent += unit; quantity++;
            price = NextBuyPrice(price, curve);
        }
        return quantity;
    }

    /// <summary>Наибольшая партия из limit единиц, за которую город может заплатить cityGold.</summary>
    public static int MaxSellQuantity(PriceCurve curve, int cityGold, int limit)
    {
        float price = curve.Price;
        int earned = 0, quantity = 0;
        while (quantity < limit)
        {
            int unit = (int)UnitPrice(price);
            if (earned + unit > cityGold) break;
            earned += unit; quantity++;
            price = NextSellPrice(price, curve);
        }
        return quantity;
    }

    /// <summary>После покупки у города запас падает: обе цены растут по каждой единице.</summary>
    public static void ApplyPurchase(CityData.CityItem item, int quantity)
    {
        for (int i = 0; i < quantity; i++)
        {
            item.currentBuyPrice  = Math.Min(item.maxBuyPrice,  item.currentBuyPrice  * (1f + item.volatility));
            item.currentSellPrice = Math.Min(item.maxSellPrice, item.currentSellPrice * (1f + item.volatility));
        }
        item.UpdateDemand();
    }

    /// <summary>После продажи городу запас растёт: обе цены падают по каждой единице.</summary>
    public static void ApplySale(CityData.CityItem item, int quantity)
    {
        for (int i = 0; i < quantity; i++)
        {
            item.currentBuyPrice  = Math.Max(item.minBuyPrice,  item.currentBuyPrice  * (1f - item.volatility));
            item.currentSellPrice = Math.Max(item.minSellPrice, item.currentSellPrice * (1f - item.volatility));
        }
        item.UpdateDemand();
    }
}
