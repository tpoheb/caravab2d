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

    [Header("Кнопка журнала")]
    [SerializeField] private Button journalButton;
    [SerializeField] private GameJournal gameJournal;

    [Header("Stats Fields")]
    [SerializeField] private TextMeshProUGUI attackText;
    [SerializeField] private TextMeshProUGUI capacityText;
    [SerializeField] private TextMeshProUGUI bargainText;

    [Header("References")]
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerStats playerStats;
    [SerializeField] private TeamSystem teamSystem;
    [SerializeField] private MapPanelUI mapPanel;

    private void Start()
    {
        SetupPauseButton();
        // Кнопка открытия карты
        if (mapButton != null)
            mapButton.onClick.AddListener(OpenMap);

        // Кнопка открытия журнала
        if (journalButton != null)
            journalButton.onClick.AddListener(OpenJournal);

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
        if (_escButton != null)
            _escButton.onClick.RemoveListener(OpenPauseMenu);
        if (mapButton != null)
            mapButton.onClick.RemoveListener(OpenMap);
        if (journalButton != null)
            journalButton.onClick.RemoveListener(OpenJournal);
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
            bargainText.text = (playerStats.Bargain >= 0 ? "+" : "") + playerStats.Bargain.ToString();
        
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

    // ------------------------------------------------------------------
    // Журнал
    // ------------------------------------------------------------------

    private void OpenJournal()
    {
        if (gameJournal != null)
            gameJournal.Toggle();
        else
            Debug.LogError("[TopBarUI] GameJournal не назначен — журнал не может быть открыт");
    }
}
