using System;
using UnityEditor;
using UnityEngine;

/// <summary>Назначает утверждённый фон после его импорта; не изменяет сцены.</summary>
public sealed class MapArtworkImporter : AssetPostprocessor
{
    public const string ImagePath = "Assets/Resurses/WorldMapOverview.png";
    public const string DataPath = "Assets/Resources/WorldMapArtwork.asset";

    private void OnPreprocessTexture()
    {
        if (assetPath != ImagePath) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 4096;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.isReadable = false;
    }

    private static void OnPostprocessAllAssets(string[] imported, string[] deleted,
        string[] moved, string[] movedFrom)
    {
        if (Array.IndexOf(imported, ImagePath) >= 0 || Array.IndexOf(imported, DataPath) >= 0)
            EditorApplication.delayCall += Bind;
    }

    [MenuItem("Tools/Карта/Подключить изображение карты")]
    public static void Bind()
    {
        var data = AssetDatabase.LoadAssetAtPath<MapArtworkData>(DataPath);
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ImagePath);
        if (data == null || sprite == null) return;
        var size = sprite.rect.size;
        // Иная пропорция нарушает привязку городов; допускается только изменение разрешения.
        if (Mathf.Abs(size.x / size.y - 1792f / 876f) > .025f)
        {
            Debug.LogError("[MapArtworkImporter] Пропорции фона не соответствуют утверждённой карте.");
            return;
        }
        if (data.background == sprite && data.artworkSize == size) return;
        data.background = sprite;
        data.artworkSize = size;
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssetIfDirty(data);
        Debug.Log("MAP_ARTWORK_CONNECTED: фон назначен, координаты городов сохранены.");
    }
}
