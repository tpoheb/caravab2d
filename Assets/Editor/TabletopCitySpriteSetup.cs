using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>Подключает отдельные изображения городов, сохраняя подписи и игровые связи.</summary>
public static class TabletopCitySpriteSetup
{
    public const string ArtPath = "Assets/Resurses/CitySprites/";
    private static readonly string[] Files = {
        "01_AlMarkaziya", "02_Oasis", "03_NomadCamp", "04_SaltBasin", "05_WindySands",
        "06_LostCity", "07_CoralReef", "08_TradingPort", "09_CopperMines", "10_SilverPeak",
        "11_StarfallForge", "12_IcySummit", "13_GemGorge", "14_Granary", "15_Reedbeds",
        "16_ClayBank", "17_HiddenBackwater", "18_DyeWorks"
    };

    [MenuItem("Tools/Камера/Обновить спрайты городов")]
    public static void Run()
    {
        Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Обновляйте изображения вне Play Mode.");
        AssetDatabase.Refresh();
        TabletopGameplaySetup.UpdatePresentation();
        Debug.Log("TABLETOP_CITY_SPRITES_UPDATED: 18 разных городов; названия остаются отдельным текстом.");
    }

    public static void ApplyVisuals(Transform cityArt, City[] cities)
    {
        Require(cityArt.childCount == cities.Length, "Число изображений отличается от числа городов.");
        // Сначала проверяем весь набор, чтобы отсутствующий файл не оставил сцену обновлённой частично.
        var sprites = cities.Select(SpriteFor).ToArray();
        for (int i = 0; i < cities.Length; i++)
        {
            var image = cityArt.GetChild(i).GetComponentsInChildren<SpriteRenderer>(true).Single();
            float width = image.sprite.bounds.size.x * image.transform.localScale.x;
            image.sprite = sprites[i];
            image.color = Color.white;
            image.transform.localScale = Vector3.one * (width / sprites[i].bounds.size.x);
            EditorUtility.SetDirty(image);
            EditorUtility.SetDirty(image.transform);
        }
    }

    private static Sprite SpriteFor(City city)
    {
        Require(city != null && city.SourceData != null, "Не назначены исходные данные города.");
        // Номер исходного ассета устойчив к порядку городов в CityManager и к runtime-копиям.
        string filename = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(city.SourceData));
        var match = Regex.Match(filename, @"^\d+");
        int number = match.Success && int.TryParse(match.Value, out int parsed) ? parsed : 0;
        Require(number >= 1 && number <= Files.Length,
            "Неизвестный номер ассета города: " + filename);
        string path = ArtPath + Files[number - 1] + ".png";
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        Require(sprite != null, "Не найден спрайт города: " + path);
        return sprite;
    }

    // Запускается в существующем проекте, когда он закрыт в другом Unity Editor.
    public static void ApplyAndPreviewBatch()
    {
        Run();
        TabletopGameplaySetup.Check();
        var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(TabletopCameraStudySetup.ScenePath);
        var roots = scene.GetRootGameObjects();
        var cities = roots.SelectMany(root => root.GetComponentsInChildren<CityManager>(true)).Single().AllCities;
        var art = roots.Single(root => root.name == TabletopCameraStudySetup.CityVisualsName).transform;
        Require(cities.Count == Files.Length, "Требуются восемнадцать городов.");
        for (int i = 0; i < cities.Count; i++)
        {
            var image = art.GetChild(i).GetComponentsInChildren<SpriteRenderer>(true).Single();
            Require(image.sprite == SpriteFor(cities[i]), "Городу назначено чужое изображение: " + cities[i].CityName);
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(image.sprite));
            Require(importer.DoesSourceTextureHaveAlpha() && importer.alphaIsTransparency,
                "Спрайт должен иметь прозрачность: " + cities[i].CityName);
        }
        var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true)).Single();
        var rig = camera.GetComponent<TabletopCameraRig>();
        string settings = EditorJsonUtility.ToJson(rig);
        string cameraSettings = EditorJsonUtility.ToJson(camera);
        string cameraTransform = EditorJsonUtility.ToJson(camera.transform);
        try
        {
            rig.ResetView();
            Preview(camera, "CitySpritesBoard.png");
            var properties = new SerializedObject(rig);
            properties.FindProperty("_target").vector3Value = art.GetChild(0).position + Vector3.up * .4f;
            properties.FindProperty("_distance").floatValue = 8;
            properties.ApplyModifiedPropertiesWithoutUndo();
            rig.ApplyView();
            Preview(camera, "CitySpritesClose.png");
        }
        finally
        {
            EditorJsonUtility.FromJsonOverwrite(settings, rig);
            EditorJsonUtility.FromJsonOverwrite(cameraSettings, camera);
            EditorJsonUtility.FromJsonOverwrite(cameraTransform, camera.transform);
            rig.ApplyView();
        }
        Debug.Log("TABLETOP_CITY_SPRITE_CHECKS_PASSED");
    }

    private static void Preview(Camera camera, string filename)
    {
        foreach (var standee in camera.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<TabletopStandee>(true))) standee.Configure(camera);
        foreach (var label in camera.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<TabletopCityLabel>(true))) label.ApplyPose();
        var target = new RenderTexture(1920, 1080, 24);
        var texture = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            texture.Apply();
            Directory.CreateDirectory("Library/CameraStudyPreview");
            File.WriteAllBytes("Library/CameraStudyPreview/" + filename, texture.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(texture);
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
