using System.Collections.Generic;

/// <summary>
/// Копия мира для фонового планирования ИИ. Ссылки City, PathCellInitializer, Item и ITrader —
/// только идентификаторы: из фоновых потоков их свойства и Unity API не читаются.
/// Товары пронумерованы: номер товара — индекс в Goods.
/// </summary>
public class GameSnapshot
{
    public IReadOnlyList<CitySnapshot> Cities { get; }
    public IReadOnlyList<TraderSnapshot> Traders { get; }
    public IReadOnlyList<GoodSnapshot> Goods { get; }
    public int TurnNumber { get; }
    public int PlayerStepsPerRound { get; }
    private readonly List<(City city, int turns)> _waitingPlayers;

    public GameSnapshot(IReadOnlyList<CitySnapshot> cities, IReadOnlyList<TraderSnapshot> traders,
        IReadOnlyList<GoodSnapshot> goods, int turnNumber, int playerStepsPerRound = 1,
        IEnumerable<(City city, int turns)> waitingPlayers = null)
    {
        Cities = new List<CitySnapshot>(cities).AsReadOnly();
        Traders = new List<TraderSnapshot>(traders).AsReadOnly();
        Goods = new List<GoodSnapshot>(goods).AsReadOnly();
        TurnNumber = turnNumber;
        PlayerStepsPerRound = playerStepsPerRound;
        _waitingPlayers = waitingPlayers == null ? new() : new(waitingPlayers);
    }

    // Срок относительно текущего круга. Назначенные места ботов учтены в TradeCompetition.
    internal int AfterWaitingPlayers(City city)
    {
        int first = 1;
        foreach (var player in _waitingPlayers)
            if (ReferenceEquals(player.city, city)) first = System.Math.Max(first, player.turns + 1);
        return first;
    }

    // Прогноз восстановления цен. Игрок снова делает шаг в круг своего посещения города.
    internal int PlayerSteps(int from, int to)
    {
        int steps = (to - from) * PlayerStepsPerRound;
        foreach (var player in _waitingPlayers)
            steps -= System.Math.Max(0, System.Math.Min(to, player.turns - 1) - from);
        return steps;
    }

    public CitySnapshot GetCity(City city)
    {
        foreach (var snapshot in Cities)
            if (ReferenceEquals(snapshot.City, city)) return snapshot;
        return null;
    }

    public TraderSnapshot GetTrader(ITrader trader)
    {
        foreach (var snapshot in Traders)
            if (ReferenceEquals(snapshot.Trader, trader)) return snapshot;
        return null;
    }

    /// <summary>Номер товара в снимке или -1. Сравнение по ссылке, без Unity API.</summary>
    public int IndexOf(Item item)
    {
        for (int i = 0; i < Goods.Count; i++)
            if (ReferenceEquals(Goods[i].Item, item)) return i;
        return -1;
    }
}

/// <summary>Товар снимка: ссылка на ассет — идентификатор для исполнения на главном потоке, Name — для журнала ИИ.</summary>
public sealed class GoodSnapshot
{
    public Item Item { get; }
    public string Name { get; }

    public GoodSnapshot(Item item, string name)
    {
        Item = item;
        Name = name;
    }
}

/// <summary>Рынок одного товара в городе: ценовые кривые покупки и продажи и запас.</summary>
public readonly struct GoodMarket
{
    public readonly PriceCurve Buy, Sell;
    public readonly int Stock;

    public GoodMarket(PriceCurve buy, PriceCurve sell, int stock)
    {
        Buy = buy; Sell = sell; Stock = stock;
    }
}

public class CitySnapshot
{
    public City City { get; }
    public int Gold { get; }
    public IReadOnlyList<PathCellInitializer> Paths { get; }
    public IReadOnlyList<City> Destinations { get; }
    public IReadOnlyList<int> RouteLengths { get; }
    private readonly Dictionary<int, GoodMarket> _markets = new Dictionary<int, GoodMarket>();

    public CitySnapshot(City city, int gold, IReadOnlyDictionary<int, GoodMarket> markets,
        IReadOnlyList<PathCellInitializer> paths = null, IReadOnlyList<City> destinations = null,
        IReadOnlyList<int> routeLengths = null)
    {
        City = city;
        Gold = gold;
        if (markets != null)
            foreach (var entry in markets) _markets[entry.Key] = entry.Value;
        Paths = new List<PathCellInitializer>(paths ?? System.Array.Empty<PathCellInitializer>()).AsReadOnly();
        Destinations = new List<City>(destinations ?? System.Array.Empty<City>()).AsReadOnly();
        RouteLengths = new List<int>(routeLengths ?? System.Array.Empty<int>()).AsReadOnly();
    }

    public bool TryGetMarket(int good, out GoodMarket market) => _markets.TryGetValue(good, out market);
    public int RouteLength(int index) => index < RouteLengths.Count ? System.Math.Max(1, RouteLengths[index]) : 1;
    public int GetStock(int good) => TryGetMarket(good, out var market) ? market.Stock : 0;
    public float GetPrice(int good) => TryGetMarket(good, out var market) ? market.Buy.Price : 0f;
    public float GetSellPrice(int good) => TryGetMarket(good, out var market) ? market.Sell.Price : 0f;
}

/// <summary>
/// Состояние бота на момент снимка. Стратегия читает только его, а не живой AITrader,
/// поэтому изменения торговца во время планирования на план не влияют.
/// </summary>
public class TraderSnapshot
{
    public ITrader Trader { get; }
    public City CurrentCity { get; }
    public int Gold { get; }
    public bool OnPath { get; }
    public int Initiative { get; }
    public bool WaitingInCity { get; }
    public PathCellInitializer ChosenPath { get; }
    /// <summary>Куда уже едет караван и через сколько ходов начнёт там торговать.</summary>
    public City Destination { get; }
    public int TurnsToArrival { get; }
    /// <summary>Зерно случайных решений бота в этом ходу.</summary>
    public int Seed { get; }
    private readonly Dictionary<int, int> _holdings = new Dictionary<int, int>();
    private readonly Dictionary<int, float> _averagePrices = new Dictionary<int, float>();

    public TraderSnapshot(ITrader trader, City currentCity, int gold, bool onPath, PathCellInitializer chosenPath,
        IReadOnlyDictionary<int, int> holdings, IReadOnlyDictionary<int, float> averagePrices, int seed,
        City destination = null, int turnsToArrival = 0, int initiative = 5, bool waitingInCity = false)
    {
        Trader = trader;
        CurrentCity = currentCity;
        Gold = gold;
        OnPath = onPath;
        Initiative = initiative;
        WaitingInCity = waitingInCity;
        ChosenPath = chosenPath;
        Destination = destination;
        TurnsToArrival = turnsToArrival;
        Seed = seed;
        if (holdings != null)
            foreach (var entry in holdings) _holdings[entry.Key] = entry.Value;
        if (averagePrices != null)
            foreach (var entry in averagePrices) _averagePrices[entry.Key] = entry.Value;
    }

    public int GetAmount(int good) => _holdings.TryGetValue(good, out var amount) ? amount : 0;
    public float GetAveragePrice(int good) => _averagePrices.TryGetValue(good, out var price) ? price : 0f;
}
