using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Дороги миникарты и выделение выбранного города. Если у городов есть значки,
/// линии обрываются у значка, а выбранный город обводится эллипсом под значком;
/// без значков рисуются прежние условные знаки городов.
/// </summary>
public sealed class MapCartographyGraphic : MaskableGraphic
{
    internal static readonly Color Ink = new Color(.27f, .21f, .14f);
    internal static readonly Color Parchment = new Color(.96f, .91f, .77f);
    private static readonly Color Selection = new Color(.76f, .49f, .13f);
    private static readonly Color ActiveRoute = new Color(.07f, .48f, .47f);
    private static readonly Vector2 SelectionRadii = new Vector2(40, 27);
    private readonly HashSet<City> _visited = new();
    private readonly List<Vector2> _points = new();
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
        for (int i = 0; i < _topology.Roads.Count; i++)
        {
            var road = _topology.Roads[i];
            bool active = IsActiveRoad(road);
            bool adjacent = road.From == _selected || road.To == _selected;
            _points.Clear();
            for (int j = 0; j < road.Points.Count; j++)
                _points.Add(_topology.Project(road.Points[j], size) + rect.center);
            Trim(_points, _cityClearance);
            _points.Reverse();
            Trim(_points, _cityClearance);
            float distance = 0;
            for (int j = 1; j < _points.Count; j++)
            {
                Vector2 a = _points[j - 1], b = _points[j];
                if (active || adjacent) Line(mesh, a, b, active ? 8 : 7,
                    active ? new Color(ActiveRoute.r, ActiveRoute.g, ActiveRoute.b, .3f)
                        : new Color(Selection.r, Selection.g, Selection.b, .3f));
                DashedLine(mesh, a, b, active ? ActiveRoute : Ink, active ? 3 : 2.4f, ref distance);
            }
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

    private static void DashedLine(VertexHelper mesh, Vector2 a, Vector2 b, Color color, float width, ref float distance)
    {
        const float period = 12, dash = 7;
        float length = Vector2.Distance(a, b);
        if (length < .001f) return;
        Vector2 direction = (b - a) / length;
        float offset = 0;
        while (offset < length)
        {
            float phase = Mathf.Repeat(distance + offset, period);
            bool visible = phase < dash;
            float run = (visible ? dash : period) - phase;
            if (run < .001f) { offset += .001f; continue; }
            float end = Mathf.Min(length, offset + run);
            if (visible) Line(mesh, a + direction * offset, a + direction * end, width, color);
            offset = end;
        }
        distance += length;
    }

    internal static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color color)
    {
        Vector2 delta = b - a;
        if (delta.sqrMagnitude < .000001f) return;
        Vector2 normal = new Vector2(-delta.y, delta.x).normalized * (width * .5f);
        Quad(mesh, a - normal, a + normal, b + normal, b - normal, color);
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
