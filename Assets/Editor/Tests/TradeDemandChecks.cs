using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Баланс городов, динамика спроса и существующие стрелки торговли.</summary>
public static class TradeDemandChecks
{
    public static void RunBatch()
    {
        try { Run(); EditorApplication.Exit(0); }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    [MenuItem("Tools/Проверки/Спрос и предложение городов")]
    public static void Run()
    {
        var assets = new List<UnityEngine.Object>();
        var root = new GameObject("TradeDemandChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            int cities = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:CityData", new[] { "Assets/Data/Cities" }))
            {
                var source = AssetDatabase.LoadAssetAtPath<CityData>(AssetDatabase.GUIDToAssetPath(guid));
                var city = root.AddComponent<City>();
                typeof(City).GetField("sourceData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(city, source);
                city.InitRuntimeData();
                assets.Add(city.RuntimeData);
                int production = 0, deficit = 0;
                for (int i = 0; i < source.items.Count; i++)
                {
                    var row = city.RuntimeData.items[i];
                    var original = source.items[i];
                    Require(row.demand == row.baseDemand, source.cityName + ": начальные стрелки из баланса.");
                    Require(row.currentBuyPrice == original.currentBuyPrice && row.currentSellPrice == original.currentSellPrice &&
                        row.stock == original.stock, "Инициализация спроса сохраняет цены и запасы.");
                    if (row.baseDemand == DemandLevel.Low) production++;
                    if (row.baseDemand == DemandLevel.High) deficit++;
                    row.currentBuyPrice *= 1.3f;
                    row.UpdateDemand();
                    Require(original.currentBuyPrice != row.currentBuyPrice, "Рынок города — независимая копия.");
                }
                Require(production == 1 && deficit == 1, source.cityName + ": одно производство и один дефицит.");
                cities++;
            }
            Require(cities == 18, "Все 18 городов присутствуют.");

            var item = ScriptableObject.CreateInstance<Item>(); assets.Add(item);
            item.itemName = "Проверочный товар";
            var entry = new CityData.CityItem { item = item, stock = 10, baseBuyPrice = 100, currentBuyPrice = 100,
                baseSellPrice = 80, currentSellPrice = 80, minBuyPrice = 1, maxBuyPrice = 1000,
                minSellPrice = 1, maxSellPrice = 1000 };
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/ItemUIPrefab.prefab");
            Require(prefab != null, "Существует префаб строки торговли.");
            var ui = UnityEngine.Object.Instantiate(prefab, root.transform).GetComponent<ItemUI>();
            var up = (GameObject)typeof(ItemUI).GetField("arrowUp", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ui);
            var down = (GameObject)typeof(ItemUI).GetField("arrowDown", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ui);
            Require(up != null && down != null, "Обе стрелки назначены в префабе.");
            foreach (DemandLevel baseline in new[] { DemandLevel.Low, DemandLevel.Normal, DemandLevel.High })
            {
                entry.baseDemand = baseline;
                entry.currentBuyPrice = 100;
                entry.UpdateDemand();
                Require(entry.demand == baseline, "Базовый спрос сохраняется при базовой цене.");
                ui.Initialize(entry, 0, 0, null);
                Require(up.activeSelf == (baseline == DemandLevel.High) && down.activeSelf == (baseline == DemandLevel.Low),
                    "Существующий UI показывает стрелку базового спроса.");
                foreach (float price in new[] { 76f, 100f, 124f })
                {
                    entry.currentBuyPrice = price; entry.UpdateDemand();
                    Require(entry.demand == baseline, "Внутри порога действует спрос из баланса.");
                }
                entry.currentBuyPrice = 125; entry.UpdateDemand();
                Require(entry.demand == DemandLevel.High, "Рост на 25% показывает высокий спрос.");
                entry.currentBuyPrice = 75; entry.UpdateDemand();
                Require(entry.demand == DemandLevel.Low, "Падение на 25% показывает низкий спрос.");
                entry.currentBuyPrice = 150;
                for (int step = 0; step < 100; step++) entry.RegeneratePrice();
                Require(entry.demand == baseline && entry.baseDemand == baseline && entry.baseBuyPrice == 100 &&
                    entry.baseSellPrice == 80 && entry.stock == 10, "Регенерация возвращает базовый спрос без изменения конфигурации и запасов.");
                entry.baseBuyPrice = 0; entry.UpdateDemand();
                Require(entry.demand == baseline, "Нулевая базовая цена сохраняет спрос из баланса.");
                entry.baseBuyPrice = 100;
            }
            Debug.Log("TRADE_DEMAND_CHECKS_PASSED");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            foreach (var asset in assets) UnityEngine.Object.DestroyImmediate(asset);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
