using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Экономика мира для ИИ-торговцев.
/// Города и их runtime-рынки берутся из CityManager — единственного списка городов сцены.
/// Сделки ботов идут по той же ценовой кривой, что у игрока (MarketPricing), без торга и карт.
/// Размести на том же GameObject что AITurnManager.
/// </summary>
public partial class WorldEconomy : MonoBehaviour
{
    [Header("Города")]
    [Tooltip("Единственный список городов сцены; рынки — их RuntimeData")]
    [SerializeField] private CityManager cityManager;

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
    /// ИИ покупает товар. Цена каждой следующей единицы растёт, как у игрока.
    /// Если денег, запаса или предела трат (spendLimit, бюджет сложности) не хватает на всю заявку,
    /// бот покупает столько, сколько может.
    /// </summary>
    public void Buy(City city, Item item, int amount, AITrader trader, int spendLimit = int.MaxValue)
    {
        if (amount <= 0 || item == null || trader == null) return;
        var cityData = GetCityData(city);
        if (cityData == null) return;

        var cityItem = FindItem(cityData, item);
        if (cityItem == null)
        {
            Debug.LogWarning($"[WorldEconomy] '{item.itemName}' не найден в {city.CityName}");
            return;
        }

        var curve = MarketPricing.BuyCurve(cityItem);
        int quantity = MarketPricing.MaxBuyQuantity(curve, Mathf.Min(trader.Gold, spendLimit), Mathf.Min(amount, cityItem.stock));
        if (quantity <= 0)
        {
            Debug.Log($"[WorldEconomy] {trader.DisplayName}: не хватает золота или запаса для покупки {item.itemName}");
            return;
        }

        int totalCost = MarketPricing.QuoteBuy(curve, quantity);
        trader.SpendGold(totalCost);
        cityData.cityGold += totalCost;
        cityItem.stock    -= quantity;
        MarketPricing.ApplyPurchase(cityItem, quantity);
        trader.AddPurchase(item, quantity, totalCost);

        AIDebugLog.RecordTrade(
            traderName: trader.DisplayName,
            kind:       AIDebugLog.TradeType.Buy,
            itemName:   item.itemName,
            amount:     quantity,
            totalCost:  totalCost,
            cityName:   city.CityName
        );

        Debug.Log($"[WorldEconomy] {trader.DisplayName} купил {quantity}x {item.itemName} " +
                  $"в {city.CityName} за {totalCost}g");
    }

    /// <summary>
    /// ИИ продаёт товар. Цена каждой следующей единицы падает, как у игрока.
    /// Продаётся не больше груза и не больше, чем город может оплатить.
    /// </summary>
    public void Sell(City city, Item item, int amount, AITrader trader)
    {
        if (amount <= 0 || item == null || trader == null) return;
        var cityData = GetCityData(city);
        if (cityData == null) return;

        var cityItem = FindItem(cityData, item);
        if (cityItem == null)
        {
            Debug.LogWarning($"[WorldEconomy] '{item.itemName}' не найден в {city.CityName}");
            return;
        }

        var curve = MarketPricing.SellCurve(cityItem);
        int quantity = MarketPricing.MaxSellQuantity(curve, cityData.cityGold,
            Mathf.Min(amount, trader.Inventory.GetAmount(item)));
        if (quantity <= 0)
        {
            Debug.Log($"[WorldEconomy] {trader.DisplayName}: нет {item.itemName} для продажи " +
                      $"или {city.CityName} не может выкупить");
            return;
        }

        // Сначала снимаем груз: деньги начисляются только за реально проданное.
        int totalValue = MarketPricing.QuoteSell(curve, quantity);
        if (!trader.RemoveGoods(item, quantity)) return;
        trader.AddGold(totalValue);
        cityData.cityGold -= totalValue;
        cityItem.stock    += quantity;
        MarketPricing.ApplySale(cityItem, quantity);

        AIDebugLog.RecordTrade(
            traderName: trader.DisplayName,
            kind:       AIDebugLog.TradeType.Sell,
            itemName:   item.itemName,
            amount:     quantity,
            totalCost:  totalValue,
            cityName:   city.CityName
            );

        Debug.Log($"[WorldEconomy] {trader.DisplayName} продал {quantity}x {item.itemName} " +
                  $"в {city.CityName} за {totalValue}g");
    }

    // ------------------------------------------------------------------
    // Снимок мира для планирования ИИ
    // ------------------------------------------------------------------

    /// <summary>
    /// Копия рынков, путей и состояния ботов для фонового планирования. Вызывается на главном потоке.
    /// seed — общее зерно хода (его берёт TurnQueue из UnityEngine.Random); у каждого бота своё производное.
    /// Снимок не меняет мир и не расходует случайные числа.
    /// </summary>
    public GameSnapshot TakeSnapshot(IReadOnlyList<AITrader> traders = null, int turnNumber = 0, int seed = 0)
    {
        var goods = new List<GoodSnapshot>();
        var goodIndex = new Dictionary<Item, int>();
        int IndexOf(Item item)
        {
            if (!goodIndex.TryGetValue(item, out int index))
            {
                index = goods.Count;
                goodIndex[item] = index;
                goods.Add(new GoodSnapshot(item, item.itemName));
            }
            return index;
        }

        var citySnapshots = new List<CitySnapshot>();
        foreach (var city in Cities)
        {
            if (city == null) continue;
            var data = GetCityData(city);
            var markets = new Dictionary<int, GoodMarket>();
            if (data != null && data.items != null)
                foreach (var cityItem in data.items)
                {
                    if (cityItem?.item == null) continue;
                    markets[IndexOf(cityItem.item)] = new GoodMarket(
                        MarketPricing.BuyCurve(cityItem), MarketPricing.SellCurve(cityItem), cityItem.stock);
                }

            // Свойства Unity читаем только здесь, на главном потоке.
            var destinations = new List<City>();
            var lengths = new List<int>();
            foreach (var path in city.Paths)
            {
                destinations.Add(path != null ? path.FinishCity : null);
                lengths.Add(path != null ? path.CellCount : 1);
            }
            citySnapshots.Add(new CitySnapshot(city, data != null ? data.cityGold : 0, markets,
                city.Paths, destinations, lengths));
        }

        var traderSnapshots = new List<TraderSnapshot>();
        if (traders != null)
            for (int i = 0; i < traders.Count; i++)
            {
                var trader = traders[i];
                if (trader == null) continue;
                var holdings = new Dictionary<int, int>();
                var averages = new Dictionary<int, float>();
                foreach (var entry in trader.Inventory.GetAll())
                {
                    if (entry.Key == null || entry.Value <= 0) continue;
                    int good = IndexOf(entry.Key);
                    holdings[good] = entry.Value;
                    averages[good] = trader.GetAveragePurchasePrice(entry.Key);
                }
                traderSnapshots.Add(new TraderSnapshot(trader, trader.CurrentCity, trader.Gold,
                    trader.IsOnPath, trader.ChosenPath, holdings, averages, TraderSeed(seed, i)));
            }

        return new GameSnapshot(citySnapshots, traderSnapshots, goods, turnNumber);
    }

    /// <summary>Зерно бота: общее зерно хода и номер в очереди дают разные, но воспроизводимые решения.</summary>
    public static int TraderSeed(int seed, int traderIndex) => unchecked(seed + traderIndex * 7919) & int.MaxValue;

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

    private static CityData.CityItem FindItem(CityData cityData, Item item)
    {
        if (cityData.items == null) return null;
        foreach (var entry in cityData.items)
            if (entry?.item != null && entry.item == item)
                return entry;
        return null;
    }
}
