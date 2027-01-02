using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TopBarUI : MonoBehaviour
{
    [Header("UI Elements")]
    [SerializeField] private GameObject panel;
    [SerializeField] private TextMeshProUGUI moneyText;
    [Tooltip("Кнопка паузы. Если не назначена, используется дочерний объект EscButton.")]
    [SerializeField] private Button _escButton;

    [Header("Кнопка карты")]
    [SerializeField] private Button mapButton;

    [Header("Stats Fields")]
    [SerializeField] private TextMeshProUGUI attackText;
    [SerializeField] private TextMeshProUGUI capacityText;
    [SerializeField] private TextMeshProUGUI bargainText;
    private TextMeshProUGUI _initiativeText;
    private readonly Queue<(string forces, string result)> _roadReports = new();
    private RectTransform _roadNotice;
    private TMP_Text _forces, _result;

    [Header("References")]
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerStats playerStats;
    [SerializeField] private TeamSystem teamSystem;
    [SerializeField] private MapPanelUI mapPanel;

    private void Start()
    {
        if (GameManager.Instance != null) GameManager.Instance.RoadBattleReported += ShowRoadBattle;
        SetupPauseButton();
        // Кнопка открытия карты
        if (mapButton != null)
            mapButton.onClick.AddListener(OpenMap);

        // Включаем панель и обновляем данные в первый раз
        OpenPanel();
    }

    private void OnEnable()
    {
        // 1. Подписка на инвентарь (деньги и вес)
        if (playerInventory != null)
        {
            playerInventory.OnMoneyChanged += UpdateUI;
            playerInventory.OnInventoryChanged += UpdateUI;
        }

        // 2. ВАЖНО: Подписка на изменение характеристик (атака, торг, лимит)
        if (playerStats != null)
        {
            playerStats.OnStatsChanged += UpdateUI;
        }
    }

    private void OnDisable()
    {
        // Отписываемся от всего
        if (playerInventory != null)
        {
            playerInventory.OnMoneyChanged -= UpdateUI;
            playerInventory.OnInventoryChanged -= UpdateUI;
        }

        if (playerStats != null)
        {
            playerStats.OnStatsChanged -= UpdateUI;
        }
    }

    private void OnDestroy()
    {
        if (GameManager.Instance != null) GameManager.Instance.RoadBattleReported -= ShowRoadBattle;
        if (_escButton != null)
            _escButton.onClick.RemoveListener(OpenPauseMenu);
        if (mapButton != null)
            mapButton.onClick.RemoveListener(OpenMap);
    }

    private void ShowRoadBattle(string forces, string result)
    {
        if (GameManager.IsGameOverActive || moneyText == null || !isActiveAndEnabled) return;
        if (_roadNotice == null)
        {
            var ui = new MenuUIBuilder(moneyText.font, null);
            _roadNotice = ui.Panel("RoadBattleNotice", moneyText.canvas.rootCanvas.transform,
                Vector2.zero, new Vector2(755, 158));
            _roadNotice.GetChild(0).name = "Background";
            _roadNotice.anchorMin = _roadNotice.anchorMax = _roadNotice.pivot = new Vector2(0, 1);
            _roadNotice.anchoredPosition = new Vector2(85, -142);
            _roadNotice.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            ui.Label(_roadNotice, "Бой караванов", new Vector2(0, 50), new Vector2(710, 40), 25, gold: true)
                .name = "Title";
            _forces = ui.Label(_roadNotice, "", new Vector2(0, 7), new Vector2(710, 41), 21);
            _forces.name = "AttackAndInitiative";
            _result = ui.Label(_roadNotice, "", new Vector2(0, -39), new Vector2(710, 56), 22, gold: true);
            _result.name = "Result";
            foreach (var label in new[] { _forces, _result })
            {
                label.richText = false;
                label.enableAutoSizing = true;
                label.fontSizeMin = 14;
                label.fontSizeMax = label.fontSize;
            }
            _roadNotice.gameObject.SetActive(false);
        }
        _roadReports.Enqueue((forces, result));
        if (!_roadNotice.gameObject.activeSelf) StartCoroutine(DisplayRoadReports());
    }

    private IEnumerator DisplayRoadReports()
    {
        _roadNotice.gameObject.SetActive(true);
        while (_roadReports.Count > 0)
        {
            var report = _roadReports.Dequeue();
            _forces.text = report.forces;
            _result.text = report.result;
            float remaining = 6f;
            while (remaining > 0 && !GameManager.IsGameOverActive)
            {
                yield return null;
                if (!SeatHandoverUI.IsShowing && !PauseMenuController.IsPaused) remaining -= Time.deltaTime;
            }
        }
        _roadNotice.gameObject.SetActive(false);
    }

    private void SetupPauseButton()
    {
        if (_escButton == null)
        {
            // Топбар или его кнопки могут быть скрыты при запуске.
            foreach (var child in GetComponentsInChildren<Transform>(true))
            {
                if (child.name != "EscButton") continue;
                _escButton = child.GetComponent<Button>();
                if (_escButton == null)
                    _escButton = child.gameObject.AddComponent<Button>();
                break;
            }
        }
        if (_escButton == null) return;

        var graphic = _escButton.GetComponent<Graphic>();
        if (graphic != null)
        {
            graphic.raycastTarget = true;
            if (_escButton.targetGraphic == null)
                _escButton.targetGraphic = graphic;
        }

        _escButton.onClick.RemoveListener(OpenPauseMenu);
        _escButton.onClick.AddListener(OpenPauseMenu);
        UIButtonSound.Attach(_escButton);
    }

    private void OpenPauseMenu()
    {
        if (ApplicationFlow.Instance != null && ApplicationFlow.Instance.BlocksPauseInput) return;
        PauseMenuController.Instance?.Pause();
    }

    public void OpenPanel()
    {
        if (panel != null) panel.SetActive(true);
        UpdateUI();
    }

    public void UpdateUI()
    {
        // Проверка на null, чтобы не было ошибок в консоли, если ссылки не назначены
        if (playerInventory == null || playerStats == null) return;

        // 1. Обновление денег
        if (moneyText != null)
            moneyText.text = playerInventory.Money.ToString();

        // 2. Обновление атаки (Берем актуальную сумму из команды, которая теперь учитывает playerStats.Attack)
        if (attackText != null)
        {
            int totalAttack = (teamSystem != null) ? teamSystem.GetTotalAttack() : playerStats.Attack;
            attackText.text = totalAttack.ToString();
        }
    
        // 3. Обновление грузоподъемности
        if (capacityText != null)
        {
            int currentWeight = playerInventory.GetCurrentWeight();
            capacityText.text = $"{currentWeight}/{playerStats.Capacity}";
        }

        // 4. Обновление торга
        if (bargainText != null)
        {
            bargainText.text = (playerStats.Bargain >= 0 ? "+" : "") + playerStats.Bargain.ToString();
            if (_initiativeText == null)
            {
                _initiativeText = Instantiate(bargainText, bargainText.transform.parent);
                _initiativeText.name = "InitiativeText";
                var rect = _initiativeText.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(95f, 0f);
                rect.sizeDelta = new Vector2(209f, 30f);
                _initiativeText.alignment = TextAlignmentOptions.Center;
                _initiativeText.enableAutoSizing = true;
                _initiativeText.fontSizeMin = 14;
                _initiativeText.fontSizeMax = 20;
                _initiativeText.raycastTarget = false;
            }
            _initiativeText.text = $"Инициатива  {playerStats.Initiative}";
        }
        
        GameLog.Info("[UI] Верхняя панель обновлена актуальными данными.");
    }

    // ------------------------------------------------------------------
    // Карта
    // ------------------------------------------------------------------

    private void OpenMap()
    {
        if (mapPanel != null)
            mapPanel.OpenMap();
        else
            Debug.LogError("[TopBarUI] MapPanelUI не назначен — карта не может быть открыта");
    }

}
