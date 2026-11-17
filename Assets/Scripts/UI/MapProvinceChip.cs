using UnityEngine;
using UnityEngine.UI;

/// <summary>Кружок цвета провинции у подписи города и в легенде. Заполненный центр — город посещён.</summary>
public sealed class MapProvinceChip : MaskableGraphic
{
    private Color _province = MapCartographyGraphic.Ink;
    private bool _filled = true;

    public void Show(Color province, bool filled)
    {
        raycastTarget = false;
        if (_province == province && _filled == filled) return;
        _province = province;
        _filled = filled;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        float radius = Mathf.Min(rect.width, rect.height) * .5f;
        if (radius <= 0) return;
        MapCartographyGraphic.Disc(mesh, rect.center, radius, MapCartographyGraphic.Parchment);
        MapCartographyGraphic.Ring(mesh, rect.center, radius - 1, 2, MapCartographyGraphic.Ink);
        MapCartographyGraphic.Disc(mesh, rect.center, radius * (_filled ? .58f : .28f), _province);
    }
}
