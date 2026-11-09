using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Картографическая миникарта реальных городов и дорог. Выбор города открывает сведения.</summary>
public class MapPanelUI : MonoBehaviour
{
    [Header("Панель")]
    [SerializeField] private GameObject mapPanel;
    [SerializeField] private Button closeButton;
    [Header("Оформление карты")]
    [SerializeField] private MapArtworkData _artwork;
    [Header("Системы")]
    [SerializeField] private CityManager cityManager;
    [SerializeField] private AITurnManager aiTurnManager;

    private readonly Dictionary<City, Vector2> _positions = new();
    private readonly Dictionary<City, CityMapMarker> _markers = new();
    private RectTransform _root, _map, _tokens, _legend;
    private TextMeshProUGUI _details, _connections;
    private TMP_FontAsset _font;
    private City _selected;
    private MapCaravanLayer _caravans;
    private MapTopology _topology;
    private MapCartographyGraphic _cartography;
    private Vector2 _lastSize;
    private bool _initialized;
    private static readonly Vector2 DesignSize = new Vector2(1640, 900);

    private void Awake()
    {
        if (closeButton != null) closeButton.onClick.AddListener(CloseMap);
    }

    private void Start()
    {
        if (mapPanel != null && !_initialized) mapPanel.SetActive(false);
    }

