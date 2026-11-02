using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Информационная карта поверх иллюстрации. Выбор города не меняет маршрут.</summary>
public class MapPanelUI : MonoBehaviour
{
    [Header("Панель")]
    [SerializeField] private GameObject mapPanel;
    [SerializeField] private Button closeButton;
    [Header("Разметка рисунка")]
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
        if (_artwork == null)
        {
            Debug.LogError("[MapPanelUI] Не назначена разметка карты.");
            return;
        }
        mapPanel.SetActive(true);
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
        if (mapPanel != null) mapPanel.SetActive(false);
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
        // Старые миниатюры остаются в сцене для обратимости, но не перекрывают рисунок.
        foreach (Transform child in mapPanel.transform)
            if (closeButton == null || (child != closeButton.transform && !closeButton.transform.IsChildOf(child)))
                child.gameObject.SetActive(false);

        _root = MapPanelWidgets.Rect("MapOverview", mapPanel.transform, Vector2.zero, DesignSize);
        var backdrop = MapPanelWidgets.Image("Backdrop", _root, Vector2.zero, DesignSize,
            new Color(.13f, .11f, .085f));
        backdrop.raycastTarget = true;
        MapPanelWidgets.Text("Title", _root, new Vector2(-630, 418), new Vector2(300, 40),
            "КАРТА ДОРОГ", 29, _font, TextAlignmentOptions.Left).color = new Color(.95f, .86f, .65f);

        float width = 1260;
        var mapSize = new Vector2(width, width * _artwork.artworkSize.y / _artwork.artworkSize.x);
        _map = MapPanelWidgets.Rect("MapImage", _root, new Vector2(-175, 40), mapSize);
        var background = _map.gameObject.AddComponent<Image>();
        background.sprite = _artwork.background;
        background.color = _artwork.background != null ? Color.white : new Color(.86f, .77f, .59f);
        background.raycastTarget = true;
        background.preserveAspect = true;
        if (_artwork.background == null)
        {
            Debug.LogWarning("[MapPanelUI] Фон карты отсутствует; временно показана схема. " +
                "Импортируйте Assets/Resurses/WorldMapOverview.png.");
            BuildFallbackRoads();
        }

        foreach (var city in cityManager.AllCities)
        {
            if (city == null) continue;
            var point = _artwork.FindCity(city.SourceData);
            if (point == null)
            {
                Debug.LogError($"[MapPanelUI] Нет координат города {city.CityName}.");
                continue;
            }
            Vector2 position = MapArtworkData.ToLocal(point.position, mapSize);
            _positions[city] = position;
            var area = MapPanelWidgets.Image("CityHitArea", _map, position,
                Vector2.Scale(point.hitSize, mapSize), Color.clear);
            var marker = area.gameObject.AddComponent<CityMapMarker>();
            marker.Initialize(city, area, SelectCity);
            _markers.Add(city, marker);
            if (_artwork.background == null)
            {
                var name = MapPanelWidgets.Text("FallbackName", area.transform, Vector2.zero,
                    new Vector2(120, 45), MapArtworkData.DisplayName(city), 16, _font);
                name.enableAutoSizing = true;
                name.fontSizeMin = 11;
                name.fontSizeMax = 16;
            }
        }

        var side = MapPanelWidgets.Image("CityInformation", _root, new Vector2(640, 0),
            new Vector2(330, 790), new Color(.92f, .84f, .67f), _artwork.panelSprite);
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
            "Выберите город, чтобы посмотреть сведения", 21, _font).color = new Color(.95f, .86f, .65f);
        if (closeButton != null) closeButton.transform.SetAsLastSibling();
        _initialized = true;
    }

    private void BuildProvinceLegend()
    {
        string[] names = { "Речная", "Пустынная", "Горная", "Прибрежная", "Столица" };
        Color[] colors = { new Color(.16f,.65f,.28f), new Color(.9f,.63f,.15f),
            new Color(.75f,.2f,.26f), new Color(.1f,.72f,.8f), new Color(.65f,.35f,.85f) };
        for (int i = 0; i < names.Length; i++)
        {
            Vector2 position = new Vector2(-750 + i * 240, -335);
            MapPanelWidgets.Image("ProvinceColor", _root, position, new Vector2(18,18), colors[i], _artwork.markerSprite);
            var label = MapPanelWidgets.Text("ProvinceName", _root, position + new Vector2(112, 0),
                new Vector2(190,30), names[i], 21, _font, TextAlignmentOptions.Left);
            label.color = new Color(.95f, .86f, .65f);
        }
    }

    private void BuildFallbackRoads()
    {
        // Только резерв при отсутствии файла: готовый рисунок уже содержит дороги и названия.
        foreach (var road in _artwork.roads)
            for (int i = 1; i < road.points.Length; i++)
            {
                var a = MapArtworkData.ToLocal(road.points[i - 1], _map.sizeDelta);
                var b = MapArtworkData.ToLocal(road.points[i], _map.sizeDelta);
                var delta = b - a;
                var line = MapPanelWidgets.Image("FallbackRoad", _map, (a + b) / 2,
                    new Vector2(delta.magnitude, 2), new Color(.4f,.3f,.2f,.6f));
                line.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            }
    }

    private void RebuildCaravans()
    {
        ClearChildren(_tokens);
        ClearChildren(_legend);
        _caravans = new MapCaravanLayer(cityManager, aiTurnManager, _positions,
            _tokens, _legend, _font, _artwork.markerSprite, _artwork, _map.sizeDelta);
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
        _caravans?.Refresh();
    }
}
