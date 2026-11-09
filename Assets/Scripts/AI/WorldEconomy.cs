using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Экономика мира для ИИ-торговцев.
/// Города и их runtime-рынки берутся из CityManager — единственного списка городов сцены.
/// Размести на том же GameObject что AITurnManager.
/// </summary>
public partial class WorldEconomy : MonoBehaviour
{
    [Header("Города")]
    [Tooltip("Единственный список городов сцены; рынки — их RuntimeData")]
    [SerializeField] private CityManager cityManager;

    private int _turnNumber;

    private IReadOnlyList<City> Cities =>
        cityManager != null && cityManager.AllCities != null ? cityManager.AllCities : System.Array.Empty<City>();

    // ------------------------------------------------------------------
    // Unity
    // ------------------------------------------------------------------

    private void Awake()
    {
        if (cityManager == null)
            Debug.LogError("[WorldEconomy] CityManager не назначен: ИИ не увидит рынки городов.", this);
    }

    // ------------------------------------------------------------------
    // Торговые операции для ИИ
    // ------------------------------------------------------------------

    /// <summary>
    /// ИИ покупает товар. Цена меняется по тем же правилам что для игрока.
    /// Деньги списываются/начисляются напрямую через AITrader.
    /// </summary>
    public void Buy(City city, string itemName, int amount, ITrader trader)
    {
        if (amount <= 0) return;
        var cityData = GetCityData(city);
        if (cityData == null) return;

        var cityItem = FindItem(cityData, itemName);
        if (cityItem == null)
        {
            Debug.LogWarning($"[WorldEconomy] '{itemName}' не найден в {city.CityName}");
            return;
        }

        // Проверки
        int totalCost = Mathf.RoundToInt(cityItem.currentBuyPrice * amount);
        if (trader.Gold < totalCost)
        {
            Debug.Log($"[WorldEconomy] {trader.DisplayName}: не хватает золота для покупки {itemName}");
            return;
        }
        if (cityItem.stock < amount)
        {
            Debug.Log($"[WorldEconomy] {trader.DisplayName}: не хватает запаса {itemName} в {city.CityName}");
            return;
        }

        // Применяем сделку напрямую — без PlayerInventory
        if (trader is AITrader ai)
            ai.SpendGold(totalCost);

        cityData.cityGold += totalCost;
        cityItem.stock    -= amount;

        // Сдвигаем цены вверх (как в ExecuteBuyTransaction)
        for (int i = 0; i < amount; i++)
        {
            cityItem.currentBuyPrice  = Mathf.Min(cityItem.maxBuyPrice,
                cityItem.currentBuyPrice  * (1f + cityItem.volatility));
            cityItem.currentSellPrice = Mathf.Min(cityItem.maxSellPrice,
                cityItem.currentSellPrice * (1f + cityItem.volatility));
        }

        cityItem.UpdateDemand();

        // Добавляем в инвентарь ИИ и записываем среднюю цену
        if (trader is AITrader aiTrader)
        {
            aiTrader.Inventory.Add(itemName, amount);
            aiTrader.RecordPurchase(itemName, amount, totalCost);
        }

        AIDebugLog.RecordTrade(
            traderName: trader.DisplayName,
            kind:       AIDebugLog.TradeType.Buy,
            itemName:   itemName,
            amount:     amount,
            totalCost:  totalCost,
            cityName:   city.CityName
        );


        Debug.Log($"[WorldEconomy] {trader.DisplayName} купил {amount}x {itemName} " +
                  $"в {city.CityName} за {totalCost}g");
    }

