using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Схема настоящих городов и дорожных клеток. Не изменяет игровую карту.
/// Точка города на схеме может быть сдвинута поправкой миникарты; клетки всегда стоят на своих местах доски.
/// </summary>
public sealed class MapTopology
{
    public sealed class Road
    {
        public City From { get; internal set; }
        public City To { get; internal set; }
        public PathCellInitializer Path { get; internal set; }
        public IReadOnlyList<Vector3> Points { get; internal set; }
        public int Steps => Path.CellCount;
    }

    private readonly List<City> _cities = new();
    private readonly List<Road> _roads = new();
    private readonly Dictionary<City, Vector3> _cityPoints = new();
    private readonly Dictionary<PathCellInitializer, Vector3[]> _paths = new();
    private Vector2 _center;
    private Rect _area;
    public IReadOnlyList<City> Cities => _cities;
    public IReadOnlyList<Road> Roads => _roads;
    public Vector2 WorldSize { get; private set; }
    public bool UsesXZPlane { get; private set; }
    /// <summary>Схема привязана к рисунку: задана мировая область, которую он покрывает.</summary>
    public bool HasArea => _area.width > 0 && _area.height > 0;

    /// <param name="worldArea">Область доски под рисунком (XZ или XY). Пустая — схема вписывается по границам.</param>
    /// <param name="cityOffsets">Сдвиги точек городов в мировых единицах только для схемы
    /// (<see cref="MapArtworkData.BoardOffsets"/>). Концы дорог следуют за городом, клетки остаются на месте.</param>
    public static MapTopology Build(IReadOnlyList<City> cities, Rect worldArea = default,
        IReadOnlyDictionary<City, Vector3> cityOffsets = null)
    {
        var map = new MapTopology { _area = worldArea };
        if (cities == null) { map.CalculateBounds(); return map; }
        var indices = new Dictionary<City, int>();
        foreach (var city in cities)
        {
            if (city == null || indices.ContainsKey(city)) continue;
            indices.Add(city, map._cities.Count);
            map._cities.Add(city);
            Vector3 point = city.transform.position;
            if (cityOffsets != null && cityOffsets.TryGetValue(city, out var shift)) point += shift;
            map._cityPoints.Add(city, point);
        }
        var pairs = new HashSet<(int, int)>();
        foreach (var city in map._cities)
        {
            if (city.Paths == null) continue;
            foreach (var path in city.Paths)
            {
                if (path == null || path.FinishCity == null || path.FinishCity == city ||
                    !indices.ContainsKey(path.FinishCity) || map._paths.ContainsKey(path)) continue;
                var points = new List<Vector3> { map._cityPoints[city] };
                for (int i = 0; i < path.CellCount; i++)
                {
                    var cell = path.GetCell(i);
                    // Одна точка на каждый шаг сохраняет соответствие MapProgress номеру клетки.
                    points.Add(cell != null ? cell.transform.position :
                        Vector3.Lerp(map._cityPoints[city], map._cityPoints[path.FinishCity],
                            (i + 1f) / (path.CellCount + 1f)));
                }
                points.Add(map._cityPoints[path.FinishCity]);
                var route = points.ToArray();
                map._paths.Add(path, route);
                int a = indices[city], b = indices[path.FinishCity];
                if (!pairs.Add((Mathf.Min(a, b), Mathf.Max(a, b)))) continue;
                map._roads.Add(new Road { From = city, To = path.FinishCity, Path = path, Points = route });
            }
        }
        map.CalculateBounds();
        return map;
    }

    private void CalculateBounds()
    {
        var bounds = new Bounds();
        bool initialized = false;
        foreach (var point in _cityPoints.Values) Include(point);
        foreach (var route in _paths.Values)
            foreach (var point in route) Include(point);
        UsesXZPlane = bounds.size.z >= bounds.size.y;
        _center = Plane(bounds.center);
        WorldSize = new Vector2(Mathf.Max(.01f, bounds.size.x),
            Mathf.Max(.01f, UsesXZPlane ? bounds.size.z : bounds.size.y));

        void Include(Vector3 point)
        {
            if (!initialized) { bounds = new Bounds(point, Vector3.zero); initialized = true; }
            else bounds.Encapsulate(point);
        }
    }

    private Vector2 Plane(Vector3 point) => new Vector2(point.x, UsesXZPlane ? point.z : point.y);

    public Vector2 Project(Vector3 worldPosition, Vector2 mapSize)
    {
        if (HasArea)
        {
            // Рисунок растянут на область целиком, поэтому оси масштабируются по отдельности.
            Vector2 point = Plane(worldPosition) - _area.center;
            return new Vector2(point.x / _area.width * mapSize.x, point.y / _area.height * mapSize.y);
        }
        float padding = Mathf.Min(70, Mathf.Min(mapSize.x, mapSize.y) * .15f);
        float scale = Mathf.Min(Mathf.Max(1, mapSize.x - 2 * padding) / WorldSize.x,
            Mathf.Max(1, mapSize.y - 2 * padding) / WorldSize.y);
        return (Plane(worldPosition) - _center) * scale;
    }

    public Vector2 CityPosition(City city, Vector2 mapSize) =>
        city != null && _cityPoints.TryGetValue(city, out var point) ? Project(point, mapSize) : Vector2.zero;

    public Vector2 PathPosition(PathCellInitializer path, float progress, Vector2 mapSize) =>
        path != null && _paths.TryGetValue(path, out var points)
            ? Project(SampleSteps(points, progress), mapSize) : Vector2.zero;

    public Vector2 RoadPosition(Road road, float progress, Vector2 mapSize) =>
        road != null ? Project(SampleSteps(road.Points, progress), mapSize) : Vector2.zero;

    private static Vector3 SampleSteps(IReadOnlyList<Vector3> points, float progress)
    {
        if (points == null || points.Count == 0) return Vector3.zero;
        float position = Mathf.Clamp01(progress) * (points.Count - 1);
        int index = Mathf.Min(Mathf.FloorToInt(position), points.Count - 1);
        return index == points.Count - 1 ? points[index] : Vector3.Lerp(points[index], points[index + 1], position - index);
    }
}
