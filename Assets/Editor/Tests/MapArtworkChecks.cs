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
        var data = AssetDatabase.LoadAssetAtPath<MapArtworkData>(MapArtworkImporter.DataPath);
        Require(data != null, "Разметка карты доступна.");
        Require(data.cities.Length == 18, "Все 18 городов размечены.");
        Require(data.cities.All(p => p.city != null), "Ссылки на города назначены.");
        Require(data.cities.Select(p => p.city).Distinct().Count() == 18, "Города не повторяются.");
        Require(data.roads.Length == 18, "Все 18 дорог размечены.");
        var pairs = new HashSet<(CityData, CityData)>();
        foreach (var point in data.cities)
        {
            Require(InBounds(point.position), "Координаты города находятся внутри карты.");
            Require(!string.IsNullOrEmpty(point.city.province), "Провинция города задана.");
        }
        foreach (var road in data.roads)
        {
            Require(road.from != null && road.to != null && road.from != road.to, "Концы дороги корректны.");
            Require(!pairs.Contains((road.to, road.from)) && pairs.Add((road.from, road.to)), "Нет повторных дорог.");
            Require(road.points != null && road.points.Length >= 2 && road.points.All(InBounds), "Точки дороги корректны.");
            var from = data.FindCity(road.from);
            var to = data.FindCity(road.to);
            Require(from != null && to != null, "Оба конца дороги размечены.");
            Require(Vector2.Distance(road.points[0], from.position) < .0001f &&
                Vector2.Distance(road.points[road.points.Length - 1], to.position) < .0001f, "Дороги заканчиваются в городах.");
            foreach (float progress in new[] { 0f, .2f, .5f, .8f, 1f })
                Require(Vector2.Distance(data.RoadPosition(road.from, road.to, progress),
                    data.RoadPosition(road.to, road.from, 1 - progress)) < .0001f, "Обратное движение совпадает с дорогой.");
        }
        // Проверка нелинейного маршрута, чтобы фишки не срезали изгибы.
        var corner = new[] { Vector2.zero, new Vector2(0, .75f), new Vector2(.25f, .75f) };
        Require(Vector2.Distance(MapArtworkData.Sample(corner, .5f), new Vector2(0, .5f)) < .0001f,
            "Прогресс считается по длине ломаной.");
        CheckKnowledge(data.cities[0].city);
        foreach (var manager in UnityEngine.Object.FindObjectsByType<CityManager>(FindObjectsInactive.Include))
        {
            if (manager.AllCities == null) continue;
            foreach (var city in manager.AllCities)
            {
                Require(city != null && data.FindCity(city.SourceData) != null, "Каждый город сцены имеет разметку.");
                if (city.Paths == null) continue;
                foreach (var path in city.Paths)
                {
                    if (path == null || path.FinishCity == null) continue;
                    var a = city.SourceData;
                    var b = path.FinishCity.SourceData;
                    Require(pairs.Contains((a, b)) || pairs.Contains((b, a)), "Каждая дорога сцены имеет разметку.");
                }
            }
        }
        Require(data.background != null, "Назначьте фон Assets/Resurses/WorldMapOverview.png.");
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

    private static bool InBounds(Vector2 p) => p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
