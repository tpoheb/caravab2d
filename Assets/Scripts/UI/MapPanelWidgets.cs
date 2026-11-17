using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Общие элементы карты. Все координаты заданы в её локальном пространстве.
internal static class MapPanelWidgets
{
    internal static readonly Color Ink = new Color(.19f, .15f, .10f);
    /// <summary>Ширина правой колонки сведений окна карты.</summary>
    internal const float ColumnWidth = 370;
    internal static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.gameObject.layer = parent.gameObject.layer;
        rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.one * .5f;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        return rt;
    }

    internal static Image Image(string name, Transform parent, Vector2 position, Vector2 size,
        Color color, Sprite sprite = null)
    {
        var image = Rect(name, parent, position, size).gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero
            ? UnityEngine.UI.Image.Type.Sliced
            : UnityEngine.UI.Image.Type.Simple;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    internal static TextMeshProUGUI Text(string name, Transform parent, Vector2 position, Vector2 size,
        string value, float fontSize, TMP_FontAsset font, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var text = Rect(name, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.text = value;
        text.fontSize = fontSize;
        text.color = Ink;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }
}
