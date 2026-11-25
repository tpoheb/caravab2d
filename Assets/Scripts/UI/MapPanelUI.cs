using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Миникарта: рисунок мира в рамке окна, значки городов на их местах настольной доски,
/// дороги по реальным клеткам и сведения о выбранном городе справа. Выбор города не запускает движение.
/// </summary>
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

    // Разметка совпадает с рамкой Citypanel.png на панели 1717×928: начало координат в центре панели.
    private static readonly Vector2 DesignSize = new Vector2(1717, 928);
    private const float MapLeft = -758, MapTop = 250, MapWidth = 1110, MapMaxHeight = 612;
    private const float ColumnLeft = 382, ColumnTop = 239;
    private const float TownWidth = 40, CapitalScale = 1.25f, TownPivotY = .4f;
    private const float LabelFontSize = 17, ChipSize = 14;
    private static readonly Vector2 TitlePosition = new Vector2(0, 364);
    private static readonly Vector2 LegendStart = new Vector2(-608, 272);
    // Кнопка закрытия стоит в правом верхнем углу деревянной рамки.
    private static readonly Vector2 CloseOffset = new Vector2(-102, -97);
    private static readonly Vector2 CloseSize = new Vector2(58, 55);
    private static readonly Color LabelHalo = new Color(.98f, .93f, .8f, .95f);
    private static readonly string[] Provinces = { "Речная", "Пустынная", "Горная", "Прибрежная", "Столичная" };

    private readonly Dictionary<City, Vector2> _positions = new();
    private readonly Dictionary<City, MapProvinceChip> _chips = new();
    private RectTransform _root, _map, _tokens, _legend;
    private TextMeshProUGUI _details, _roads;
    private TMP_FontAsset _font;
    private Material _labelMaterial;
    private City _selected;
    private MapCaravanLayer _caravans;
    private MapTopology _topology;
    private MapCartographyGraphic _cartography;
    private Vector2 _lastSize;
    private bool _initialized;
#if UNITY_EDITOR
    private int _artworkRevision;
#endif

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
        if (_labelMaterial != null) Destroy(_labelMaterial);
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
        RefreshRoads();
        Refresh();
    }

    public void CloseMap()
    {
        UIAudioService.SetPanelActive(mapPanel, false);
    }

    private void Update()
    {
        if (!_initialized || !mapPanel.activeInHierarchy) return;
#if UNITY_EDITOR
        // Правка WorldMapArtwork в Inspector во время игры (например, поправок городов) видна сразу.
        if (_artwork != null && _artwork.Revision != _artworkRevision) RebuildMapArea();
#endif
        Resize();
        Refresh();
    }

    /// <summary>Пересоздаёт рисунок со значками, подписями и караванами; рамка и правая колонка остаются.</summary>
    private void RebuildMapArea()
    {
        int index = _map.GetSiblingIndex();
        _map.gameObject.SetActive(false);
        Destroy(_map.gameObject);
        _positions.Clear();
        _chips.Clear();
        BuildMapArea();
        _map.SetSiblingIndex(index);
        RebuildCaravans();
    }

    private void Resize()
    {
        var size = ((RectTransform)mapPanel.transform).rect.size;
        if (size == _lastSize) return;
        _lastSize = size;
        _root.localScale = Vector3.one * Mathf.Max(.01f, Mathf.Min(size.x / DesignSize.x, size.y / DesignSize.y));
    }

    private void BuildMap()
    {
        var sample = mapPanel.GetComponentInChildren<TMP_Text>(true);
        _font = sample != null ? sample.font : TMP_Settings.defaultFontAsset;
        // Старое содержимое панели остаётся в сцене, но не перекрывает новую карту.
        foreach (Transform child in mapPanel.transform)
            if (closeButton == null || (child != closeButton.transform && !closeButton.transform.IsChildOf(child)))
                child.gameObject.SetActive(false);

        _root = MapPanelWidgets.Rect("MapOverview", mapPanel.transform, Vector2.zero, DesignSize);
        // Прозрачный слой не пропускает клики сквозь окно; рамку рисует собственный Image панели.
        MapPanelWidgets.Image("InputBlocker", _root, Vector2.zero, DesignSize, Color.clear).raycastTarget = true;
        var title = MapPanelWidgets.Text("Title", _root, TitlePosition, new Vector2(420, 56), "КАРТА ДОРОГ", 30, _font);
        title.fontStyle = FontStyles.Bold;
        CreateLabelMaterial();
        BuildMapArea();
        BuildProvinceLegend();
        BuildColumn();
        StyleCloseButton();
#if UNITY_EDITOR
        // Только в Editor: перетаскивание города правой кнопкой записывает поправку в WorldMapArtwork.
        if (_artwork != null) _root.gameObject.AddComponent<MapCityDragEditor>().Initialize(this, _artwork);
#endif
        _initialized = true;
    }

