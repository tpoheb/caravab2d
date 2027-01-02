using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>Фишки участников и список имён. Читает движение, не изменяет его.</summary>
internal sealed class MapCaravanLayer
{
    private sealed class Entry
    {
        internal AITrader Trader;
        // Номер места игрока; -1 — караван ИИ.
        internal int Seat = -1;
        internal RectTransform Marker;
        internal TextMeshProUGUI Caption;
        internal string Name;
    }

    private const float LegendRow = 42;
    // Фишка в городе стоит справа над значком (ширина 40), чтобы не закрывать его.
    private static readonly Vector2 CityOffset = new Vector2(21, 15);
    private readonly MapTopology _topology;
    private readonly Vector2 _mapSize;
    private readonly List<Entry> _entries = new();
    private readonly List<Vector2> _occupied = new();
    private readonly CityManager _cities;
    private readonly IReadOnlyDictionary<City, Vector2> _positions;
    private static readonly Color[] Colors = {
        new Color(.05f, .48f, .46f), new Color(.72f, .21f, .16f),
        new Color(.28f, .36f, .72f), new Color(.55f, .28f, .65f),
        new Color(.38f, .48f, .16f), new Color(.70f, .40f, .08f)
    };
    // Сохранённые места хранят ID объектов сцены; поиск по сцене выполняется один раз на ID.
    private readonly Dictionary<string, Component> _resolved = new();

    /// <summary>Цвет каравана по порядку: сначала игроки, затем ИИ. Им же окрашены фишки мест на доске.</summary>
    internal static Color CaravanColor(int index) => Colors[index % Colors.Length];

    internal MapCaravanLayer(CityManager cities, AITurnManager ai,
        IReadOnlyDictionary<City, Vector2> positions, Transform layer, Transform legend,
        TMP_FontAsset font, MapTopology topology, Vector2 mapSize)
    {
        _cities = cities;
        _topology = topology;
        _mapSize = mapSize;
        _positions = positions;
        var game = GameManager.Instance;
        int seats = game != null ? game.SeatCount : 1;
        for (int seat = 0; seat < seats; seat++)
            Add(null, seat, seats > 1 ? game.SeatName(seat) : "Вы", layer, legend, font);
        if (ai != null)
            foreach (var trader in ai.AiTraders)
                if (trader != null) Add(trader, -1, trader.DisplayName, layer, legend, font);
    }

    private void Add(AITrader trader, int seat, string name, Transform layer, Transform legend,
        TMP_FontAsset font)
    {
        int index = _entries.Count;
        var color = Colors[index % Colors.Length];
        var marker = MapPanelWidgets.Image("CaravanMarker", layer, Vector2.zero, new Vector2(22, 22), color);
        marker.transform.localRotation = Quaternion.Euler(0, 0, 45);
        var number = MapPanelWidgets.Text("Number", marker.transform, Vector2.zero, new Vector2(22, 22),
            (index + 1).ToString(), 16, font);
        number.rectTransform.localRotation = Quaternion.Euler(0, 0, -45);
        number.color = Color.white;
        var outline = marker.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = Color.white;
        outline.effectDistance = new Vector2(2, -2);
        var caption = MapPanelWidgets.Text("CaravanName", legend, new Vector2(0, -index * LegendRow),
            new Vector2(MapPanelWidgets.ColumnWidth, LegendRow), "", 17, font, TextAlignmentOptions.TopLeft);
        caption.color = color;
        caption.enableAutoSizing = true;
        caption.fontSizeMin = 13;
        caption.fontSizeMax = 17;
        caption.lineSpacing = -12;
        _entries.Add(new Entry { Trader = trader, Seat = seat, Name = name,
            Marker = marker.rectTransform, Caption = caption });
    }

    /// <summary>Город и дорога каравана: активный игрок — из сцены, остальные места — из сохранённого состояния.</summary>
    private void Locate(Entry entry, out City city, out PathCellInitializer path, out float progress)
    {
        city = null; path = null; progress = 0;
        if (entry.Trader != null)
        {
            city = entry.Trader.CurrentCity;
            var route = entry.Trader.GetComponent<PathController>();
            if (route != null && route.HasActivePath) { path = route.CurrentPath; progress = route.MapProgress; }
            return;
        }
        if (entry.Seat < 0) return;
        var game = GameManager.Instance;
        if (game == null || entry.Seat == game.ActiveSeat)
        {
            city = _cities.PlayerCurrentCity;
            var route = _cities.Player?.RouteController;
            if (route != null && route.HasActivePath) { path = route.CurrentPath; progress = route.MapProgress; }
            return;
        }
        var stored = game.StoredSeat(entry.Seat);
        if (stored == null || !stored.started) return;
        city = Resolve<City>(stored.city);
        path = Resolve<PathCellInitializer>(stored.playerRoute?.path);
        progress = PathController.ProgressOf(path, stored.playerRoute?.cell ?? -1);
    }

    private T Resolve<T>(string id) where T : Component
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (!_resolved.TryGetValue(id, out var value))
        {
            try { value = GameSaveService.Resolve<T>(id); }
            catch (System.IO.InvalidDataException) { value = null; }
            _resolved[id] = value;
        }
        return value as T;
    }

    internal void Refresh()
    {
        _occupied.Clear();
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.Trader != null && entry.Trader.IsEliminated)
            {
                entry.Marker.gameObject.SetActive(false);
                entry.Caption.text = $"{i + 1}. {entry.Name} (выбыл)";
                continue;
            }
            Locate(entry, out var city, out var path, out float progress);
            bool visible = city != null && _positions.ContainsKey(city);
            entry.Marker.gameObject.SetActive(visible);
            if (!visible) { entry.Caption.text = $"{i + 1}. {entry.Name}"; continue; }
            Vector2 origin;
            bool onRoad = path != null && path.FinishCity != null;
            if (onRoad)
                origin = _topology.PathPosition(path, progress, _mapSize);
            else
                origin = _positions[city] + CityOffset;
            Vector2 position = origin;
            // Устойчивый порядок: раздвигаем близкие фишки, не меняя их номера и цвета.
            for (int attempt = 0; attempt < 100; attempt++)
            {
                bool overlaps = false;
                foreach (var other in _occupied)
                    if (Vector2.Distance(position, other) < 29) { overlaps = true; break; }
                if (!overlaps) break;
                int slot = attempt + 1;
                int ring = (slot + 5) / 6;
                float angle = (slot - 1) % 6 * Mathf.PI / 3;
                position = origin + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (30 * ring);
                position.x = Mathf.Clamp(position.x, -_mapSize.x / 2 + 16, _mapSize.x / 2 - 16);
                position.y = Mathf.Clamp(position.y, -_mapSize.y / 2 + 16, _mapSize.y / 2 - 16);
            }
            _occupied.Add(position);
            entry.Marker.anchoredPosition = position;
            var destination = path != null ? path.FinishCity : null;
            entry.Caption.text = $"{i + 1}. {entry.Name}\n" +
                (destination != null ? $"{MapArtworkData.DisplayName(city)} → {MapArtworkData.DisplayName(destination)}" : MapArtworkData.DisplayName(city));
        }
    }
}
