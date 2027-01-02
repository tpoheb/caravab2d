using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using System;

public class CityPanel : MonoBehaviour
{
    public static event Action<PathCellInitializer> OnPathSelectedEvent;

    [Header("UI Настройки")]
    [SerializeField] private GameObject pathButtonPrefab;
    [SerializeField] private Transform pathButtonsContainer;
    [SerializeField] private TMP_Text _pathHeading;
    private TMP_Text _queueNotice;
    [SerializeField] private Button hireTeamButton;
    [SerializeField] private Button buyGoodsButton;
    [SerializeField] private Button guildButton;
    [Tooltip("Кнопка руки. Если не назначена, используется дочерний объект HandCard.")]
    [SerializeField] private Button _handCardButton;
    [SerializeField] private TMP_Text cityNameText;
    [SerializeField] private TMP_Text cityInfoText;
    [SerializeField] private TMP_Text cityRumorsText;

    [Header("Системы")]
    [SerializeField] private TeamSystem teamSystem;
    [SerializeField] private HirePanelUI hirePanelUI;
    [SerializeField] private GuildSystem guildSystem;
    [SerializeField] private GuildPanelUI guildPanelUI;

    private City _currentCity;
    private readonly List<Button> _pathButtons = new List<Button>();

    private void Awake()
    {
        ValidateReferences();
        SetupHandCardButton();
    }

    private void OnDestroy()
    {
        if (_handCardButton != null)
            _handCardButton.onClick.RemoveListener(OnHandCardClicked);
    }

    public void OpenPanel(City city)
    {
        if (city == null) return;
        if (gameObject.activeSelf && _currentCity == city) return;

        _currentCity = city;
        BuildPathButtons();
        SetupActionButtons();
        UpdateCityNameUI(city.CityName);
        UpdateCityInfoUI(city);

        gameObject.SetActive(true);
        GameLog.Info($"[CityPanel] Открыта для: {_currentCity.CityName}");
    }

    private void UpdateCityNameUI(string cityName)
    {
        if (cityNameText != null)
            cityNameText.text = cityName ?? "Неизвестный город";
    }

    private void UpdateCityInfoUI(City city)
    {
        if (cityInfoText != null)
        {
            string info = city.Info;
            cityInfoText.text = string.IsNullOrWhiteSpace(info)
                ? "Информация о городе отсутствует."
                : info;
        }

        if (cityRumorsText != null)
        {
            var rumors = city.Rumors;
            if (rumors == null || rumors.Count == 0)
            {
                cityRumorsText.text = "Слухи отсутствуют.";
            }
            else
            {
                var builder = new System.Text.StringBuilder();
                for (int i = 0; i < rumors.Count; i++)
                {
                    if (i > 0) builder.AppendLine();
                    builder.Append("• ").Append(rumors[i]);
                }
                cityRumorsText.text = builder.ToString();
            }
        }
    }

    private void UpdateQueueNotice(GameManager game)
    {
        if (_pathHeading == null) return;
        bool waiting = game != null && game.WaitingForCity;
        _pathHeading.gameObject.SetActive(!waiting);
        if (!waiting)
        {
            if (_queueNotice != null) _queueNotice.gameObject.SetActive(false);
            return;
        }
        if (_queueNotice == null)
        {
            _queueNotice = Instantiate(_pathHeading, _pathHeading.transform.parent);
            _queueNotice.name = "CityQueueNotice";
            _queueNotice.raycastTarget = false;
            _queueNotice.rectTransform.anchoredPosition = new Vector2(0f, 90f);
            _queueNotice.rectTransform.sizeDelta = new Vector2(530f, 400f);
            _queueNotice.color = new Color32(59, 30, 12, 255);
        }
        int position = game.CityVisitTurn - game.TurnNumber + 1;
        _queueNotice.text = $"<size=155%><b>Очередь в городе</b></size>\n\n" +
            $"Круг {game.TurnNumber}     Инициатива {game.Initiative}     Место в очереди {position}\n\n" +
            $"<size=120%>Торговля, наём и выезд\nоткроются в круге <b>{game.CityVisitTurn}</b>.</size>\n\n" +
            "Сначала проходят те, кто уже ждал.\nПри одновременном прибытии решает\nинициатива, при равенстве — порядок хода.";
        _queueNotice.gameObject.SetActive(true);
    }

    private void BuildPathButtons()
    {
        ClearPathButtons();

        var game = GameManager.Instance;
        UpdateQueueNotice(game);
        if (game != null && game.WaitingForCity)
        {
            var wait = CreatePathButton("Завершить ход");
            wait.name = "WaitInCityButton";
            wait.onClick.AddListener(() => PlayerCommands.WaitInCity(game));
            return;
        }

        if (_currentCity.Paths == null || _currentCity.Paths.Count == 0) return;

        foreach (PathCellInitializer path in _currentCity.Paths)
        {
            if (path == null || path.FinishCity == null) continue;

            var button = CreatePathButton($"Путь к {path.FinishCity.CityName}");
            button.onClick.AddListener(() => OnPathButtonClicked(path));
        }
    }