#if UNITY_EDITOR
    /// <summary>Размер рисунка в единицах разметки окна; не меняется при перестройке.</summary>
    internal Vector2 MapAreaSize => _map != null ? _map.sizeDelta : Vector2.zero;

    /// <summary>Положение значка города на рисунке с учётом текущей поправки.</summary>
    internal bool TryGetCityPosition(City city, out Vector2 position)
    {
        position = default;
        return city != null && _positions.TryGetValue(city, out position);
    }
#endif

    private void BuildMapArea()
    {
        float aspect = _artwork != null ? _artwork.Aspect : 16f / 9f;
        var mapSize = new Vector2(MapWidth, MapWidth / aspect);
        if (mapSize.y > MapMaxHeight) mapSize = new Vector2(MapMaxHeight * aspect, MapMaxHeight);
        _map = MapPanelWidgets.Rect("CartographicMap", _root,
            new Vector2(MapLeft + mapSize.x / 2, MapTop - mapSize.y / 2), mapSize);
        var picture = _artwork != null ? _artwork.background : null;
        MapPanelWidgets.Image("MapPicture", _map, Vector2.zero, mapSize,
            picture != null ? Color.white : new Color(.86f, .77f, .59f), picture);

#if UNITY_EDITOR
        if (_artwork != null) _artworkRevision = _artwork.Revision;
#endif
        // Поправки WorldMapArtwork сдвигают значки только на миникарте; доска и клетки не меняются.
        _topology = MapTopology.Build(cityManager.AllCities, _artwork != null ? _artwork.worldArea : default,
            _artwork != null ? _artwork.BoardOffsets(cityManager.AllCities) : null);
        var town = _artwork != null ? _artwork.citySprite : null;
        var townSize = town != null
            ? new Vector2(TownWidth, TownWidth * town.rect.height / Mathf.Max(1, town.rect.width))
            : new Vector2(34, 34);
        var drawing = MapPanelWidgets.Rect("CartographicSymbols", _map, Vector2.zero, mapSize);
        _cartography = drawing.gameObject.AddComponent<MapCartographyGraphic>();
        _cartography.Configure(_topology, town == null, town != null ? townSize.x * .42f : 0);

        var towns = MapPanelWidgets.Rect("Towns", _map, Vector2.zero, mapSize);
        var labels = MapPanelWidgets.Rect("CityLabels", _map, Vector2.zero, mapSize);
        var icons = new List<Rect>();
        foreach (var city in _topology.Cities)
        {
            Vector2 position = _topology.CityPosition(city, mapSize);
            _positions[city] = position;
            Vector2 size = city.IsCapital && town != null ? townSize * CapitalScale : townSize;
            float pivot = town != null ? TownPivotY : .5f;
            icons.Add(new Rect(position - new Vector2(size.x * .5f, size.y * pivot), size));
            if (town == null) continue;
            var icon = MapPanelWidgets.Image("Town", towns, position, size, Color.white, town);
            icon.preserveAspect = true;
            icon.rectTransform.pivot = new Vector2(.5f, TownPivotY);
            icon.rectTransform.anchoredPosition = position;
        }
        var occupied = new List<Rect>();
        for (int i = 0; i < _topology.Cities.Count; i++)
        {
            var city = _topology.Cities[i];
            var hit = MapPanelWidgets.Image("CityHitArea", towns, icons[i].center, icons[i].size + new Vector2(12, 8), Color.clear);
            hit.gameObject.AddComponent<CityMapMarker>().Initialize(city, hit, SelectCity);
            BuildLabel(city, labels, icons[i], icons, occupied, mapSize);
        }
        _tokens = MapPanelWidgets.Rect("Caravans", _map, Vector2.zero, mapSize);
    }

    private void BuildLabel(City city, RectTransform parent, Rect icon, List<Rect> icons,
        List<Rect> occupied, Vector2 mapSize)
    {
        var label = MapPanelWidgets.Image("CityLabel", parent, Vector2.zero, Vector2.zero, Color.clear);
        var text = MapPanelWidgets.Text("CityName", label.transform, Vector2.zero, Vector2.zero,
            MapArtworkData.DisplayName(city), LabelFontSize, _font, TextAlignmentOptions.Left);
        text.fontStyle = FontStyles.Bold;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        if (_labelMaterial != null) text.fontSharedMaterial = _labelMaterial;
        var preferred = text.GetPreferredValues(text.text, 260, 0);
        var size = new Vector2(Mathf.Ceil(preferred.x) + ChipSize + 8, Mathf.Max(ChipSize, Mathf.Ceil(preferred.y)));
        label.rectTransform.sizeDelta = size;
        label.rectTransform.anchoredPosition = PlaceLabel(icon, size, icons, occupied, mapSize);
        text.rectTransform.sizeDelta = new Vector2(size.x - ChipSize - 6, size.y);
        text.rectTransform.anchoredPosition = new Vector2((ChipSize + 6) * .5f, 0);
        var chip = MapPanelWidgets.Rect("ProvinceChip", label.transform,
            new Vector2(-size.x / 2 + ChipSize / 2, 0), Vector2.one * ChipSize).gameObject.AddComponent<MapProvinceChip>();
        _chips[city] = chip;
        // Подпись тоже выбирает город: по ней попасть проще, чем по маленькому значку.
        label.gameObject.AddComponent<CityMapMarker>().Initialize(city, label, SelectCity);
    }

    /// <summary>Под значком, над ним, сбоку или по диагонали — первое место без наложений.</summary>
    private static Vector2 PlaceLabel(Rect icon, Vector2 size, List<Rect> icons, List<Rect> occupied, Vector2 mapSize)
    {
        float below = icon.yMin - size.y / 2 - 1, above = icon.yMax + size.y / 2 + 1;
        float right = icon.xMax + size.x / 2 + 2, left = icon.xMin - size.x / 2 - 2;
        var candidates = new[] {
            new Vector2(icon.center.x, below), new Vector2(icon.center.x, above),
            new Vector2(right, icon.center.y), new Vector2(left, icon.center.y),
            new Vector2(right - size.x * .3f, below), new Vector2(left + size.x * .3f, below),
            new Vector2(right - size.x * .3f, above), new Vector2(left + size.x * .3f, above) };
        Rect best = default;
        float bestScore = float.MaxValue;
        for (int i = 0; i < candidates.Length; i++)
        {
            Vector2 position = candidates[i];
            position.x = Mathf.Clamp(position.x, -mapSize.x / 2 + size.x / 2 + 6, mapSize.x / 2 - size.x / 2 - 6);
            position.y = Mathf.Clamp(position.y, -mapSize.y / 2 + size.y / 2 + 6, mapSize.y / 2 - size.y / 2 - 6);
            var bounds = new Rect(position - size / 2, size);
            float score = i;
            foreach (var other in occupied)
                if (bounds.Overlaps(other)) score += 1000;
            foreach (var other in icons)
                if (bounds.Overlaps(other)) score += 2000;
            if (score < bestScore) { best = bounds; bestScore = score; }
        }
        occupied.Add(best);
        return best.center;
    }

    private void CreateLabelMaterial()
    {
        if (_font == null || _font.material == null) return;
        // Светлая подложка вокруг букв делает названия читаемыми на пёстром рисунке.
        _labelMaterial = new Material(_font.material) { name = "MapCityLabel" };
        _labelMaterial.EnableKeyword(ShaderUtilities.Keyword_Underlay);
        _labelMaterial.SetColor(ShaderUtilities.ID_UnderlayColor, LabelHalo);
        _labelMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0);
        _labelMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, 0);
        _labelMaterial.SetFloat(ShaderUtilities.ID_UnderlayDilate, .9f);
        _labelMaterial.SetFloat(ShaderUtilities.ID_UnderlaySoftness, .3f);
    }

    private void BuildProvinceLegend()
    {
        float x = LegendStart.x;
        foreach (var name in Provinces)
        {
            var chip = MapPanelWidgets.Rect("ProvinceColor", _root, new Vector2(x, LegendStart.y),
                Vector2.one * ChipSize).gameObject.AddComponent<MapProvinceChip>();
            chip.Show(MapCartographyGraphic.ProvinceColor(name), true);
            var label = MapPanelWidgets.Text("ProvinceName", _root, Vector2.zero, new Vector2(200, 28),
                name, 18, _font, TextAlignmentOptions.Left);
            float width = Mathf.Ceil(label.GetPreferredValues(name, 200, 0).x);
            label.rectTransform.sizeDelta = new Vector2(width + 4, 28);
            label.rectTransform.anchoredPosition = new Vector2(x + ChipSize / 2 + 6 + (width + 4) / 2, LegendStart.y);
            x += ChipSize + 6 + width + 36;
        }
    }

    private void BuildColumn()
    {
        float centerX = ColumnLeft + MapPanelWidgets.ColumnWidth / 2;
        _details = ColumnText("CityDetails", ColumnTop, 180, 24);
        _details.enableAutoSizing = true;
        _details.fontSizeMin = 16;
        _details.fontSizeMax = 24;
        _roads = ColumnText("CityRoads", ColumnTop - 187, 130, 18);
        var caravans = ColumnText("CaravansTitle", ColumnTop - 324, 24, 15);
        caravans.text = "<b>КАРАВАНЫ</b>";
        _legend = MapPanelWidgets.Rect("CaravanLegend", _root, new Vector2(centerX, ColumnTop - 368), Vector2.zero);
    }

    private TextMeshProUGUI ColumnText(string name, float top, float height, float fontSize)
    {
        var text = MapPanelWidgets.Text(name, _root,
            new Vector2(ColumnLeft + MapPanelWidgets.ColumnWidth / 2, top - height / 2),
            new Vector2(MapPanelWidgets.ColumnWidth, height), "", fontSize, _font, TextAlignmentOptions.TopLeft);
        text.richText = true;
        return text;
    }

    /// <summary>Прежняя кнопка сцены становится квадратной кнопкой с крестиком в углу рамки.</summary>
    private void StyleCloseButton()
    {
        if (closeButton == null) return;
        var rect = (RectTransform)closeButton.transform;
        rect.anchorMin = rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = CloseOffset;
        rect.sizeDelta = CloseSize;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        var sprite = _artwork != null ? _artwork.closeSprite : null;
        if (sprite == null || !(closeButton.targetGraphic is Image image)) return;
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.color = Color.white;
        foreach (var text in closeButton.GetComponentsInChildren<TMP_Text>(true))
            text.gameObject.SetActive(false);
        foreach (var text in closeButton.GetComponentsInChildren<Text>(true))
            text.gameObject.SetActive(false);
        closeButton.transform.SetAsLastSibling();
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
        RefreshRoads();
        Refresh();
    }

    private void RefreshRoads()
    {
        if (_roads == null) return;
        var text = new StringBuilder();
        if (_selected != null && _selected.Paths != null)
        {
            var seen = new HashSet<City>();
            foreach (var path in _selected.Paths)
            {
                if (path == null || path.FinishCity == null || !seen.Add(path.FinishCity)) continue;
                text.Append('\n').Append(MapArtworkData.DisplayName(path.FinishCity)).Append(" — ")
                    .Append(path.CellCount).Append(' ').Append(StepsWord(path.CellCount));
            }
        }
        _roads.text = text.Length > 0 ? "<size=15><b>ДОРОГИ</b></size>" + text : "";
    }

    /// <summary>Склонение слова «ход» после числа: 1 ход, 3 хода, 5 ходов.</summary>
    public static string StepsWord(int count)
    {
        int value = Mathf.Abs(count) % 100;
        if (value >= 11 && value <= 14) return "ходов";
        switch (value % 10)
        {
            case 1: return "ход";
            case 2: case 3: case 4: return "хода";
            default: return "ходов";
        }
    }

    public static string CityDetails(City city, bool visited)
    {
        if (city == null) return "Выберите город";
        var data = city.Data;
        var text = new StringBuilder().Append("<b>").Append(MapArtworkData.DisplayName(city))
            .Append("</b>\n<size=18>").Append(data != null ? data.province : "").Append("</size>");
        if (!visited || data == null) return text.ToString();
        if (!string.IsNullOrWhiteSpace(data.specialization))
            text.Append("\n\n<size=15><b>СПЕЦИАЛИЗАЦИЯ</b></size>\n<size=18>").Append(data.specialization).Append("</size>");
        if (!string.IsNullOrWhiteSpace(data.permanentHighDemand))
            text.Append("\n\n<size=15><b>ВЫСОКИЙ СПРОС</b></size>\n<size=18>").Append(data.permanentHighDemand).Append("</size>");
        return text.ToString();
    }

    private void Refresh()
    {
        if (_details == null) return;
        string text = CityDetails(_selected, cityManager.HasVisited(_selected));
        if (_details.text != text) _details.text = text;
        foreach (var pair in _chips)
            pair.Value.Show(MapCartographyGraphic.ProvinceColor(pair.Key.Data != null ? pair.Key.Data.province : null),
                cityManager.HasVisited(pair.Key));
        var route = cityManager.Player != null ? cityManager.Player.RouteController : null;
        _cartography?.ShowState(_selected, route != null ? route.CurrentPath : null, cityManager);
        _caravans?.Refresh();
    }
}
