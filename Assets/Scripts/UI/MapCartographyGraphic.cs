using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Условные знаки городов и дорог без зависимости от иллюстрации карты.</summary>
public sealed class MapCartographyGraphic : MaskableGraphic
{
    private static readonly Color Ink = new Color(.27f, .21f, .14f);
    private static readonly Color Parchment = new Color(.88f, .81f, .65f);
    private static readonly Color Selection = new Color(.76f, .49f, .13f);
    private static readonly Color ActiveRoute = new Color(.07f, .48f, .47f);
    private readonly HashSet<City> _visited = new();
    private MapTopology _topology;
    private City _selected;
    private PathCellInitializer _activePath;

    public void Configure(MapTopology topology)
    {
        raycastTarget = false;
        if (ReferenceEquals(_topology, topology)) return;
        _topology = topology;
        _visited.Clear();
        SetVerticesDirty();
    }

    public void ShowState(City selected, PathCellInitializer activePath, CityManager cities)
    {
        bool changed = _selected != selected || _activePath != activePath;
        _selected = selected;
        _activePath = activePath;
        if (_topology != null)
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
        for (int i = 0; i < _topology.Roads.Count; i++)
        {
            var road = _topology.Roads[i];
            bool active = IsActiveRoad(road);
            bool adjacent = road.From == _selected || road.To == _selected;
            float distance = 0;
            for (int j = 1; j < road.Points.Count; j++)
            {
                Vector2 a = _topology.Project(road.Points[j - 1], size) + rect.center;
                Vector2 b = _topology.Project(road.Points[j], size) + rect.center;
                if (active || adjacent) Line(mesh, a, b, active ? 7 : 6,
                    active ? new Color(ActiveRoute.r, ActiveRoute.g, ActiveRoute.b, .24f)
                        : new Color(Selection.r, Selection.g, Selection.b, .23f));
                DashedLine(mesh, a, b, active ? ActiveRoute : Ink, ref distance);
            }
        }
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
        if (size.x >= 160 && size.y >= 110)
        {
            Vector2 compass = new Vector2(rect.xMin + 28, rect.yMax - 28);
            Line(mesh, compass + Vector2.down * 15, compass + Vector2.up * 15, 1.3f, Ink);
            Line(mesh, compass + Vector2.left * 9, compass + Vector2.right * 9, 1.3f, Ink);
            Triangle(mesh, compass + new Vector2(0, 15), compass + new Vector2(-4, -3),
                compass + new Vector2(4, -3), Selection);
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

    private static void DashedLine(VertexHelper mesh, Vector2 a, Vector2 b, Color color, ref float distance)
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
            if (visible) Line(mesh, a + direction * offset, a + direction * end, 2, color);
            offset = end;
        }
        distance += length;
    }

    private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color color)
    {
        Vector2 delta = b - a;
        if (delta.sqrMagnitude < .000001f) return;
        Vector2 normal = new Vector2(-delta.y, delta.x).normalized * (width * .5f);
        Quad(mesh, a - normal, a + normal, b + normal, b - normal, color);
    }

    private static void Disc(VertexHelper mesh, Vector2 center, float radius, Color color)
    {
        const int segments = 24;
        for (int i = 0; i < segments; i++)
            Triangle(mesh, center, center + Direction(i, segments) * radius,
                center + Direction(i + 1, segments) * radius, color);
    }

    private static void Ring(VertexHelper mesh, Vector2 center, float radius, float width, Color color)
    {
        const int segments = 32;
        for (int i = 0; i < segments; i++)
        {
            Vector2 a = Direction(i, segments), b = Direction(i + 1, segments);
            Quad(mesh, center + a * (radius - width * .5f), center + a * (radius + width * .5f),
                center + b * (radius + width * .5f), center + b * (radius - width * .5f), color);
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
