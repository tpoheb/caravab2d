using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Проверяет топологию миникарты по реальным связям и клеткам, без запуска ходов.</summary>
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
            CheckCellPositions(topology, a, forward, MapSize);
            CheckCellPositions(topology, b, reverse, MapSize);
            for (int i = 0; i <= 12; i++)
                Near(topology.PathPosition(forward, i / 12f, MapSize),
                    topology.PathPosition(reverse, 1 - i / 12f, MapSize),
                    "Обратное направление должно проходить по той же ломаной.");
            Near(topology.PathPosition(forward, .375f, MapSize),
                topology.Project((cells[0].Position + cells[1].Position) * .5f, MapSize),
                "Между игровыми шагами фишка должна следовать сегменту, а не срезать изгиб.");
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
                foreach (var point in road.Points)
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
            CheckCellPositions(topology, a, path, size);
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
            // Концы дорог идут за значком, клетки и прогресс шага остаются на клетках доски.
            CheckCellPositions(shifted, a, forward, size);
            CheckCellPositions(shifted, b, reverse, size);
            Near(shifted.PathPosition(reverse, 1, size), shifted.CityPosition(a, size),
                "Обратный маршрут должен приходить в сдвинутый значок.");
            var line = shifted.Roads.Single();
            Require(line.From == a && line.Points[0] == a.transform.position + shift &&
                line.Points[1] == cells[0].Position && line.Points[line.Points.Count - 1] == b.transform.position,
                "Линия дороги должна начинаться у сдвинутого значка и идти по клеткам доски.");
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
                CheckCellPositions(topology, city, path, MapSize);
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
                    CheckCellPositions(onPicture, city, path, MapSize);
            }
            for (int i = 0; i < transforms.Length; i++)
                Require(transforms[i].position == positions[i], "Построение миникарты не должно перемещать игровые объекты.");
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    private static void CheckCellPositions(MapTopology topology, City from, PathCellInitializer path, Vector2 size)
    {
        Near(topology.PathPosition(path, 0, size), topology.CityPosition(from, size), "Начало маршрута должно совпадать с городом.");
        Near(topology.PathPosition(path, 1, size), topology.CityPosition(path.FinishCity, size), "Конец маршрута должен совпадать с городом.");
        for (int i = 0; i < path.CellCount; i++)
            Near(topology.PathPosition(path, (i + 1f) / (path.CellCount + 1f), size),
                topology.Project(path.GetCell(i).Position, size), "Прогресс шага должен попадать в соответствующую клетку.");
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
