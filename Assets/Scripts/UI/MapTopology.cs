using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Схема настоящих городов и дорожных клеток. Не изменяет игровую карту.
/// Точка города на схеме может быть сдвинута поправкой миникарты. Линия дороги на миникарте —
/// плавная изогнутая кривая между точками городов; шаги маршрута расставлены по ней через равные промежутки.
/// </summary>
public sealed class MapTopology
{
    public sealed class Road
    {
        public City From { get; internal set; }
        public City To { get; internal set; }
        public PathCellInitializer Path { get; internal set; }
        /// <summary>Настоящий маршрут: город отправления, клетки доски, город назначения.</summary>
        public IReadOnlyList<Vector3> Points { get; internal set; }
        /// <summary>Линия на миникарте от <see cref="From"/> к <see cref="To"/> (мировые координаты).</summary>
        public IReadOnlyList<Vector3> Curve { get; internal set; }
        public int Steps => Path.CellCount;
    }

    /// <summary>Ломаная кривой с накопленной длиной для выборки по доле пути.</summary>
    private sealed class Polyline
    {
        internal readonly Vector3[] Points;
        private readonly float[] _lengths;

        internal Polyline(Vector3[] points)
        {
            Points = points;
            _lengths = new float[points.Length];
            for (int i = 1; i < points.Length; i++)
                _lengths[i] = _lengths[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        }

        internal Polyline Reversed()
        {
            var points = (Vector3[])Points.Clone();
            System.Array.Reverse(points);
            return new Polyline(points);
        }

        /// <summary>Точка на доле длины кривой: равные доли — равные отрезки линии.</summary>
        internal Vector3 Sample(float progress)
        {
            if (Points.Length == 0) return Vector3.zero;
            float total = _lengths[_lengths.Length - 1];
            if (total < 1e-6f) return Points[0];
            float target = Mathf.Clamp01(progress) * total;
            int index = System.Array.BinarySearch(_lengths, target);
            if (index >= 0) return Points[index];
            index = ~index;
            if (index >= Points.Length) return Points[Points.Length - 1];
            float segment = _lengths[index] - _lengths[index - 1];
            return Vector3.Lerp(Points[index - 1], Points[index], segment > 0 ? (target - _lengths[index - 1]) / segment : 0);
        }
    }

    /// <summary>Число отрезков кривой одной дороги.</summary>
    public const int CurveSegments = 48;
    // Изгиб в долях длины дороги: дуга (полуволна синуса) и лёгкая S-образность (полная волна).
    public const float ArcMin = .08f, ArcMax = .13f, WaveMin = .02f, WaveMax = .04f;

