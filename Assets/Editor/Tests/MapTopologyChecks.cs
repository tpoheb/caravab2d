using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Проверяет топологию миникарты (связи, кривые дорог, шаги на них) без запуска ходов.</summary>
public static class MapTopologyChecks
{
    private static readonly Vector2 MapSize = new Vector2(920, 510);

    [MenuItem("Tools/Проверки/Топология миникарты")]
    public static void Run()
    {
        Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Проверяйте топологию вне Play Mode.");
        CheckIrregularRoutes();
        CheckFlatAndSingleCity();
        CheckWorldArea();
        CheckCityOffsets();
        CheckCityClearance();
        CheckTabletopScene();
        Debug.Log("MAP_TOPOLOGY_CHECKS_PASSED");
    }

    private static void CheckIrregularRoutes()
    {
        var root = new GameObject("MapTopologyChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var a = CityAt(root.transform, "CityA", new Vector3(10, 0, 20));
            var b = CityAt(root.transform, "CityB", new Vector3(40, 0, 20));
            var c = CityAt(root.transform, "CityC", new Vector3(10, 0, 32));
            // Большой изгиб вне границ городов и неравные интервалы между клетками.
            var cells = new[] {
                CellAt(root.transform, "CellA", new Vector3(11, 0, 20)),
                CellAt(root.transform, "CellB", new Vector3(12, 0, 45)),
                CellAt(root.transform, "CellC", new Vector3(39, 0, 21))
            };
            var forward = Path(root.transform, "RoadA_B", a, b, cells);
            var reverse = Path(root.transform, "RoadB_A", b, a, cells.Reverse().ToArray());
            Path(root.transform, "RoadA_C", a, c, Array.Empty<Cell>());
            // Повторная ссылка и противоположное направление не создают новые линии.
            a.Paths.Add(forward);
            var topology = MapTopology.Build(new[] { a, b, c });
            Require(topology.UsesXZPlane, "Настольная карта должна проецироваться из XZ.");
            Require(topology.Cities.Count == 3 && topology.Roads.Count == 2,
                "Миникарта должна объединять повторные ссылки и два направления одной дороги.");
            var road = topology.Roads.Single(value => value.From == a && value.To == b || value.From == b && value.To == a);
            Require(road.Steps == 3 && road.Points.Count == 5,
                "Дорога должна хранить реальные три клетки и оба города.");
            Require(road.Curve.Count == MapTopology.CurveSegments + 1, "Линия дороги должна быть плавной кривой.");
            foreach (var line in topology.Roads) CheckBend(topology, line);
            CheckRoutePositions(topology, a, forward, MapSize, true);
            CheckRoutePositions(topology, b, reverse, MapSize, true);
            for (int i = 0; i <= 12; i++)
                Near(topology.PathPosition(forward, i / 12f, MapSize),
                    topology.PathPosition(reverse, 1 - i / 12f, MapSize),
                    "Обратное направление должно проходить по той же кривой.");
            var again = MapTopology.Build(new[] { a, b, c });
            for (int i = 0; i < topology.Roads.Count; i++)
                Require(topology.Roads[i].Curve.SequenceEqual(again.Roads[i].Curve),
                    "Изгиб дороги не должен меняться между построениями карты.");
            Near(topology.PathPosition(forward, -1, MapSize), topology.CityPosition(a, MapSize),
                "Отрицательный прогресс должен ограничиваться началом маршрута.");
            Near(topology.PathPosition(forward, 2, MapSize), topology.CityPosition(b, MapSize),
                "Прогресс за пределом единицы должен ограничиваться концом маршрута.");
            foreach (var size in new[] { new Vector2(600, 220), new Vector2(220, 600) })
            {
                Vector2 origin = topology.Project(a.transform.position, size);
                float xUnit = Vector2.Distance(origin, topology.Project(a.transform.position + Vector3.right, size));
                float zUnit = Vector2.Distance(origin, topology.Project(a.transform.position + Vector3.forward, size));
                Require(Mathf.Abs(xUnit - zUnit) < .001f && xUnit > 0,
                    "Широкая и высокая панели должны сохранять единый масштаб обеих осей.");
                foreach (var point in road.Points.Concat(road.Curve))
                {
                    var projected = topology.Project(point, size);
                    Require(Mathf.Abs(projected.x) < size.x / 2 && Mathf.Abs(projected.y) < size.y / 2,
                        "При вписывании должны учитываться изгибы дорог за границами городов.");
                }
            }
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void CheckFlatAndSingleCity()
    {
        var root = new GameObject("MapTopologyFlatChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var a = CityAt(root.transform, "CityA", new Vector3(0, 0, 0));
            var b = CityAt(root.transform, "CityB", new Vector3(20, 10, 0));
            var flat = MapTopology.Build(new[] { a, b });
            Require(!flat.UsesXZPlane, "Для плоской исходной карты требуется проекция XY.");
            Require(Mathf.Abs(flat.CityPosition(a, MapSize).y - flat.CityPosition(b, MapSize).y) > 1,
                "Города плоской карты не должны схлопываться в горизонтальную линию.");
            var single = MapTopology.Build(new[] { a });
            Require(single.Roads.Count == 0, "Один город не должен создавать дорогу.");
            var point = single.CityPosition(a, MapSize);
            Require(!float.IsNaN(point.x) && !float.IsInfinity(point.x) &&
                !float.IsNaN(point.y) && !float.IsInfinity(point.y),
                "Вырожденные границы не должны давать бесконечные координаты.");
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void CheckWorldArea()
    {
        var root = new GameObject("MapTopologyAreaChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var a = CityAt(root.transform, "CityA", new Vector3(-10, 0, -5));
            var b = CityAt(root.transform, "CityB", new Vector3(30, 0, 15));
            var cell = CellAt(root.transform, "CellA", new Vector3(10, 0, 5));
            var path = Path(root.transform, "RoadA_B", a, b, new[] { cell });
            // Рисунок покрывает x -10…30, z -5…15: углы области совпадают с углами рисунка.
            var topology = MapTopology.Build(new[] { a, b }, new Rect(-10, -5, 40, 20));
            Require(topology.HasArea, "Заданная область должна привязывать схему к рисунку.");
            var size = new Vector2(800, 300);
            Near(topology.CityPosition(a, size), new Vector2(-400, -150), "Левый нижний угол области — левый нижний угол рисунка.");
            Near(topology.CityPosition(b, size), new Vector2(400, 150), "Правый верхний угол области — правый верхний угол рисунка.");
            Near(topology.Project(cell.Position, size), Vector2.zero, "Центр области — центр рисунка.");
            CheckRoutePositions(topology, a, path, size, false);
            var fitted = MapTopology.Build(new[] { a, b });
            Require(!fitted.HasArea, "Без области схема по-прежнему вписывается по границам.");
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void CheckCityOffsets()
    {
        var root = new GameObject("MapTopologyOffsetChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var a = CityAt(root.transform, "CityA", new Vector3(-10, 0, -5));
            var b = CityAt(root.transform, "CityB", new Vector3(30, 0, 15));
            var cells = new[] { CellAt(root.transform, "CellA", new Vector3(0, 0, 0)),
                CellAt(root.transform, "CellB", new Vector3(20, 0, 10)) };
            var forward = Path(root.transform, "RoadA_B", a, b, cells);
            var reverse = Path(root.transform, "RoadB_A", b, a, cells.Reverse().ToArray());
            var area = new Rect(-10, -5, 40, 20);
            var size = new Vector2(800, 300);
            var shift = new Vector3(4, 0, 2);
            var plain = MapTopology.Build(new[] { a, b }, area);
            var shifted = MapTopology.Build(new[] { a, b }, area, new Dictionary<City, Vector3> { { a, shift } });
            Require(a.transform.position == new Vector3(-10, 0, -5), "Поправка миникарты не должна двигать город на доске.");
            Near(shifted.CityPosition(a, size), shifted.Project(a.transform.position + shift, size),
                "Значок города должен сдвигаться на поправку.");
            Near(shifted.CityPosition(a, size) - plain.CityPosition(a, size), new Vector2(80, 30),
                "Сдвиг 4×2 единицы доски при области 40×20 — это 80×30 единиц рисунка 800×300.");
            Near(shifted.CityPosition(b, size), plain.CityPosition(b, size), "Город без поправки остаётся на месте.");
            // Кривая дороги и шаги каравана идут от сдвинутого значка; клетки доски не меняются.
            CheckRoutePositions(shifted, a, forward, size, false);
            CheckRoutePositions(shifted, b, reverse, size, false);
            Near(shifted.PathPosition(reverse, 1, size), shifted.CityPosition(a, size),
                "Обратный маршрут должен приходить в сдвинутый значок.");
            var line = shifted.Roads.Single();
            Require(line.From == a && line.Points[0] == a.transform.position + shift &&
                line.Points[1] == cells[0].Position && line.Points[line.Points.Count - 1] == b.transform.position,
                "Маршрут дороги должен начинаться у сдвинутого значка и хранить клетки доски.");
            Require(line.Curve[0] == a.transform.position + shift && line.Curve[line.Curve.Count - 1] == b.transform.position,
                "Кривая дороги должна идти от сдвинутого значка к городу.");
            Require(cells[0].Position == new Vector3(0, 0, 0) && cells[1].Position == new Vector3(20, 0, 10),
                "Поправка миникарты не должна двигать клетки доски.");
            var empty = MapTopology.Build(new[] { a, b }, area, new Dictionary<City, Vector3>());
            Near(empty.CityPosition(a, size), plain.CityPosition(a, size), "Пустой список поправок ничего не меняет.");
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static void CheckTabletopScene()
    {
        var scene = EditorSceneManager.OpenPreviewScene(TabletopCameraStudySetup.ScenePath);
        try
        {
            var cities = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CityManager>(true))
                .Single().AllCities;
            var transforms = cities.Select(city => city.transform).Concat(cities.SelectMany(city => city.Paths)
                .SelectMany(path => Enumerable.Range(0, path.CellCount).Select(i => path.GetCell(i).transform))).Distinct().ToArray();
            var positions = transforms.Select(value => value.position).ToArray();
            var topology = MapTopology.Build(cities);
            Require(cities.Count == 18 && topology.Cities.Count == 18 && topology.Roads.Count == 18 && topology.UsesXZPlane,
                "Настольная сцена должна давать 18 городов и 18 дорог на плоскости XZ.");
            var uniqueCells = new HashSet<Cell>();
            int directions = 0;
            foreach (var city in cities)
            foreach (var path in city.Paths)
            {
                directions++;
                Require(cities.Contains(path.FinishCity), "Дорога должна вести к городу той же карты.");
                CheckRoutePositions(topology, city, path, MapSize, true);
                for (int i = 0; i < path.CellCount; i++) uniqueCells.Add(path.GetCell(i));
                var reverse = path.FinishCity.Paths.Single(value => value.FinishCity == city);
                for (int i = 0; i <= path.CellCount + 1; i++)
                {
                    float progress = i / (path.CellCount + 1f);
                    Near(topology.PathPosition(path, progress, MapSize),
                        topology.PathPosition(reverse, 1 - progress, MapSize),
                        "Оба направления реальной дороги должны показывать одну позицию.");
                }
            }
            Require(directions == 36 && uniqueCells.Count == 82 && topology.Roads.Sum(road => road.Steps) == 82,
                "Схема должна использовать 36 направлений и 82 существующие игровые клетки.");
            foreach (var road in topology.Roads) CheckBend(topology, road);
            var artwork = AssetDatabase.LoadAssetAtPath<MapArtworkData>(MapArtworkImporter.DataPath);
            Require(artwork != null && artwork.HasWorldArea, "В WorldMapArtwork должна быть задана область доски под рисунком.");
            var area = artwork.worldArea;
            foreach (var position in positions)
                Require(area.Contains(new Vector2(position.x, position.z)),
                    "Все города и клетки доски должны попадать на рисунок миникарты.");
            var sources = cities.Select(city => city.SourceData).ToList();
            var listed = new HashSet<CityData>();
            foreach (var entry in artwork.cityOffsets)
            {
                Require(entry != null && entry.city != null && listed.Add(entry.city),
                    "Поправка миникарты должна указывать город и не повторяться.");
                Require(sources.Contains(entry.city), "Поправка миникарты должна относиться к городу сцены: " + entry.city.name);
            }
            var offsets = artwork.BoardOffsets(cities);
            var onPicture = MapTopology.Build(cities, area, offsets);
            foreach (var city in cities)
            {
                Vector3 point = city.transform.position + (offsets.TryGetValue(city, out var shift) ? shift : Vector3.zero);
                Require(area.Contains(new Vector2(point.x, point.z)),
                    "Поправка не должна выводить значок за рисунок миникарты: " + city.CityName);
                foreach (var path in city.Paths)
                    CheckRoutePositions(onPicture, city, path, MapSize, false);
            }
            foreach (var road in onPicture.Roads)
            foreach (var point in road.Curve)
                Require(point.x >= area.xMin && point.x <= area.xMax && point.z >= area.yMin && point.z <= area.yMax,
                    $"Линия дороги {road.From.CityName} — {road.To.CityName} не должна выходить за рисунок миникарты.");
            for (int i = 0; i < transforms.Length; i++)
                Require(transforms[i].position == positions[i], "Построение миникарты не должно перемещать игровые объекты.");
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    /// <summary>Кривая дороги обходит чужой город, если это позволяет зеркальный вариант изгиба.</summary>
    private static void CheckCityClearance()
    {
        var root = new GameObject("MapTopologyClearanceChecks") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var a = CityAt(root.transform, "CityA", new Vector3(0, 0, 0));
            var b = CityAt(root.transform, "CityB", new Vector3(20, 0, 0));
            // Чужой город рядом с серединой дороги: изгиб к нему прошёл бы почти через значок.
            var c = CityAt(root.transform, "CityC", new Vector3(10, 0, 1.5f));
            Path(root.transform, "RoadA_B", a, b, new[] { CellAt(root.transform, "CellA", new Vector3(10, 0, 0)) });
            var topology = MapTopology.Build(new[] { a, b, c });
            var road = topology.Roads.Single();
            float clearance = 20 * MapTopology.CityClearance;
            Require(road.Curve.All(point => Vector3.Distance(point, c.transform.position) >= clearance),
                "Кривая дороги должна обходить чужой город.");
            CheckBend(topology, road);
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>
    /// Маршрут начинается и кончается в городах, шаги лежат на кривой дороги;
    /// при равном масштабе осей — через равные промежутки по её длине.
    /// </summary>
    private static void CheckRoutePositions(MapTopology topology, City from, PathCellInitializer path, Vector2 size,
        bool evenSpacing)
    {
        Near(topology.PathPosition(path, 0, size), topology.CityPosition(from, size), "Начало маршрута должно совпадать с городом.");
        Near(topology.PathPosition(path, 1, size), topology.CityPosition(path.FinishCity, size), "Конец маршрута должен совпадать с городом.");
        var road = topology.Roads.Single(value => value.From == from && value.To == path.FinishCity ||
            value.From == path.FinishCity && value.To == from);
        var curve = road.Curve.Select(point => topology.Project(point, size)).ToArray();
        int steps = path.CellCount + 1;
        var positions = Enumerable.Range(0, steps + 1)
            .Select(i => topology.PathPosition(path, i / (float)steps, size)).ToArray();
        foreach (var position in positions)
            Require(DistanceToPolyline(position, curve) < .01f, "Шаг маршрута должен лежать на линии дороги.");
        if (!evenSpacing) return;
        var gaps = Enumerable.Range(1, steps).Select(i => Vector2.Distance(positions[i - 1], positions[i])).ToArray();
        // Шаги равны по длине кривой; прямые расстояния между ними на изгибе короче не больше чем на несколько процентов.
        Require(gaps.Min() > 0 && gaps.Max() / gaps.Min() < 1.08f,
            "Шаги маршрута должны идти по линии дороги через равные промежутки.");
    }

    /// <summary>Линия дороги изогнута: середина отходит от прямой не меньше ArcMin и не больше ArcMax + WaveMax длины.</summary>
    private static void CheckBend(MapTopology topology, MapTopology.Road road)
    {
        Vector2 Flat(Vector3 point) => new Vector2(point.x, topology.UsesXZPlane ? point.z : point.y);
        Vector2 start = Flat(road.Curve[0]), end = Flat(road.Curve[road.Curve.Count - 1]);
        float length = Vector2.Distance(start, end);
        Require(length > 0, "Города дороги не должны совпадать.");
        Vector2 direction = (end - start) / length;
        float deviation = road.Curve.Max(point =>
        {
            Vector2 offset = Flat(point) - start;
            return Mathf.Abs(direction.x * offset.y - direction.y * offset.x);
        });
        Require(deviation >= MapTopology.ArcMin * length * .999f &&
            deviation <= (MapTopology.ArcMax + MapTopology.WaveMax) * length * 1.001f,
            $"Линия дороги {road.From.name} — {road.To.name} должна быть заметно, но умеренно изогнута.");
    }

    private static float DistanceToPolyline(Vector2 point, Vector2[] line)
    {
        float result = float.MaxValue;
        for (int i = 1; i < line.Length; i++)
        {
            Vector2 a = line[i - 1], segment = line[i] - a;
            float t = segment.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(point - a, segment) / segment.sqrMagnitude) : 0;
            result = Mathf.Min(result, Vector2.Distance(point, a + segment * t));
        }
        return result;
    }

    private static City CityAt(Transform parent, string name, Vector3 position)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.position = position;
        return root.AddComponent<City>();
    }

    private static Cell CellAt(Transform parent, string name, Vector3 position)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.position = position;
        return root.AddComponent<Cell>();
    }

    private static PathCellInitializer Path(Transform parent, string name, City from, City to, Cell[] cells)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var path = root.AddComponent<PathCellInitializer>();
        var serialized = new SerializedObject(path);
        serialized.FindProperty("finishCity").objectReferenceValue = to;
        serialized.FindProperty("initializeOnStart").boolValue = false;
        var assigned = serialized.FindProperty("_routeCells");
        assigned.arraySize = cells.Length;
        for (int i = 0; i < cells.Length; i++) assigned.GetArrayElementAtIndex(i).objectReferenceValue = cells[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
        from.Paths.Add(path);
        return path;
    }

    private static void Near(Vector2 actual, Vector2 expected, string message)
    {
        Require(Vector2.Distance(actual, expected) < .002f, message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