    private Button CreatePathButton(string label)
    {
        var obj = Instantiate(pathButtonPrefab, pathButtonsContainer);
        UIButtonSound.AttachHierarchy(obj);
        var button = obj.GetComponent<Button>();
        var text = button.GetComponentInChildren<TMP_Text>();
        if (text != null) text.text = label;
        _pathButtons.Add(button);
        return button;
    }

    private void OnPathButtonClicked(PathCellInitializer path)
    {
        if (path == null) return;

        if (GameManager.Instance == null)
        {
            Debug.LogError("[CityPanel] GameManager.Instance не найден!");
            return;
        }
        PlayerCommands.SelectPath(this, path);
    }

    /// <summary>Выход из города по команде игрока; в сетевой партии выполняется на всех компьютерах.</summary>
    public void ApplyPathSelection(PathCellInitializer path)
    {
        if (path == null || GameManager.Instance == null) return;
        // Отклонённый выбор (пауза, другая фаза) оставляет панель открытой: иначе игрок застрянет в городе.
        if (!GameManager.Instance.TrySelectPath(path)) return;

        OnPathSelectedEvent?.Invoke(path);
        ClosePanel();
    }

    private void SetupActionButtons()
    {
        SetupHandCardButton();
        bool available = GameManager.Instance == null || !GameManager.Instance.WaitingForCity;
        hireTeamButton.gameObject.SetActive(available);
        buyGoodsButton.gameObject.SetActive(available);
        if (_handCardButton != null) _handCardButton.gameObject.SetActive(available);
        hireTeamButton.onClick.RemoveAllListeners();
        buyGoodsButton.onClick.RemoveAllListeners();

        hireTeamButton.onClick.AddListener(OnHireTeamClicked);
        buyGoodsButton.onClick.AddListener(OnBuyGoodsClicked);

        // Кнопка гильдии — только в столице
        if (guildButton != null)
        {
            guildButton.onClick.RemoveAllListeners();
            bool isCapital = available && _currentCity != null && _currentCity.IsCapital;
            guildButton.gameObject.SetActive(isCapital);
            if (isCapital)
                guildButton.onClick.AddListener(OnGuildClicked);
        }
    }

    private void SetupHandCardButton()
    {
        if (_handCardButton == null)
        {
            // Ищем также среди неактивных объектов скрытой панели города.
            foreach (var child in GetComponentsInChildren<Transform>(true))
            {
                if (child.name != "HandCard") continue;
                _handCardButton = child.GetComponent<Button>();
                if (_handCardButton == null)
                    _handCardButton = child.gameObject.AddComponent<Button>();
                break;
            }
        }
        if (_handCardButton == null) return;

        var graphic = _handCardButton.GetComponent<Graphic>();
        if (graphic != null)
        {
            graphic.raycastTarget = true;
            if (_handCardButton.targetGraphic == null)
                _handCardButton.targetGraphic = graphic;
        }
        // Повторное открытие города не должно добавлять второй обработчик.
        _handCardButton.onClick.RemoveListener(OnHandCardClicked);
        _handCardButton.onClick.AddListener(OnHandCardClicked);
        UIButtonSound.Attach(_handCardButton);
    }

    private void OnHandCardClicked()
    {
        if (_currentCity == null) return;
        HandManager.Instance?.ToggleCityHand();
    }

    private void OnHireTeamClicked()
    {
        if (teamSystem == null || hirePanelUI == null)
        {
            Debug.LogError("[CityPanel] TeamSystem или HirePanelUI не назначены в Inspector!", this);
            return;
        }

        hirePanelUI.OpenPanel(_currentCity, teamSystem);
        
    }

    private void OnBuyGoodsClicked()
    {
        if (_currentCity == null) return;
        TradeSystem.RequestTrade(_currentCity);
        ClosePanel();
    }

    private void OnGuildClicked()
    {
        if (guildSystem == null || guildPanelUI == null)
        {
            Debug.LogError("[CityPanel] GuildSystem или GuildPanelUI не назначены в Inspector!", this);
            return;
        }

        guildPanelUI.OpenPanel(guildSystem);
    }

    private void ClearPathButtons()
    {
        foreach (var btn in _pathButtons)
        {
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.gameObject.SetActive(false);
                Destroy(btn.gameObject);
            }
        }
        _pathButtons.Clear();
    }

    public void ClosePanel() => gameObject.SetActive(false);

    private void ValidateReferences()
    {
        if (cityNameText == null) Debug.LogWarning("[CityPanel] CityNameText не назначен!");
        if (pathButtonPrefab == null) Debug.LogError("[CityPanel] pathButtonPrefab не назначен!");
        if (teamSystem == null) Debug.LogError("[CityPanel] TeamSystem не назначен!");
        if (hirePanelUI == null) Debug.LogError("[CityPanel] HirePanelUI не назначен!");
        if (guildSystem == null) Debug.LogError("[CityPanel] GuildSystem не назначен!");
        if (guildPanelUI == null) Debug.LogError("[CityPanel] GuildPanelUI не назначен!");
    }
}
