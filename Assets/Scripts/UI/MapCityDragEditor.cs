#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Только в Editor: перетаскивание города на миникарте правой кнопкой мыши в Play Mode.
/// Сдвиг записывается в поправки <see cref="MapArtworkData.cityOffsets"/> (пиксели рисунка),
/// при отпускании ресурс сохраняется на диск. Доска, клетки и движение не меняются.
/// Компонент стоит на MapOverview, который не пересоздаётся: перестройка рисунка во время
/// перетаскивания уничтожает значки, но не прерывает перетаскивание.
/// </summary>
public sealed class MapCityDragEditor : MonoBehaviour,
    IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private const string UndoName = "Сдвиг города на миникарте";
    // Точка города остаётся внутри рисунка с запасом на округление до целых пикселей.
    private const float EdgeMargin = 4;

    private MapPanelUI _panel;
    private MapArtworkData _artwork;
    private City _city;
    private Vector2 _startPointer, _startPosition, _startOffset;
    private int _undoGroup;

    public void Initialize(MapPanelUI panel, MapArtworkData artwork)
    {
        _panel = panel;
        _artwork = artwork;
    }

    private void OnEnable() => Undo.undoRedoPerformed += OnUndoRedo;
    private void OnDisable() => Undo.undoRedoPerformed -= OnUndoRedo;

    /// <summary>Перетаскивание начинается только правой кнопкой на значке или подписи города.</summary>
    public void OnInitializePotentialDrag(PointerEventData eventData)
    {
        _city = null;
        var pressed = eventData.pointerPressRaycast.gameObject;
        var marker = pressed != null ? pressed.GetComponentInParent<CityMapMarker>() : null;
        if (eventData.button != PointerEventData.InputButton.Right || marker == null || marker.City == null ||
            marker.City.SourceData == null || !CanDrag())
        {
            // Без цели перетаскивания левый клик выбирает город так же, как без этого компонента.
            eventData.pointerDrag = null;
            return;
        }
        _city = marker.City;
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (_city == null || !CanDrag() || !_panel.TryGetCityPosition(_city, out _startPosition) ||
            !TryGetLocal(eventData.pressPosition, eventData.pressEventCamera, out _startPointer))
        {
            _city = null;
            return;
        }
        _startOffset = _artwork.PictureOffset(_city.SourceData);
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName(UndoName);
        _undoGroup = Undo.GetCurrentGroup();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (_city == null || !CanDrag() ||
            !TryGetLocal(eventData.position, eventData.pressEventCamera, out var pointer)) return;
        var offset = DraggedOffset(_startOffset, _startPosition, pointer - _startPointer,
            _panel.MapAreaSize, _artwork.background.rect.size);
        if (offset == _artwork.PictureOffset(_city.SourceData)) return;
        Undo.RecordObject(_artwork, UndoName);
        // Revision растёт: MapPanelUI перестраивает рисунок в следующем Update — подпись, дороги и ромб идут следом.
        _artwork.SetPictureOffset(_city.SourceData, offset);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (_city == null) return;
        _city = null;
        Undo.CollapseUndoOperations(_undoGroup);
        EditorUtility.SetDirty(_artwork);
        AssetDatabase.SaveAssetIfDirty(_artwork);
    }

    /// <summary>
    /// Новая поправка в пикселях рисунка: точка города идёт за указателем, не выходит за рисунок
    /// и округляется до целых пикселей. Все величины, кроме поправок, — в единицах разметки карты.
    /// </summary>
    public static Vector2 DraggedOffset(Vector2 startOffset, Vector2 startPosition, Vector2 pointerDelta,
        Vector2 mapSize, Vector2 pictureSize)
    {
        if (mapSize.x <= 0 || mapSize.y <= 0) return startOffset;
        Vector2 half = mapSize / 2 - Vector2.one * EdgeMargin;
        var target = new Vector2(Mathf.Clamp(startPosition.x + pointerDelta.x, -half.x, half.x),
            Mathf.Clamp(startPosition.y + pointerDelta.y, -half.y, half.y));
        Vector2 moved = target - startPosition;
        Vector2 offset = startOffset + new Vector2(moved.x * pictureSize.x / mapSize.x, moved.y * pictureSize.y / mapSize.y);
        return new Vector2(Mathf.Round(offset.x), Mathf.Round(offset.y));
    }

    private bool CanDrag() => _panel != null && _artwork != null && _artwork.background != null &&
        _artwork.HasWorldArea && _panel.MapAreaSize.x > 0 && _panel.MapAreaSize.y > 0;

    // Корень окна и рисунок не масштабируются друг относительно друга, поэтому сдвиг в разметке окна равен сдвигу на рисунке.
    private bool TryGetLocal(Vector2 screen, Camera eventCamera, out Vector2 local) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, eventCamera, out local);

    // Отмена правки в Editor тоже перестраивает открытую карту и сохраняет ресурс.
    private void OnUndoRedo()
    {
        if (_artwork == null) return;
        _artwork.Revision++;
        AssetDatabase.SaveAssetIfDirty(_artwork);
    }
}
#endif
