using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Дороги миникарты и выделение выбранного города. Дорога — плавная кривая из <see cref="MapTopology"/>
/// со свечением: мягкий ореол, тонкая тёмная окантовка и светлая сердцевина. Если у городов есть значки,
/// линии гаснут у значка, а выбранный город обводится эллипсом под значком;
/// без значков рисуются прежние условные знаки городов.
/// </summary>
public sealed class MapCartographyGraphic : MaskableGraphic
{
    internal static readonly Color Ink = new Color(.27f, .21f, .14f);
    internal static readonly Color Parchment = new Color(.96f, .91f, .77f);
    private static readonly Color Selection = new Color(.76f, .49f, .13f);
    // Под значком города шириной 40 (MapPanelUI.TownWidth).
    private static readonly Vector2 SelectionRadii = new Vector2(27, 18);

    /// <summary>Вид линии дороги: цвета ореола, окантовки и сердцевины, ширина ореола.</summary>
    private readonly struct RoadStyle
    {
        internal readonly Color Glow, Rim, Core;
        internal readonly float GlowWidth;

        internal RoadStyle(Color glow, Color rim, Color core, float glowWidth)
        {
            Glow = glow;
            Rim = rim;
            Core = core;
            GlowWidth = glowWidth;
        }
    }

    // Рисунок мира светлый: светлая сердцевина читается благодаря тёмной окантовке, ореол даёт лёгкое свечение.
    private static readonly RoadStyle PlainRoad = new RoadStyle(
        new Color(1f, .62f, .16f, .34f), new Color(.27f, .21f, .14f, .55f), new Color(1f, .94f, .72f), 14);
    private static readonly RoadStyle SelectedRoad = new RoadStyle(
        new Color(1f, .55f, .1f, .55f), new Color(.36f, .2f, .05f, .7f), new Color(1f, .9f, .6f), 18);
    private static readonly RoadStyle RouteRoad = new RoadStyle(
        new Color(.15f, .85f, .8f, .5f), new Color(.03f, .3f, .3f, .75f), new Color(.85f, 1f, .97f), 18);
    private const float CoreWidth = 2.6f, RimWidth = 1.2f, EndFade = 10;
    // Профиль ореола поперёк линии (доли половины ширины): яркий центр, плавное угасание к краям.
    private static readonly float[] GlowOffsets = { -1, -.45f, 0, .45f, 1 };
    private static readonly float[] GlowAlphas = { 0, .45f, 1, .45f, 0 };
    // Окантовка и сердцевина: сплошная полоса с узкой мягкой кромкой против лесенки.
    private static readonly float[] EdgeAlphas = { 0, 1, 1, 0 };
    private static readonly float[] RimOffsets = BandOffsets(CoreWidth * .5f + RimWidth, 1);
    private static readonly float[] CoreOffsets = BandOffsets(CoreWidth * .5f, .8f);

    private readonly HashSet<City> _visited = new();
    private readonly List<Vector2> _points = new();
    private readonly List<float> _fades = new();
    private readonly List<int> _roadOrder = new();
    private MapTopology _topology;
    private City _selected;
    private PathCellInitializer _activePath;
    private bool _drawCitySymbols = true;
    private float _cityClearance;

    /// <param name="drawCitySymbols">Рисовать условные знаки городов (нет значка города).</param>
    /// <param name="cityClearance">Расстояние от центра города, на котором обрывается дорога.</param>
    public void Configure(MapTopology topology, bool drawCitySymbols, float cityClearance)
    {
        raycastTarget = false;
        _topology = topology;
        _drawCitySymbols = drawCitySymbols;
        _cityClearance = Mathf.Max(0, cityClearance);
        _visited.Clear();
        SetVerticesDirty();
    }

    public void ShowState(City selected, PathCellInitializer activePath, CityManager cities)
    {
        bool changed = _selected != selected || _activePath != activePath;
        _selected = selected;
        _activePath = activePath;
        if (_topology != null && _drawCitySymbols)
            for (int i = 0; i < _topology.Cities.Count; i++)
            {
                var city = _topology.Cities[i];
                bool visited = cities != null && cities.HasVisited(city);
                if (visited) changed |= _visited.Add(city);
                else changed |= _visited.Remove(city);
            }
        if (changed) SetVerticesDirty();
    }