    private void OnDestroy()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(CloseMap);
    }

    public void OpenMap()
    {
        if (mapPanel == null || cityManager == null) return;
        if (_artwork == null) _artwork = Resources.Load<MapArtworkData>("WorldMapArtwork");
        UIAudioService.SetPanelActive(mapPanel, true);
        Canvas.ForceUpdateCanvases();
        if (!_initialized) BuildMap();
        Resize();
        RebuildCaravans();
        if (_selected == null) _selected = cityManager.PlayerCurrentCity;
        RefreshConnections();
        Refresh();
    }

    public void CloseMap()
    {
        UIAudioService.SetPanelActive(mapPanel, false);
    }

    private void Update()
    {
        if (!_initialized || !mapPanel.activeInHierarchy) return;
        Resize();
        Refresh();
    }

    private void Resize()
    {
        var size = ((RectTransform)mapPanel.transform).rect.size;
        if (size == _lastSize) return;
        _lastSize = size;
        _root.localScale = Vector3.one * Mathf.Max(.01f,
            Mathf.Min((size.x - 24) / DesignSize.x, (size.y - 24) / DesignSize.y));
    }

    private void BuildMap()
    {
        var sample = mapPanel.GetComponentInChildren<TMP_Text>(true);
        _font = sample != null ? sample.font : TMP_Settings.defaultFontAsset;
        // Старое содержимое панели остаётся в сцене, но не перекрывает новую схему.
        foreach (Transform child in mapPanel.transform)
            if (closeButton == null || (child != closeButton.transform && !closeButton.transform.IsChildOf(child)))
                child.gameObject.SetActive(false);

        _root = MapPanelWidgets.Rect("MapOverview", mapPanel.transform, Vector2.zero, DesignSize);
        var backdrop = MapPanelWidgets.Image("Backdrop", _root, Vector2.zero, DesignSize,
            new Color(.13f, .11f, .085f));
        backdrop.raycastTarget = true;
        MapPanelWidgets.Text("Title", _root, new Vector2(-630, 418), new Vector2(300, 40),
            "МИНИКАРТА ДОРОГ", 29, _font, TextAlignmentOptions.Left).color = new Color(.95f, .86f, .65f);
        MapPanelWidgets.Text("MapSymbols", _root, new Vector2(-125, 418), new Vector2(720, 34),
            "Круг — город   ·   Двойной круг — столица   ·   Пунктир — дорога", 18, _font)
            .color = new Color(.95f, .86f, .65f);

        _topology = MapTopology.Build(cityManager.AllCities);
        var mapSize = new Vector2(1260, 680);
        _map = MapPanelWidgets.Rect("CartographicMap", _root, new Vector2(-175, 40), mapSize);
        var background = MapPanelWidgets.Image("MapPaper", _map, Vector2.zero, mapSize,
            _artwork != null && _artwork.panelSprite != null ? Color.white : new Color(.86f, .77f, .59f),
            _artwork != null ? _artwork.panelSprite : null);
        background.raycastTarget = true;
        var drawing = MapPanelWidgets.Rect("CartographicSymbols", _map, Vector2.zero, mapSize);
        _cartography = drawing.gameObject.AddComponent<MapCartographyGraphic>();
        _cartography.Configure(_topology);
        MapPanelWidgets.Text("North", _map, new Vector2(-602, 324), new Vector2(22, 20), "С", 14, _font);

        foreach (var city in _topology.Cities)
            _positions[city] = _topology.CityPosition(city, mapSize);
        var labelBounds = new List<Rect>();
        foreach (var city in _topology.Cities)
        {
            Vector2 position = _positions[city];
            var area = MapPanelWidgets.Image("CityHitArea", _map, position,
                new Vector2(36, 36), Color.clear);
            var marker = area.gameObject.AddComponent<CityMapMarker>();
            marker.Initialize(city, area, SelectCity);
            _markers.Add(city, marker);
            var label = MapPanelWidgets.Text("CityName", _map, Vector2.zero,
                new Vector2(180, 46), MapArtworkData.DisplayName(city), 19, _font);
            var preferred = label.GetPreferredValues(label.text, 180, 0);
            var labelSize = new Vector2(Mathf.Clamp(preferred.x + 4, 70, 180), Mathf.Clamp(preferred.y + 4, 26, 50));
            label.rectTransform.sizeDelta = labelSize;
            label.rectTransform.anchoredPosition = PlaceLabel(position, labelSize, labelBounds, mapSize);
            label.enableAutoSizing = true;
            label.fontSizeMin = 16;
            label.fontSizeMax = 19;
        }

        var side = MapPanelWidgets.Image("CityInformation", _root, new Vector2(640, 0),
            new Vector2(330, 790), new Color(.92f, .84f, .67f), _artwork != null ? _artwork.panelSprite : null);
        _details = MapPanelWidgets.Text("CityDetails", side.transform, new Vector2(0, 222),
            new Vector2(285, 285), "", 22, _font, TextAlignmentOptions.TopLeft);
        _details.richText = true;
        _details.enableAutoSizing = true;
        _details.fontSizeMin = 18;
        _details.fontSizeMax = 22;
        MapPanelWidgets.Text("CaravansTitle", side.transform, new Vector2(0, 47),
            new Vector2(285, 35), "КАРАВАНЫ", 23, _font, TextAlignmentOptions.Left);
        _legend = MapPanelWidgets.Rect("CaravanLegend", side.transform, new Vector2(0, -3), Vector2.zero);
        _tokens = MapPanelWidgets.Rect("Caravans", _map, Vector2.zero, mapSize);
        BuildProvinceLegend();
        _connections = MapPanelWidgets.Text("CityConnections", _root, new Vector2(-175, -375),
            new Vector2(1230, 45), "", 19, _font);
        _connections.color = new Color(.95f, .86f, .65f);
        MapPanelWidgets.Text("Hint", _root, new Vector2(-175, -410), new Vector2(1230, 30),
            "Выберите знак города для сведений и расстояний. Ромбы с номерами — караваны.", 19, _font)
            .color = new Color(.95f, .86f, .65f);
        if (closeButton != null) closeButton.transform.SetAsLastSibling();
        _initialized = true;
    }

    private void BuildProvinceLegend()
    {
        string[] names = { "Речная", "Пустынная", "Горная", "Прибрежная", "Столица" };
        for (int i = 0; i < names.Length; i++)
        {
            Vector2 position = new Vector2(-750 + i * 240, -335);
            MapPanelWidgets.Image("ProvinceColor", _root, position, new Vector2(18,18),
                MapCartographyGraphic.ProvinceColor(names[i]), _artwork != null ? _artwork.markerSprite : null);
            var label = MapPanelWidgets.Text("ProvinceName", _root, position + new Vector2(112, 0),
                new Vector2(190,30), names[i], 21, _font, TextAlignmentOptions.Left);
            label.color = new Color(.95f, .86f, .65f);
        }
    }

    private Vector2 PlaceLabel(Vector2 city, Vector2 size, List<Rect> occupied, Vector2 mapSize)
    {
        float x = size.x * .5f + 20, y = size.y * .5f + 18;
        var offsets = new[] { new Vector2(0, -y), new Vector2(0, y), new Vector2(x, 0), new Vector2(-x, 0),
            new Vector2(x * .8f, -y), new Vector2(-x * .8f, -y), new Vector2(x * .8f, y), new Vector2(-x * .8f, y) };
        Rect best = default;
        float bestScore = float.MaxValue;
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector2 position = city + offsets[i];
            position.x = Mathf.Clamp(position.x, -mapSize.x / 2 + size.x / 2 + 28, mapSize.x / 2 - size.x / 2 - 28);
            position.y = Mathf.Clamp(position.y, -mapSize.y / 2 + size.y / 2 + 28, mapSize.y / 2 - size.y / 2 - 28);
            var bounds = new Rect(position - size / 2, size);
            float score = i;
            foreach (var other in occupied)
                if (bounds.Overlaps(other)) score += 1000;
            foreach (var point in _positions.Values)
            {
                var symbol = new Rect(point - Vector2.one * 17, Vector2.one * 34);
                if (bounds.Overlaps(symbol)) score += 2000;
            }
            if (score < bestScore) { best = bounds; bestScore = score; }
        }
        occupied.Add(best);
        return best.center;
    }

    private void RebuildCaravans()
    {
        ClearChildren(_tokens);
        ClearChildren(_legend);
        _caravans = new MapCaravanLayer(cityManager, aiTurnManager, _positions,
            _tokens, _legend, _font, _topology, _map.sizeDelta);
    }

    private static void ClearChildren(Transform parent)
    {
        foreach (Transform child in parent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    private void SelectCity(City city)
    {
        _selected = city;
        RefreshConnections();
        Refresh();
    }

    private void RefreshConnections()
    {
        if (_connections == null) return;
        var text = new StringBuilder();
        if (_selected != null && _selected.Paths != null)
        {
            var seen = new HashSet<City>();
            foreach (var path in _selected.Paths)
            {
                if (path == null || path.FinishCity == null || !seen.Add(path.FinishCity)) continue;
                if (text.Length > 0) text.Append("   |   ");
                text.Append(MapArtworkData.DisplayName(path.FinishCity)).Append(": ")
                    .Append(path.CellCount).Append(" х.");
            }
        }
        _connections.text = text.Length > 0 ? "Дороги из города — " + text : "";
    }

    public static string CityDetails(City city, bool visited)
    {
        if (city == null) return "Выберите город";
        var data = city.Data;
        var text = new StringBuilder().Append("<b>").Append(MapArtworkData.DisplayName(city))
            .Append("</b>\n").Append(data != null ? data.province : "");
        if (!visited || data == null) return text.ToString();
        if (!string.IsNullOrWhiteSpace(data.specialization))
            text.Append("\n\n<size=18>СПЕЦИАЛИЗАЦИЯ</size>\n").Append(data.specialization);
        if (!string.IsNullOrWhiteSpace(data.permanentHighDemand))
            text.Append("\n\n<size=18>ВЫСОКИЙ СПРОС</size>\n").Append(data.permanentHighDemand);
        return text.ToString();
    }

    private void Refresh()
    {
        if (_details == null) return;
        string text = CityDetails(_selected, cityManager.HasVisited(_selected));
        if (_details.text != text) _details.text = text;
        foreach (var pair in _markers) pair.Value.ShowState(cityManager.HasVisited(pair.Key), pair.Key == _selected);
        var route = cityManager.Player != null ? cityManager.Player.RouteController : null;
        _cartography?.ShowState(_selected, route != null ? route.CurrentPath : null, cityManager);
        _caravans?.Refresh();
    }
}
