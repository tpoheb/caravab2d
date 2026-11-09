using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Цена в настоящем префабе и сделки через его кнопки, без изменения открытой сцены.</summary>
public static class TradePriceChecks
{
    public static void RunBatch()
    {
        try
        {
            Run();
            CityEffectChecks.Run();
            CardSystemChecks.Run();
            System.IO.File.WriteAllText("Library/TradePriceChecks.result",
                "TRADE_PRICE_CHECKS_PASSED\nCITY_EFFECT_CHECKS_PASSED\nCARD_SYSTEM_CHECKS_PASSED");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    [MenuItem("Tools/Проверки/Стоимость товара в торговле")]
    public static void Run()
    {
        var root = new GameObject("TradePriceChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        var assets = new List<UnityEngine.Object>();
        var singleton = typeof(TradeCardModifiers).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        object previousModifiers = singleton.GetValue(null);
        try
        {
            var config = ScriptableObject.CreateInstance<PlayerStatsConfig>(); assets.Add(config);
            var stats = root.AddComponent<PlayerStats>(); stats.Configure(config); stats.ModifyBargain(10 - stats.Bargain);
            var inventory = root.AddComponent<PlayerInventory>(); Set(inventory, "playerStats", stats);
            inventory.Money = 1000;
            var market = ScriptableObject.CreateInstance<CityData>(); assets.Add(market); market.cityGold = 10000;
            var item = ScriptableObject.CreateInstance<Item>(); assets.Add(item); item.weight = 1; item.itemName = "Проверочный товар";
            CheckInventory(inventory, item, assets);
            var city = root.AddComponent<City>(); city.RuntimeData = market;
            var entry = new CityData.CityItem { item = item, stock = 10, baseBuyPrice = 100,
                currentBuyPrice = 100, currentSellPrice = 80, minBuyPrice = 1, maxBuyPrice = 1000,
                minSellPrice = 1, maxSellPrice = 1000, volatility = .1f };
            market.items.Add(entry);
            var modifiers = root.AddComponent<TradeCardModifiers>(); singleton.SetValue(null, modifiers);
            var trade = root.AddComponent<TradeSystem>();
            var manager = root.AddComponent<TradeUIManager>();
            Set(trade, "playerInventory", inventory); Set(trade, "playerStats", stats);
            Set(trade, "tradeUIManager", manager); Set(trade, "_currentCity", city);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ItemUIPrefab.prefab");
            Require(prefab != null, "Префаб строки торговли существует.");
            var row = UnityEngine.Object.Instantiate(prefab, root.transform).GetComponent<ItemUI>();
            manager.ActiveItemUIs.Add(row);
            var buyText = (TMP_Text)Get(row, "cityBuyPrice");
            var sellText = (TMP_Text)Get(row, "citySellPrice");
            Set(modifiers, "_pendingPurchaseDiscount", .2f);
            Set(modifiers, "_pendingSalePriceBoost", .25f);
            Set(modifiers, "_pendingSaleBonus", 40);

            row.Initialize(entry, 0, 0, trade);
            row.Initialize(entry, 0, 0, trade);
            CheckText(buyText, "Купить", 72); CheckText(sellText, "Продать", 150);
            Invoke(row, "LateUpdate");
            Require(inventory.Money == 1000 && market.cityGold == 10000 && entry.stock == 10 &&
                entry.currentBuyPrice == 100 && entry.currentSellPrice == 80 &&
                Mathf.Approximately(modifiers.PendingPurchaseDiscount, .2f) &&
                Mathf.Approximately(modifiers.PendingSalePriceBoost, .25f) && modifiers.PendingSaleBonus == 40,
                "Просмотр и обновление цены не меняют рынок, деньги и одноразовые бонусы.");
            stats.ModifyBargain(10); Invoke(row, "LateUpdate");
            CheckText(buyText, "Купить", 64); CheckText(sellText, "Продать", 160);
            stats.ModifyBargain(-10); Invoke(row, "LateUpdate");

            ((Button)Get(row, "buyButton")).onClick.Invoke();
            Require(inventory.Money == 928 && market.cityGold == 10072 && entry.stock == 9 &&
                inventory.GetItemStock(item) == 1 && inventory.GetItemAveragePrice(item) == 72 &&
                modifiers.PendingPurchaseDiscount == 0 && modifiers.PendingSaleBonus == 40,
                "Кнопка покупает ровно одну единицу по показанной цене; повторная инициализация не удваивает сделку.");
            CheckText(buyText, "Купить", 99); CheckText(sellText, "Продать", 161);
            ((Button)Get(row, "sellButton")).onClick.Invoke();
            Require(inventory.Money == 1089 && market.cityGold == 9911 && entry.stock == 10 &&
                inventory.GetItemStock(item) == 0 && modifiers.PendingSalePriceBoost == 0 && modifiers.PendingSaleBonus == 0,
                "Кнопка продаёт по показанной цене и однократно расходует бонусы.");
            CheckText(sellText, "Продать", trade.GetUnitPrice(entry, false));

            Set(modifiers, "_pendingPurchaseDiscount", .2f); inventory.Money = 0;
            row.RefreshData(0, 0); string failedPrice = buyText.text;
            ((Button)Get(row, "buyButton")).onClick.Invoke();
            Require(inventory.Money == 0 && inventory.GetItemStock(item) == 0 && entry.stock == 10 &&
                Mathf.Approximately(modifiers.PendingPurchaseDiscount, .2f) && buyText.text == failedPrice,
                "Неудачная покупка сохраняет скидку и показанную стоимость.");
            Set(modifiers, "_pendingSaleBonus", 40);
            ((Button)Get(row, "sellButton")).onClick.Invoke();
            Require(modifiers.PendingSaleBonus == 40 && inventory.Money == 0 && entry.stock == 10,
                "Продажа отсутствующего товара не меняет состояние.");
            inventory.Money = 10000;
            int quoted = TradeTransactionHandler.GetTransactionPrice(entry, 3, true, stats);
            Require(TradeTransactionHandler.ProcessBuyTransaction(entry, 3, market, inventory, stats, out int cost) &&
                cost == quoted && inventory.GetItemStock(item) == 3, "Расчёт нескольких единиц учитывает изменение цены внутри покупки.");
            market.cityGold = 0;
            Require(!TradeTransactionHandler.ProcessSellTransaction(entry, 1, market, inventory, stats, out _) &&
                modifiers.PendingSaleBonus == 40, "Нехватка денег у города сохраняет бонус продажи.");
            market.cityGold = 10000;
            quoted = TradeTransactionHandler.GetTransactionPrice(entry, 3, false, stats);
            Require(TradeTransactionHandler.ProcessSellTransaction(entry, 3, market, inventory, stats, out int revenue) &&
                revenue == quoted && inventory.GetItemStock(item) == 0 && modifiers.PendingSaleBonus == 0,
                "Расчёт нескольких единиц учитывает изменение цены и единственный фиксированный бонус.");
            Require(TradeTransactionHandler.GetTransactionPrice(null, 1, true, stats) == 0 &&
                TradeTransactionHandler.GetTransactionPrice(entry, 0, false, stats) == 0,
                "Пустой товар и нулевое количество не показывают стоимость сделки.");
            entry.currentBuyPrice = .1f;
            Require(TradeTransactionHandler.GetTransactionPrice(entry, 1, true, null) == 1,
                "Без характеристик сохраняется минимальная цена в одну монету.");
            Debug.Log("TRADE_PRICE_CHECKS_PASSED");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            singleton.SetValue(null, previousModifiers);
            foreach (var asset in assets) UnityEngine.Object.DestroyImmediate(asset);
        }
    }

    private static void CheckInventory(PlayerInventory inventory, Item item, List<UnityEngine.Object> assets)
    {
        int inventoryChanges = 0, moneyChanges = 0;
        Action onInventoryChanged = () => inventoryChanges++;
        Action onMoneyChanged = () => moneyChanges++;
        inventory.OnInventoryChanged += onInventoryChanged;
        inventory.OnMoneyChanged += onMoneyChanged;
        try
        {
            Require(!inventory.AddItem(null, 1) && !inventory.AddItem(item, 0) && !inventory.AddItem(item, -1) &&
                !inventory.AddItem(item, 1, -10) && !inventory.RemoveItem(item, -1) && !inventory.RemoveItem(item, 0) &&
                !inventory.CanCarryMore(-1) && !inventory.CanCarryItem(item, int.MaxValue),
                "Некорректный товар, количество, стоимость и вес отклоняются.");
            Require(inventory.Items.Count == 0 && inventory.GetCurrentWeight() == 0 && inventoryChanges == 0 && moneyChanges == 0,
                "Отклонённые операции не создают записи и уведомления.");
            Require(inventory.AddItem(item, 2, 60) && inventory.AddItem(item, 1, 60) &&
                inventory.GetItemStock(item) == 3 && inventory.GetItemAveragePrice(item) == 40 && inventory.GetCurrentWeight() == 3,
                "Партии объединяются с учётом полной закупочной стоимости и веса.");
            Require(!inventory.RemoveItem(item, 4) && inventory.RemoveItem(item, 1) &&
                inventory.GetItemStock(item) == 2 && inventory.GetItemAveragePrice(item) == 40,
                "Продажа уменьшает запас, сохраняя среднюю цену остатка.");
            var catalog = ScriptableObject.CreateInstance<SaveGameCatalog>(); assets.Add(catalog);
            catalog.Configure(new[] { new SaveGameCatalog.Entry { id = "inventory-check-item", asset = item } });
            var saved = new CaravanSaveData(); inventory.CaptureSave(saved, catalog);
            Require(inventory.RemoveItem(item, 2) && inventory.Items.Count == 0, "Продажа остатка удаляет запись товара.");
            inventory.Money = 900;
            int beforeInventory = inventoryChanges, beforeMoney = moneyChanges;
            inventory.RestoreSave(saved, catalog);
            Require(inventory.Money == 1000 && inventory.GetItemStock(item) == 2 && inventory.GetItemAveragePrice(item) == 40 &&
                inventory.GetCurrentWeight() == 2 && inventoryChanges == beforeInventory + 1 && moneyChanges == beforeMoney + 1,
                "Сохранение по ID восстанавливает груз, цену и деньги с одним уведомлением каждого типа.");
            Require(inventory.RemoveItem(item, 2), "Очистка проверочного груза перед торговлей.");
        }
        finally
        {
            inventory.OnInventoryChanged -= onInventoryChanged;
            inventory.OnMoneyChanged -= onMoneyChanged;
        }
    }

    private static void CheckText(TMP_Text text, string label, int price)
    {
        string expected = price.ToString();
        Require(text != null && text.text == expected,
            $"Стоимость одной единицы ({label}): ожидалось «{expected}», получено «{(text != null ? text.text : "<поле не назначено>")}».");
        Vector2 preferred = text.GetPreferredValues(text.text, text.rectTransform.rect.width, 1000);
        Require(preferred.y <= text.rectTransform.rect.height && preferred.x <= text.rectTransform.rect.width,
            $"Цена помещается в поле ({label}): требуется {preferred}, доступно {text.rectTransform.rect.size}.");
    }
    private static object Get(object target, string field) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    private static void Invoke(object target, string method) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