    public static Color ProvinceColor(string province)
    {
        if (string.IsNullOrEmpty(province)) return Ink;
        if (province.Contains("Речная")) return new Color(.16f, .65f, .28f);
        if (province.Contains("Пустынная")) return new Color(.9f, .63f, .15f);
        if (province.Contains("Горная")) return new Color(.75f, .2f, .26f);
        if (province.Contains("Прибрежная")) return new Color(.1f, .72f, .8f);
        if (province.Contains("Столичная") || province == "Столица") return new Color(.65f, .35f, .85f);
        return Ink;
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (_topology == null || _topology.Cities.Count == 0) return;
        Rect rect = rectTransform.rect;
        Vector2 size = rect.size;
        if (size.x <= 0 || size.y <= 0) return;
        if (!_drawCitySymbols && _selected != null)
        {
            // Эллипс лежит под значком города: значок остаётся читаемым, выбор заметен по контуру.
            Vector2 center = _topology.CityPosition(_selected, size) + rect.center;
            Ellipse(mesh, center, SelectionRadii, new Color(Selection.r, Selection.g, Selection.b, .28f));
            EllipseRing(mesh, center, SelectionRadii, 3, Selection);
        }
        // Сначала все ореолы, затем линии: ореол соседней дороги не ложится на сердцевину.
        // Дороги выбранного города и текущий маршрут рисуются последними, поверх остальных.
        _roadOrder.Clear();
        for (int i = 0; i < _topology.Roads.Count; i++) _roadOrder.Add(i);
        _roadOrder.Sort((a, b) => Emphasis(_topology.Roads[a]).CompareTo(Emphasis(_topology.Roads[b])));
        for (int pass = 0; pass < 2; pass++)
            foreach (int index in _roadOrder)
            {
                var road = _topology.Roads[index];
                if (!PrepareRoad(road, size, rect.center)) continue;
                var style = Emphasis(road) switch { 2 => RouteRoad, 1 => SelectedRoad, _ => PlainRoad };
                if (pass == 0)
                {
                    Strip(mesh, _points, _fades, GlowOffsets, GlowAlphas, style.GlowWidth * .5f, style.Glow);
                    continue;
                }
                Strip(mesh, _points, _fades, RimOffsets, EdgeAlphas, 1, style.Rim);
                Strip(mesh, _points, _fades, CoreOffsets, EdgeAlphas, 1, style.Core);
            }
        if (!_drawCitySymbols) return;
        for (int i = 0; i < _topology.Cities.Count; i++)
        {
            var city = _topology.Cities[i];
            if (city == null) continue;
            Vector2 position = _topology.CityPosition(city, size) + rect.center;
            Color province = ProvinceColor(city.Data != null ? city.Data.province : null);
            Disc(mesh, position, city.IsCapital ? 13 : 10, Parchment);
            if (city == _selected) Ring(mesh, position, city.IsCapital ? 17 : 14, 2, Selection);
            if (city.IsCapital) Ring(mesh, position, 12, 1.5f, province);
            Ring(mesh, position, 8, 2.5f, Ink);
            Ring(mesh, position, 7.6f, 1.7f, province);
            Disc(mesh, position, _visited.Contains(city) ? 4.3f : 1.6f, province);
        }
    }

    /// <summary>0 — обычная дорога, 1 — дорога выбранного города, 2 — текущий маршрут игрока.</summary>
    private int Emphasis(MapTopology.Road road) =>
        IsActiveRoad(road) ? 2 : road.From == _selected || road.To == _selected ? 1 : 0;

    /// <summary>
    /// Точки кривой дороги на рисунке, обрезанные у значков, и множитель прозрачности:
    /// у концов линия плавно гаснет на длине <see cref="EndFade"/>.
    /// </summary>
    private bool PrepareRoad(MapTopology.Road road, Vector2 size, Vector2 center)
    {
        _points.Clear();
        _fades.Clear();
        if (road.Curve == null) return false;
        for (int j = 0; j < road.Curve.Count; j++)
            _points.Add(_topology.Project(road.Curve[j], size) + center);
        Trim(_points, _cityClearance);
        _points.Reverse();
        Trim(_points, _cityClearance);
        if (_points.Count < 2) return false;
        float total = 0;
        _fades.Add(0);
        for (int j = 1; j < _points.Count; j++)
        {
            total += Vector2.Distance(_points[j - 1], _points[j]);
            _fades.Add(total);
        }
        for (int j = 0; j < _fades.Count; j++)
            _fades[j] = Mathf.Clamp01(Mathf.Min(_fades[j], total - _fades[j]) / EndFade);
        return true;
    }

