using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class MapArtworkChecks
{
    [MenuItem("Tools/Проверки/Карта мира")]
    public static void Run()
    {
        MapTopologyChecks.Run();
        var source = AssetDatabase.FindAssets("t:CityData", new[] { "Assets/Data/Cities" })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path)
            .Select(AssetDatabase.LoadAssetAtPath<CityData>).FirstOrDefault(city => city != null);
        Require(source != null, "В Assets/Data/Cities требуется настоящий ассет CityData.");
        CheckKnowledge(source);
        Debug.Log("MAP_ARTWORK_CHECKS_PASSED");
    }

    private static void CheckKnowledge(CityData source)
    {
        var root = new GameObject("MapKnowledgeChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        var runtime = UnityEngine.Object.Instantiate(source);
        try
        {
            var city = root.AddComponent<City>();
            city.RuntimeData = runtime;
            runtime.specialization = "Специализация проверки";
            runtime.permanentHighDemand = "Постоянный спрос проверки";
            var hidden = MapPanelUI.CityDetails(city, false);
            Require(!hidden.Contains(runtime.specialization) && !hidden.Contains(runtime.permanentHighDemand),
                "До посещения экономические сведения отсутствуют.");
            Require(hidden.Contains(runtime.province), "Провинция открыта сразу.");
            var known = MapPanelUI.CityDetails(city, true);
            Require(known.Contains(runtime.specialization) && known.Contains(runtime.permanentHighDemand),
                "После посещения показаны специализация и постоянный высокий спрос.");
            foreach (var row in runtime.items)
            {
                row.currentBuyPrice *= 10;
                row.UpdateDemand();
            }
            Require(known == MapPanelUI.CityDetails(city, true), "Текущие цены не меняют сведения карты.");
            var manager = root.AddComponent<CityManager>();
            manager.RestoreVisits(new[] { city }, null);
            Require(manager.HasVisited(city), "Посещения восстанавливаются.");
            manager.RestoreVisits(Array.Empty<City>(), null);
            Require(!manager.HasVisited(city), "Загрузка не оставляет открытия другой партии.");
            manager.RestoreVisits(null, city);
            Require(manager.HasVisited(city), "Старое сохранение раскрывает последний город.");
            var saved = new CaravanSaveData { visitedCities = new List<string> { "CityA", "CityB" } };
            var loaded = JsonUtility.FromJson<CaravanSaveData>(JsonUtility.ToJson(saved));
            Require(loaded.visitedCities.SequenceEqual(saved.visitedCities), "Открытия сохраняются в JSON.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(runtime);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
