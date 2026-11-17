using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Импортирует рисунок миникарты и значок города как спрайты и назначает их в WorldMapArtwork.
/// Сцены не изменяет; положения городов берутся из настольной доски через worldArea.
/// </summary>
public sealed class MapArtworkImporter : AssetPostprocessor
{
    public const string ImagePath = "Assets/Resurses/Minimap/MinimapBackground.png";
    public const string TownPath = "Assets/Resurses/Minimap/MinimapTown.png";
    public const string DataPath = "Assets/Resources/WorldMapArtwork.asset";
    // Растяжение рисунка относительно области доски, при котором ещё не заметно смещение городов.
    private const float AspectTolerance = .05f;

    private void OnPreprocessTexture()
    {
        if (assetPath != ImagePath && assetPath != TownPath) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = assetPath == TownPath;
        // Мип-уровни сглаживают сильно уменьшенный значок города.
        importer.mipmapEnabled = assetPath == TownPath;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.isReadable = false;
    }

    private static void OnPostprocessAllAssets(string[] imported, string[] deleted,
        string[] moved, string[] movedFrom)
    {
        if (Array.IndexOf(imported, ImagePath) >= 0 || Array.IndexOf(imported, TownPath) >= 0 ||
            Array.IndexOf(imported, DataPath) >= 0)
            EditorApplication.delayCall += Bind;
    }

    [MenuItem("Tools/Карта/Подключить изображение карты")]
    public static void Bind()
    {
        var data = AssetDatabase.LoadAssetAtPath<MapArtworkData>(DataPath);
        var background = AssetDatabase.LoadAssetAtPath<Sprite>(ImagePath);
        var town = AssetDatabase.LoadAssetAtPath<Sprite>(TownPath);
        if (data == null || background == null) return;
        if (data.HasWorldArea)
        {
            // Рисунок растягивается на область доски целиком; сильное растяжение сдвинет города с рисунка.
            float picture = background.rect.width / background.rect.height;
            float area = data.worldArea.width / data.worldArea.height;
            if (Mathf.Abs(picture / area - 1) > AspectTolerance)
                Debug.LogWarning($"[MapArtworkImporter] Пропорции рисунка {picture:0.###} и области доски {area:0.###} " +
                    "различаются; проверьте worldArea в WorldMapArtwork.");
        }
        else Debug.LogWarning("[MapArtworkImporter] В WorldMapArtwork не задана worldArea: города будут вписаны по границам доски.");
        if (data.background == background && (town == null || data.citySprite == town)) return;
        data.background = background;
        if (town != null) data.citySprite = town;
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssetIfDirty(data);
        Debug.Log("MAP_ARTWORK_CONNECTED: рисунок миникарты и значок города назначены.");
    }
}