    private readonly List<City> _cities = new();
    private readonly List<Road> _roads = new();
    private readonly Dictionary<City, Vector3> _cityPoints = new();
    private readonly Dictionary<PathCellInitializer, Vector3[]> _paths = new();
    private readonly Dictionary<PathCellInitializer, Polyline> _curves = new();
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
    /// (<see cref="MapArtworkData.BoardOffsets"/>). Кривые дорог начинаются и кончаются в сдвинутых точках.</param>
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
        var routes = new List<(PathCellInitializer Path, City From, City To)>();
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
                routes.Add((path, city, path.FinishCity));
                int a = indices[city], b = indices[path.FinishCity];
                if (!pairs.Add((Mathf.Min(a, b), Mathf.Max(a, b)))) continue;
                map._roads.Add(new Road { From = city, To = path.FinishCity, Path = path, Points = route });
            }
        }
        // Плоскость карты нужна для нормали изгиба; после кривых границы пересчитываются с их изгибами.
        map.CalculateBounds();
        var shared = new Dictionary<(City, City), Polyline>();
        foreach (var route in routes)
            map._curves.Add(route.Path, map.CurveBetween(route.From, route.To, indices, shared));
        foreach (var road in map._roads) road.Curve = map._curves[road.Path].Points;
        map.CalculateBounds();
        return map;
    }

    /// <summary>
    /// Кривая дороги в направлении from → to. Оба направления одной дороги используют одну кривую:
    /// она строится для упорядоченной пары городов, обратное направление получает её в обратном порядке.
    /// </summary>
    private Polyline CurveBetween(City from, City to, Dictionary<City, int> indices,
        Dictionary<(City, City), Polyline> shared)
    {
        int order = string.CompareOrdinal(from.name, to.name);
        bool forward = order != 0 ? order < 0 : indices[from] < indices[to];
        var key = forward ? (from, to) : (to, from);
        if (!shared.TryGetValue(key, out var curve))
        {
            curve = new Polyline(Bend(key.Item1, key.Item2));
            shared.Add(key, curve);
        }
        return forward ? curve : curve.Reversed();
    }

    // Знаки изгиба по порядку: сначала по зерну дороги, затем зеркальные варианты.
    private static readonly (int Arc, int Wave)[] BendVariants = { (1, 1), (-1, 1), (1, -1), (-1, -1) };
    /// <summary>Желаемое расстояние кривой от чужих городов в долях большего размера схемы.</summary>
    public const float CityClearance = .025f;

    /// <summary>
    /// Изгиб дороги между двумя городами. Величина и направление выбираются по зерну из имён городов,
    /// поэтому карта одинакова при каждом открытии. Если кривая выходит за рисунок или проходит
    /// ближе <see cref="CityClearance"/> к чужому городу, пробуются зеркальные варианты; без подходящего
    /// берётся самый далёкий от городов, а выход за рисунок обрезается его краем.
    /// </summary>
    private Vector3[] Bend(City first, City second)
    {
        uint seed = Seed(first, second);
        float arc = Mathf.Lerp(ArcMin, ArcMax, Unit(seed, 1)) * (Unit(seed, 2) < .5f ? -1 : 1);
        float wave = Mathf.Lerp(WaveMin, WaveMax, Unit(seed, 3)) * (Unit(seed, 4) < .5f ? -1 : 1);
        float clearance = Mathf.Max(WorldSize.x, WorldSize.y) * CityClearance;
        Vector3[] best = null;
        float bestScore = float.MinValue;
        bool bestInside = true;
        foreach (var signs in BendVariants)
        {
            var points = BendPoints(_cityPoints[first], _cityPoints[second], arc * signs.Arc, wave * signs.Wave);
            bool inside = Inside(points);
            float distance = DistanceToOtherCities(points, first, second);
            if (inside && distance >= clearance) return points;
            float score = (inside ? 0 : -1e6f) + Mathf.Min(distance, 1e5f);
            if (score > bestScore) { best = points; bestScore = score; bestInside = inside; }
        }
        if (!bestInside)
            for (int i = 0; i < best.Length; i++)
            {
                Vector2 point = Plane(best[i]);
                point = new Vector2(Mathf.Clamp(point.x, _area.xMin, _area.xMax), Mathf.Clamp(point.y, _area.yMin, _area.yMax));
                best[i] = UsesXZPlane ? new Vector3(point.x, best[i].y, point.y) : new Vector3(point.x, point.y, best[i].z);
            }
        return best;
    }

    /// <summary>Все точки на рисунке, включая его края (город может стоять ровно на границе области).</summary>
    private bool Inside(Vector3[] points)
    {
        if (!HasArea) return true;
        foreach (var point in points)
        {
            Vector2 flat = Plane(point);
            if (flat.x < _area.xMin || flat.x > _area.xMax || flat.y < _area.yMin || flat.y > _area.yMax) return false;
        }
        return true;
    }

    private float DistanceToOtherCities(Vector3[] points, City first, City second)
    {
        float result = float.MaxValue;
        foreach (var pair in _cityPoints)
        {
            if (pair.Key == first || pair.Key == second) continue;
            Vector2 city = Plane(pair.Value);
            foreach (var point in points) result = Mathf.Min(result, Vector2.Distance(city, Plane(point)));
        }
        return result;
    }

    /// <summary>
    /// Прямая между точками плюс изгиб по нормали в плоскости карты:
    /// длина × (arc·sin(πt) + wave·sin(2πt)). Концы точно в городах, середина отходит на |arc| длины.
    /// </summary>
    private Vector3[] BendPoints(Vector3 from, Vector3 to, float arc, float wave)
    {
        Vector2 delta = Plane(to - from);
        Vector2 normal = new Vector2(-delta.y, delta.x).normalized;
        Vector3 side = UsesXZPlane ? new Vector3(normal.x, 0, normal.y) : new Vector3(normal.x, normal.y, 0);
        float length = delta.magnitude;
        var points = new Vector3[CurveSegments + 1];
        for (int i = 0; i <= CurveSegments; i++)
        {
            float t = i / (float)CurveSegments;
            float bend = arc * Mathf.Sin(Mathf.PI * t) + wave * Mathf.Sin(2 * Mathf.PI * t);
            points[i] = Vector3.LerpUnclamped(from, to, t) + side * (bend * length);
        }
        points[0] = from;
        points[CurveSegments] = to;
        return points;
    }

    private static uint Seed(City a, City b)
    {
        uint hash = 2166136261;
        foreach (char c in a.name + "|" + b.name)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash;
    }

    /// <summary>Детерминированное число 0…1 из зерна дороги.</summary>
    private static float Unit(uint seed, uint salt)
    {
        uint x = seed ^ (salt * 0x9E3779B9u);
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }

    private void CalculateBounds()
    {
        var bounds = new Bounds();
        bool initialized = false;
        foreach (var point in _cityPoints.Values) Include(point);
        foreach (var route in _paths.Values)
            foreach (var point in route) Include(point);
        foreach (var curve in _curves.Values)
            foreach (var point in curve.Points) Include(point);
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

    /// <summary>
    /// Точка маршрута на кривой дороги. Прогресс шага (<see cref="PathController.MapProgress"/>) — доля длины кривой,
    /// поэтому шаги стоят на линии через равные промежутки.
    /// </summary>
    public Vector2 PathPosition(PathCellInitializer path, float progress, Vector2 mapSize) =>
        path != null && _curves.TryGetValue(path, out var curve)
            ? Project(curve.Sample(progress), mapSize) : Vector2.zero;

    public Vector2 RoadPosition(Road road, float progress, Vector2 mapSize) =>
        road != null ? PathPosition(road.Path, progress, mapSize) : Vector2.zero;
}
