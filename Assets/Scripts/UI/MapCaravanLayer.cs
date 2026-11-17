using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>Фишки участников и список имён. Читает движение, не изменяет его.</summary>
internal sealed class MapCaravanLayer
{
    private sealed class Entry
    {
        internal AITrader Trader;
        internal bool Player;
        internal RectTransform Marker;
        internal TextMeshProUGUI Caption;
        internal string Name;
    }

    private const float LegendRow = 42;
    // Фишка в городе стоит справа над значком, чтобы не закрывать его.
    private static readonly Vector2 CityOffset = new Vector2(32, 22);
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

    internal MapCaravanLayer(CityManager cities, AITurnManager ai,
        IReadOnlyDictionary<City, Vector2> positions, Transform layer, Transform legend,
        TMP_FontAsset font, MapTopology topology, Vector2 mapSize)
    {
        _cities = cities;
        _topology = topology;
        _mapSize = mapSize;
        _positions = positions;
        Add(null, true, "Вы", layer, legend, font);
        if (ai != null)
            foreach (var trader in ai.AiTraders)
                if (trader != null) Add(trader, false, trader.DisplayName, layer, legend, font);
    }

    private void Add(AITrader trader, bool player, string name, Transform layer, Transform legend,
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
        _entries.Add(new Entry { Trader = trader, Player = player, Name = name,
            Marker = marker.rectTransform, Caption = caption });
    }

    internal void Refresh()
    {
        _occupied.Clear();
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var city = entry.Player ? _cities.PlayerCurrentCity : entry.Trader != null ? entry.Trader.CurrentCity : null;
            var route = entry.Player ? _cities.Player?.RouteController : entry.Trader != null ? entry.Trader.GetComponent<PathController>() : null;
            bool visible = city != null && _positions.ContainsKey(city);
            entry.Marker.gameObject.SetActive(visible);
            if (!visible) { entry.Caption.text = $"{i + 1}. {entry.Name}"; continue; }
            Vector2 origin;
            bool onRoad = route != null && route.HasActivePath && route.CurrentPath.FinishCity != null;
            if (onRoad)
                origin = _topology.PathPosition(route.CurrentPath, route.MapProgress, _mapSize);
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
            var destination = route != null && route.HasActivePath ? route.CurrentPath.FinishCity : null;
            entry.Caption.text = $"{i + 1}. {entry.Name}\n" +
                (destination != null ? $"{MapArtworkData.DisplayName(city)} → {MapArtworkData.DisplayName(destination)}" : MapArtworkData.DisplayName(city));
        }
    }
}