    /// <summary>
    /// ИИ продаёт товар. Цена падает по тем же правилам что для игрока.
    /// </summary>
    public void Sell(City city, string itemName, int amount, ITrader trader)
    {
        if (amount <= 0) return;
        var cityData = GetCityData(city);
        if (cityData == null) return;

        var cityItem = FindItem(cityData, itemName);
        if (cityItem == null)
        {
            Debug.LogWarning($"[WorldEconomy] '{itemName}' не найден в {city.CityName}");
            return;
        }

        int totalValue = Mathf.RoundToInt(cityItem.currentSellPrice * amount);

        // Кастуем сразу — все операции с инвентарём через AITrader
        if (!(trader is AITrader aiTrader))
        {
            Debug.LogWarning($"[WorldEconomy] Sell: {trader.DisplayName} не является AITrader");
            return;
        }

        // Проверки
        if (cityData.cityGold < totalValue)
        {
            Debug.Log($"[WorldEconomy] {city.CityName} не может выкупить {itemName} — нет золота");
            return;
        }
        // Сначала снимаем товар: деньги начисляются только за реально проданное количество.
        if (!aiTrader.Inventory.Remove(itemName, amount))
        {
            Debug.Log($"[WorldEconomy] {trader.DisplayName}: недостаточно {itemName} для продажи");
            return;
        }

        aiTrader.AddGold(totalValue);

        cityData.cityGold -= totalValue;
        cityItem.stock    += amount;

        // Сдвигаем цены вниз (как в ExecuteSellTransaction)
        for (int i = 0; i < amount; i++)
        {
            cityItem.currentBuyPrice  = Mathf.Max(cityItem.minBuyPrice,
                cityItem.currentBuyPrice  * (1f - cityItem.volatility));
            cityItem.currentSellPrice = Mathf.Max(cityItem.minSellPrice,
                cityItem.currentSellPrice * (1f - cityItem.volatility));
        }

        cityItem.UpdateDemand();

        AIDebugLog.RecordTrade(
            traderName: aiTrader.DisplayName,
            kind:       AIDebugLog.TradeType.Sell,
            itemName:   itemName,
            amount:     amount,
            totalCost:  totalValue,
            cityName:   city.CityName
            );

        Debug.Log($"[WorldEconomy] {trader.DisplayName} продал {amount}x {itemName} " +
                  $"в {city.CityName} за {totalValue}g");
    }

    // ------------------------------------------------------------------
    // Снимок мира для планирования ИИ
    // ------------------------------------------------------------------

    /// <summary>
    /// Снимок текущих цен и запасов по всем городам.
    /// ИИ использует currentBuyPrice для оценки арбитража.
    /// </summary>
    public GameSnapshot TakeSnapshot()
    {
        _turnNumber++;
        var citySnapshots = new List<CitySnapshot>();

        foreach (var city in Cities)
        {
            if (city == null) continue;

            var prices = new Dictionary<string, float>();
            var sellPrices = new Dictionary<string, float>();
            var stocks = new Dictionary<string, int>();

            foreach (var cityItem in GetCityData(city)?.items ?? new List<CityData.CityItem>())
            {
                if (cityItem?.item == null) continue;
                string id = cityItem.item.itemName;

                // ИИ видит buyPrice (сколько стоит купить здесь)
                // и sellPrice (сколько заплатят если продать здесь)
                // Для арбитража: покупаем там где buyPrice низкий,
                //                продаём там где sellPrice высокий
                prices[id] = cityItem.currentBuyPrice;
                sellPrices[id] = cityItem.currentSellPrice;
                stocks[id] = cityItem.stock;
            }

            // Свойства Unity читаем только здесь, на главном потоке.
            var destinations = new List<City>();
            var lengths = new List<int>();
            foreach (var path in city.Paths)
            {
                destinations.Add(path != null ? path.FinishCity : null);
                lengths.Add(path != null ? path.CellCount : 1);
            }
            citySnapshots.Add(new CitySnapshot(city, prices, stocks, sellPrices, city.Paths, destinations, lengths));
        }

        return new GameSnapshot(
            cities:     citySnapshots,
            traders:    new List<TraderSnapshot>(),
            allGoods:   GetAllItemNames(),
            turnNumber: _turnNumber
        );
    }

    /// <summary>
    /// Цена продажи в городе — используется AiStrategy для поиска лучшего рынка сбыта.
    /// </summary>
    public float GetSellPrice(City city, string itemName)
    {
        var cityData = GetCityData(city);
        if (cityData == null) return 0f;
        var item = FindItem(cityData, itemName);
        return item?.currentSellPrice ?? 0f;
    }

    // ------------------------------------------------------------------
    // Вспомогательные
    // ------------------------------------------------------------------

    public CityData GetCityData(City city)
    {
        if (city == null) return null;
        // RuntimeData создаёт CityManager для городов своего списка. Исходный ассет никогда не служит рынком.
        var data = city.RuntimeData;
        if (data == null)
            Debug.LogError($"[WorldEconomy] RuntimeData не создан для {city.CityName}: город не входит в список CityManager?");
        return data;
    }

    private CityData.CityItem FindItem(CityData cityData, string itemName)
    {
        foreach (var item in cityData.items)
            if (item?.item != null && item.item.itemName == itemName)
                return item;
        return null;
    }

    private List<string> GetAllItemNames()
    {
        var ids = new HashSet<string>();
        foreach (var city in Cities)
        {
            var data = city != null ? city.RuntimeData : null;
            if (data == null || data.items == null) continue;
            foreach (var item in data.items)
                if (item?.item != null)
                    ids.Add(item.item.itemName);
        }
        return new List<string>(ids);
    }
}