    /// <summary>Кромки сплошной полосы полуширины <paramref name="half"/> с мягким краем <paramref name="soft"/>.</summary>
    private static float[] BandOffsets(float half, float soft) => new[] { -half - soft, -half, half, half + soft };

    /// <summary>
    /// Сплошная полоса вдоль ломаной без щелей и наложений на изгибах. Поперечный профиль задают
    /// смещения кромок от оси (умножаются на <paramref name="scale"/>) и прозрачность каждой кромки.
    /// </summary>
    private static void Strip(VertexHelper mesh, List<Vector2> points, List<float> fades,
        float[] offsets, float[] alphas, float scale, Color color)
    {
        int rows = offsets.Length, start = mesh.currentVertCount;
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 before = points[Mathf.Max(0, i - 1)], after = points[Mathf.Min(points.Count - 1, i + 1)];
            Vector2 tangent = (after - before).normalized;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            for (int k = 0; k < rows; k++)
                mesh.AddVert(points[i] + normal * (offsets[k] * scale),
                    new Color(color.r, color.g, color.b, color.a * alphas[k] * fades[i]), Vector2.zero);
        }
        for (int i = 1; i < points.Count; i++)
            for (int k = 1; k < rows; k++)
            {
                int a = start + (i - 1) * rows + k - 1, b = a + 1, c = start + i * rows + k, d = c - 1;
                mesh.AddTriangle(a, b, c);
                mesh.AddTriangle(a, c, d);
            }
    }

    private bool IsActiveRoad(MapTopology.Road road)
    {
        if (_activePath == null) return false;
        if (road.Path == _activePath) return true;
        // Обратный маршрут использует ту же дорогу и те же клетки доски.
        return (_activePath.FinishCity == road.From && road.To != null && road.To.Paths != null && road.To.Paths.Contains(_activePath)) ||
            (_activePath.FinishCity == road.To && road.From != null && road.From.Paths != null && road.From.Paths.Contains(_activePath));
    }

    /// <summary>Укорачивает ломаную с начала на заданную длину.</summary>
    private static void Trim(List<Vector2> points, float length)
    {
        while (length > 0 && points.Count > 1)
        {
            float segment = Vector2.Distance(points[0], points[1]);
            if (segment > length)
            {
                points[0] = Vector2.Lerp(points[0], points[1], length / segment);
                return;
            }
            length -= segment;
            points.RemoveAt(0);
        }
    }

    internal static void Disc(VertexHelper mesh, Vector2 center, float radius, Color color) =>
        Ellipse(mesh, center, new Vector2(radius, radius), color);

    internal static void Ring(VertexHelper mesh, Vector2 center, float radius, float width, Color color) =>
        EllipseRing(mesh, center, new Vector2(radius, radius), width, color);

    internal static void Ellipse(VertexHelper mesh, Vector2 center, Vector2 radii, Color color)
    {
        const int segments = 32;
        for (int i = 0; i < segments; i++)
            Triangle(mesh, center, center + Vector2.Scale(Direction(i, segments), radii),
                center + Vector2.Scale(Direction(i + 1, segments), radii), color);
    }

    internal static void EllipseRing(VertexHelper mesh, Vector2 center, Vector2 radii, float width, Color color)
    {
        const int segments = 40;
        Vector2 inner = radii - Vector2.one * (width * .5f), outer = radii + Vector2.one * (width * .5f);
        for (int i = 0; i < segments; i++)
        {
            Vector2 a = Direction(i, segments), b = Direction(i + 1, segments);
            Quad(mesh, center + Vector2.Scale(a, inner), center + Vector2.Scale(a, outer),
                center + Vector2.Scale(b, outer), center + Vector2.Scale(b, inner), color);
        }
    }

    private static Vector2 Direction(int index, int count)
    {
        float angle = index * Mathf.PI * 2 / count;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }

    private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(a, color, Vector2.zero);
        mesh.AddVert(b, color, Vector2.zero);
        mesh.AddVert(c, color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
    }

    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(a, color, Vector2.zero);
        mesh.AddVert(b, color, Vector2.zero);
        mesh.AddVert(c, color, Vector2.zero);
        mesh.AddVert(d, color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }
}
