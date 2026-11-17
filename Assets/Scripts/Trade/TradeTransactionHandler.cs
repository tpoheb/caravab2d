using UnityEngine;

public static class TradeTransactionHandler
{
    public static bool ProcessBuyTransaction(CityData.CityItem cityItem, int quantity,
                                    CityData city, PlayerInventory playerInventory,
                                    PlayerStats playerStats, out int totalCost)
    {
        totalCost = 0;
        if (!ValidRequest(cityItem, quantity, city, playerInventory)) return false;

        // Вычисление не расходует модификаторы до проверки сделки.
        totalCost = GetTransactionPrice(cityItem, quantity, true, playerStats);
        if (!CanBuy(cityItem, quantity, totalCost, city, playerInventory))
        {
            totalCost = 0;
            return false;
        }

        TradeCardModifiers.Instance?.ConsumePurchaseDiscount();
        ExecuteBuyTransaction(cityItem, quantity, totalCost, city, playerInventory);
        return true;
    }

    public static bool ProcessSellTransaction(CityData.CityItem cityItem, int quantity,
                                     CityData city, PlayerInventory playerInventory,
                                     PlayerStats playerStats, out int totalValue)
    {
        totalValue = 0;
        if (!ValidRequest(cityItem, quantity, city, playerInventory)) return false;

        // Полная выручка, включая фиксированный бонус, должна быть у города.
        totalValue = GetTransactionPrice(cityItem, quantity, false, playerStats);

        if (!CanSell(cityItem, quantity, totalValue, city, playerInventory))
        {
            totalValue = 0;
            return false;
        }

        TradeCardModifiers.Instance?.ConsumeSalePriceBoost();
        TradeCardModifiers.Instance?.ConsumeSaleBonus();
        ExecuteSellTransaction(cityItem, quantity, totalValue, city, playerInventory);
        return true;
    }

    /// <summary>Стоимость следующей сделки для UI, без изменения рынка и расходования бонусов.</summary>
    public static int GetTransactionPrice(CityData.CityItem cityItem, int quantity,
        bool isBuying, PlayerStats playerStats)
    {
        if (cityItem?.item == null || quantity <= 0) return 0;

        return CalculateTransactionCost(cityItem, quantity, isBuying, playerStats)
            + (isBuying ? 0 : (TradeCardModifiers.Instance?.PendingSaleBonus ?? 0));
    }

    // Расчёт стоимости не меняет рынок и не расходует одноразовые бонусы.
    // Кривая цены общая с ИИ (MarketPricing); поверх неё игрок применяет торг и карты.
    private static int CalculateTransactionCost(CityData.CityItem cityItem, int quantity,
                                            bool isBuying, PlayerStats playerStats)
    {
        float bargainEffect = (playerStats != null) ? playerStats.Bargain * 0.01f : 0f;

        // Модификатор скидки на покупку (Купец купцу друг)
        float purchaseDiscount = isBuying
            ? (TradeCardModifiers.Instance?.PendingPurchaseDiscount ?? 0f)
            : 0f;

        // Модификатор буста цены продажи (Слух из первых уст)
        float salePriceBoost = !isBuying
            ? (TradeCardModifiers.Instance?.PendingSalePriceBoost ?? 0f)
            : 0f;

        return isBuying
            ? MarketPricing.QuoteBuy(MarketPricing.BuyCurve(cityItem), quantity,
                price => price * (1f - bargainEffect) * (1f - purchaseDiscount))
            : MarketPricing.QuoteSell(MarketPricing.SellCurve(cityItem), quantity,
                price => price * (1f + bargainEffect) * (1f + salePriceBoost));
    }

    private static void ExecuteBuyTransaction(CityData.CityItem cityItem, int quantity,
        int totalCost, CityData city, PlayerInventory playerInventory)
    {
        playerInventory.Money -= totalCost;
        city.cityGold += totalCost;
        cityItem.stock -= quantity;
        playerInventory.AddItem(cityItem.item, quantity, totalCost);

        // После покупки (запас падает) обе цены растут — так же, как после сделки ИИ.
        MarketPricing.ApplyPurchase(cityItem, quantity);

        GameLog.Info($"Bought {quantity}. New Buy: {cityItem.currentBuyPrice}, Sell: {cityItem.currentSellPrice}");
    }

    private static void ExecuteSellTransaction(CityData.CityItem cityItem, int quantity,
        int totalValue, CityData city, PlayerInventory playerInventory)
    {

        playerInventory.Money += totalValue;
        city.cityGold -= totalValue;
        cityItem.stock += quantity;
        playerInventory.RemoveItem(cityItem.item, quantity);

        // После продажи (запас растёт) обе цены падают — так же, как после сделки ИИ.
        MarketPricing.ApplySale(cityItem, quantity);

        GameLog.Info($"Sold {quantity} for {totalValue}. " +
                  $"New Buy: {cityItem.currentBuyPrice}, Sell: {cityItem.currentSellPrice}");
    }

    private static bool ValidRequest(CityData.CityItem cityItem, int quantity, CityData city, PlayerInventory inventory)
        => !GameManager.IsGameplayBlocked && quantity > 0 && cityItem?.item != null && city != null && inventory != null
            && city.items != null && city.items.Contains(cityItem);

    private static bool CanBuy(CityData.CityItem cityItem, int quantity, int totalCost, CityData city, PlayerInventory playerInventory)
    {
        bool canCarry = playerInventory.CanCarryItem(cityItem.item, quantity);
        bool playerHasMoney = playerInventory.Money >= totalCost;
        bool cityHasStock = cityItem.stock >= quantity;
        return canCarry && playerHasMoney && cityHasStock;
    }

    private static bool CanSell(CityData.CityItem cityItem, int quantity, int totalValue, CityData city, PlayerInventory playerInventory)
    {
        bool playerHasItems = playerInventory.GetItemStock(cityItem.item) >= quantity;
        bool cityHasMoney = city.cityGold >= totalValue;
        return playerHasItems && cityHasMoney;
    }
}
