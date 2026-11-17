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
        CheckArtwork();
        CheckStepsWord();
        Debug.Log("MAP_ARTWORK_CHECKS_PASSED");
    }

    private static void CheckArtwork()
    {
        var data = AssetDatabase.LoadAssetAtPath<MapArtworkData>(MapArtworkImporter.DataPath);
        Require(data != null, "Требуется ресурс " + MapArtworkImporter.DataPath);
        Require(data.background != null && AssetDatabase.GetAssetPath(data.background) == MapArtworkImporter.ImagePath,
            "Рисунком миникарты назначен " + MapArtworkImporter.ImagePath);
        Require(data.citySprite != null && AssetDatabase.GetAssetPath(data.citySprite) == MapArtworkImporter.TownPath,
            "Значком города назначен " + MapArtworkImporter.TownPath);
        Require(data.closeSprite != null, "Назначен спрайт кнопки закрытия окна карты.");
        Require(data.HasWorldArea, "Задана область доски под рисунком.");
        float stretch = data.Aspect / (data.worldArea.width / data.worldArea.height);
        Require(Mathf.Abs(stretch - 1) < .05f, "Рисунок не должен заметно растягиваться относительно области доски.");
        CheckCityOffsets(data);
    }

    /// <summary>Поправка в пикселях рисунка переводится в единицы доски и относится только к своему городу.</summary>
    private static void CheckCityOffsets(MapArtworkData real)
    {
        var sources = AssetDatabase.FindAssets("t:CityData", new[] { "Assets/Data/Cities" })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path)
            .Select(AssetDatabase.LoadAssetAtPath<CityData>).Where(city => city != null).Take(2).ToArray();
        Require(sources.Length == 2, "Для проверки поправок нужны два ассета CityData.");
        var root = new GameObject("MapOffsetChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        var data = ScriptableObject.CreateInstance<MapArtworkData>();
        try
        {
            var shifted = CityWith(root, "CityA", sources[0]);
            var still = CityWith(root, "CityB", sources[1]);
            data.background = real.background;
            data.worldArea = real.worldArea;
            var pixels = new Vector2(150, -82.5f);
            data.cityOffsets = new List<MapArtworkData.CityOffset> {
                new() { city = sources[0], offset = pixels },
                new() { city = sources[1], offset = Vector2.zero } };
            var offsets = data.BoardOffsets(new[] { shifted, still, shifted });
            Vector2 picture = real.background.rect.size;
            var expected = new Vector3(pixels.x / picture.x * real.worldArea.width, 0,
                pixels.y / picture.y * real.worldArea.height);
            Require(offsets.Count == 1 && offsets.TryGetValue(shifted, out var shift) && Vector3.Distance(shift, expected) < 1e-5f,
                "Пиксели рисунка переводятся в единицы доски через worldArea; нулевая поправка не записывается.");
            Require(data.PictureOffset(sources[0]) == pixels && data.PictureOffset(null) == Vector2.zero,
                "Поправка ищется по ассету CityData.");
            data.background = null;
            Require(data.BoardOffsets(new[] { shifted }).Count == 0, "Без рисунка поправки не применяются.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(data);
        }
    }

    private static City CityWith(GameObject root, string name, CityData source)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        var city = go.AddComponent<City>();
        var serialized = new SerializedObject(city);
        serialized.FindProperty("sourceData").objectReferenceValue = source;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return city;
    }

    private static void CheckStepsWord()
    {
        var expected = new Dictionary<int, string> {
            { 1, "ход" }, { 2, "хода" }, { 4, "хода" }, { 5, "ходов" }, { 11, "ходов" },
            { 14, "ходов" }, { 21, "ход" }, { 22, "хода" }, { 112, "ходов" } };
        foreach (var pair in expected)
            Require(MapPanelUI.StepsWord(pair.Key) == pair.Value, $"Склонение: {pair.Key} {pair.Value}.");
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
