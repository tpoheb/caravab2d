using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class ItemUI : MonoBehaviour
{
    [Header("UI Elements")]
    [SerializeField] private Image icon; // Добавлено поле для иконки
    [SerializeField] private TMP_Text itemName;
    [SerializeField] private TMP_Text cityStock;
    [SerializeField] private TMP_Text cityBuyPrice;
    [SerializeField] private TMP_Text citySellPrice;
    [SerializeField] private TMP_Text playerStock;
    [SerializeField] private TMP_Text playerAveragePriceText;
    [SerializeField] private Button buyButton;
    [SerializeField] private Button sellButton;
    [SerializeField] private GameObject arrowUp;   // зелёная стрелка ↑ (Image/Sprite)
    [SerializeField] private GameObject arrowDown; // красная стрелка ↓

    private TradeSystem _tradeSystem;
    private int? _displayedBuyPrice;
    private int? _displayedSellPrice;

    // Свойство для доступа к данным (делаем его сериализованным, если нужно для отладки)
    public CityData.CityItem CityItem { get; private set; }

    /// <summary>
    /// Инициализирует UI элемент и привязывает кнопки к TradeSystem.
    /// </summary>
    public void Initialize(
        CityData.CityItem cityItem,
        int currentPlayerStock,
        float averagePrice,
        TradeSystem tradeSystem) // Теперь принимаем TradeSystem
    {
        this.CityItem = cityItem;
        _tradeSystem = tradeSystem;
        _displayedBuyPrice = null;
        _displayedSellPrice = null;
        
        // --- Обновление визуальных данных ---
        
        // Отображение иконки
        if (icon != null)
        {
            icon.sprite = cityItem.item.icon;
            // Включаем компонент Image только если иконка существует, 
            // чтобы на экране не было пустого белого квадрата
            icon.enabled = (cityItem.item.icon != null);
        }

        itemName.text = cityItem.item.itemName ?? "Unknown Item";

        // --- Привязка кнопок к TradeSystem ---
        
        // Очищаем предыдущие слушатели (важно при переиспользовании UI-элементов)
        buyButton.onClick.RemoveAllListeners();
        sellButton.onClick.RemoveAllListeners();
        // Эти кнопки озвучивает результат сделки, обычный щелчок не нужен.
        UIButtonSound.Silence(buyButton);
        UIButtonSound.Silence(sellButton);
        
        // Привязываем кнопки к методам TradeSystem, используя лямбда-выражения
        // (предполагаем покупку/продажу 1 единицы за раз)
        // Сделки идут командами игрока: в сетевой партии их выполняют все компьютеры по порядку хозяина.
        buyButton.onClick.AddListener(() => PlayerCommands.Buy(tradeSystem, cityItem, 1));
        sellButton.onClick.AddListener(() => PlayerCommands.Sell(tradeSystem, cityItem, 1));
        
        RefreshData(currentPlayerStock, averagePrice);
        
        // NOTE: Если вы хотите, чтобы кнопки отключались при нулевом запасе, 
        // эту логику нужно добавить здесь или в UpdatePlayerStock/TradeSystem.
    }

    public void RefreshData(int currentPlayerStock, float averagePrice)
    {
        // Обновляем запасы
        cityStock.text = CityItem.stock.ToString();
        playerStock.text = currentPlayerStock.ToString();

        RefreshPrices();
        
        // Обновляем текст средней цены (если он привязан в инспекторе)
        if (playerAveragePriceText != null)
        {
            // Форматируем до 2 знаков после запятой ("F1" - это 1 знак, "F2" - 2 знака). 
            // Если товара нет (цена 0), пишем прочерк.
            playerAveragePriceText.text = averagePrice > 0 ? averagePrice.ToString("F1") : "-";
        }
        
        // ─── Спрос ────────────────────────────────────────────────────────────
        if (arrowUp != null)   arrowUp.SetActive(CityItem.demand == DemandLevel.High);
        if (arrowDown != null) arrowDown.SetActive(CityItem.demand == DemandLevel.Low);
        // ────
    }

    private void LateUpdate()
    {
        // Карты и характеристики могут изменить цену, пока торговля открыта.
        if (CityItem != null) RefreshPrices();
    }

    private void RefreshPrices()
    {
        int buyPrice = _tradeSystem != null ? _tradeSystem.GetUnitPrice(CityItem, true) : CityItem.buyPrice;
        int sellPrice = _tradeSystem != null ? _tradeSystem.GetUnitPrice(CityItem, false) : CityItem.sellPrice;

        // Не перестраиваем текст каждый кадр, если цена не изменилась.
        if (_displayedBuyPrice != buyPrice)
        {
            cityBuyPrice.text = buyPrice.ToString();
            _displayedBuyPrice = buyPrice;
        }
        if (_displayedSellPrice != sellPrice)
        {
            citySellPrice.text = sellPrice.ToString();
            _displayedSellPrice = sellPrice;
        }
    }

    /// <summary>
    /// Обновляет количество этого предмета у игрока.
    /// </summary>
    public void UpdatePlayerStock(int newStock)
    {
        playerStock.text = newStock.ToString();
    }
}
