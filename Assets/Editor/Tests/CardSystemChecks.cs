using System;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Проверки настоящих игровых классов в Unity Editor, без загрузки и изменения сцены.</summary>
public static partial class CardSystemChecks
{
    [MenuItem("Tools/Проверки/Фазы хода, колода и общий рынок")]
    public static void Run()
    {
        var objects = new List<UnityEngine.Object>();
        var randomState = UnityEngine.Random.state;
        try
        {
            UnityEngine.Random.InitState(3471);
            CheckWeightedDeck(objects);
            CheckDiscardCycle(objects);
            CheckSharedMarket(objects);
            CheckBotDifficulty(objects);
            CheckDestinationTreasury(objects);
            CheckInitiative(objects);
            CheckTradeCompetition(objects);
            CheckBotPopulation(objects);
            CheckTurnSequence(objects);
            CheckSessionStart(objects);
            CheckDepartureClaims(objects);
            CheckMarketParity(objects);
            CheckEncounterPhases(objects);
            Debug.Log("CARD_SYSTEM_CHECKS_PASSED");
        }
        finally
        {
            UnityEngine.Random.state = randomState;
            for (int i = objects.Count - 1; i >= 0; i--)
                if (objects[i] != null) UnityEngine.Object.DestroyImmediate(objects[i]);
        }
    }

    private static void CheckWeightedDeck(List<UnityEngine.Object> objects)
    {
        var shadow = Create<ShadowCardData>(objects);
        var battle = Create<BattleCardData>(objects);
        shadow.weight = 1;
        battle.weight = 3;
        var deck = new CardDeck();
        deck.Add(shadow);
        deck.Add(battle);
        Require(deck.Draw(_ => false) == null && deck.Count == 2, "Фильтр не должен расходовать карты.");
        Require(deck.Draw(null, _ => 0) == null && deck.Count == 2, "Нулевые веса исключают розыгрыш.");
        var first = deck.Draw();
        var second = deck.Draw();
        Require(first != null && second != null && !ReferenceEquals(first, second), "Оба типа карт должны расходоваться без повторов.");
        Require(deck.IsEmpty && deck.Draw() == null, "Пустая колода не выдаёт карты.");

        int battleDraws = 0;
        for (int i = 0; i < 10000; i++)
        {
            deck.Clear();
            deck.Add(shadow);
            deck.Add(battle);
            if (ReferenceEquals(deck.Draw(), battle)) battleDraws++;
        }
        Require(battleDraws > 7100 && battleDraws < 7900, "Общий выбор должен учитывать отношение весов 1:3.");
    }

    private static void CheckDiscardCycle(List<UnityEngine.Object> objects)
    {
        var root = CreateRoot(objects);
        var manager = root.AddComponent<CardManager>();
        var game = root.AddComponent<GameManager>();
        var battleManager = root.AddComponent<BattleManager>();
        var ui = root.AddComponent<BattleUIManager>();
        Set(battleManager, "uiManager", ui);
        Set(game, "battleManager", battleManager);
        Set(game, "diceSystem", root.AddComponent<DiceSystem>());
        Set(manager, "gameManager", game);
        Set(manager, "battleManager", battleManager);
        Set(manager, "effectManager", root.AddComponent<ShadowEffectManager>());
        var shadow = Create<ShadowCardData>(objects);
        var battle = Create<BattleCardData>(objects);
        // Сложность в старых данных не должна исключать ни один тип карты.
        shadow.minDifficulty = shadow.maxDifficulty = 5;
        battle.minDifficulty = battle.maxDifficulty = 7;
        Set(manager, "allShadowCards", new List<ShadowCardData> { shadow });
        Set(manager, "allBattleCards", new List<BattleCardData> { battle });
        typeof(CardManager).GetMethod("RebuildDeck", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(manager, null);
        manager.DrawCard();
        Require(manager.RemainingCards == 1 && manager.CurrentCard != null, "Вытягивание должно уменьшать колоду.");
        manager.HideEventCard();
        manager.HideEventCard();
        Require(manager.DiscardCount == 1, "Повторное завершение не должно дублировать сброс.");
        manager.DrawCard();
        manager.HideEventCard();
        Require(manager.RemainingCards == 0 && manager.DiscardCount == 2, "Вся колода должна перейти в сброс.");
        manager.DrawCard();
        Require(manager.RemainingCards == 1 && manager.DiscardCount == 0, "Исчерпанная колода должна восстановиться из сброса.");
        manager.HideEventCard();
    }

    private static void CheckSharedMarket(List<UnityEngine.Object> objects)
    {
        var item = Create<Item>(objects);
        item.itemName = "Проверочный товар";
        item.weight = 1;
        var source = Create<CityData>(objects);
        source.cityName = "Проверочный рынок";
        source.cityGold = 100;
        source.items.Add(new CityData.CityItem
        {
            item = item, stock = 5, baseBuyPrice = 10, currentBuyPrice = 10,
            baseSellPrice = 8, currentSellPrice = 8,
            minBuyPrice = 5, maxBuyPrice = 20, minSellPrice = 4, maxSellPrice = 16
        });
        var root = CreateRoot(objects);
        var city = root.AddComponent<City>();
        Set(city, "sourceData", source);
        city.InitRuntimeData();
        objects.Add(city.RuntimeData);
        var destination = CreateRoot(objects).AddComponent<City>();
        Set(destination, "sourceData", source);
        destination.InitRuntimeData();
        objects.Add(destination.RuntimeData);
        destination.RuntimeData.items[0].currentSellPrice = 16;
        var path = CreatePath(objects, destination, 2);
        city.Paths.Add(path);
        var economy = CreateEconomy(root, city, destination);
        Require(ReferenceEquals(economy.GetCityData(city), city.RuntimeData), "AI должен видеть runtime-рынок игрока.");
        Require(economy.GetCityData(null) == null, "Пустой город не должен вызывать исключение.");
        var trader = root.AddComponent<AITrader>();
        var profile = Create<TraderProfile>(objects);
        profile.startGold = 100;
        trader.Initialize(profile, city);
        economy.Buy(city, item, 1, trader);
        Require(city.RuntimeData.items[0].stock == 4 && trader.Inventory.GetAmount(item) == 1,
            "Сделка AI должна менять общий запас.");
        Require(Mathf.Approximately(trader.GetAveragePurchasePrice(item), 10f),
            "Средняя цена покупки бота равна цене партии на количество.");
        var idle = CreateRoot(objects).AddComponent<AITrader>();
        idle.Initialize(profile, city);
        int traderGold = idle.Gold, marketGold = city.RuntimeData.cityGold;
        economy.Sell(city, item, 2, idle);
        Require(idle.Gold == traderGold && city.RuntimeData.cityGold == marketGold && city.RuntimeData.items[0].stock == 4,
            "AI без груза ничего не продаёт.");

        // Груз бота сохраняется по ID каталога; старые сохранения с названием товара читаются.
        var catalog = Create<SaveGameCatalog>(objects);
        catalog.Configure(new[] { new SaveGameCatalog.Entry { id = "market-item", asset = item },
            new SaveGameCatalog.Entry { id = "market-profile", asset = profile } });
        var savedTrader = trader.CaptureSave(catalog);
        Require(savedTrader.goods.Count == 1 && savedTrader.goods[0].id == "market-item" && savedTrader.goods[0].quantity == 1,
            "Груз бота сохраняется по ID каталога.");
        Require(ReferenceEquals(GameSaveService.ResolveTraderItem(catalog, "market-item"), item) &&
            ReferenceEquals(GameSaveService.ResolveTraderItem(catalog, item.itemName), item),
            "Груз бота читается по ID каталога и по названию из старых сохранений.");
        var twin = Create<Item>(objects);
        twin.itemName = item.itemName;
        var twins = Create<SaveGameCatalog>(objects);
        twins.Configure(new[] { new SaveGameCatalog.Entry { id = "first", asset = item },
            new SaveGameCatalog.Entry { id = "second", asset = twin } });
        foreach (var (owner, id) in new[] { (catalog, "нет такого товара"), (twins, item.itemName) })
        {
            bool rejected = false;
            try { GameSaveService.ResolveTraderItem(owner, id); }
            catch (System.IO.InvalidDataException) { rejected = true; }
            Require(rejected, "Неизвестное или неоднозначное название товара бота отклоняется: " + id);
        }
        var stats = CreateStats(root, objects);
        var inventory = root.AddComponent<PlayerInventory>();
        Set(inventory, "playerStats", stats);
        inventory.Money = 100;
        Require(TradeTransactionHandler.ProcessBuyTransaction(city.RuntimeData.items[0], 1,
            city.RuntimeData, inventory, stats, out _), "Игрок должен торговать с тем же рынком.");
        Require(economy.GetCityData(city).items[0].stock == 3, "AI должен видеть сделку игрока.");
        Require(source.items[0].stock == 5 && source.cityGold == 100 && source.items[0].currentBuyPrice == 10,
            "Сделки не должны изменять исходный ассет.");
        var snapshot = economy.TakeSnapshot(new[] { trader });
        int good = snapshot.IndexOf(item);
        Require(good >= 0 && snapshot.Cities[0].GetStock(good) == 3 && snapshot.GetTrader(trader).GetAmount(good) == 1,
            "Снимок должен отражать общий runtime-рынок и груз бота.");
        float snapshotBuyPrice = city.RuntimeData.items[0].currentBuyPrice;
        float snapshotSellPrice = city.RuntimeData.items[0].currentSellPrice;
        city.RuntimeData.items[0].stock = 0;
        city.RuntimeData.items[0].currentBuyPrice = 1000;
        city.RuntimeData.items[0].currentSellPrice = 1000;
        city.Paths.Clear();
        destination.RuntimeData.cityGold = 0;
        trader.AddGold(100000);
        Require(snapshot.Cities[0].GetStock(good) == 3 &&
            snapshot.Cities[0].GetPrice(good) == snapshotBuyPrice &&
            snapshot.Cities[0].GetSellPrice(good) == snapshotSellPrice && snapshot.Cities[0].Paths.Count == 1 &&
            snapshot.GetCity(destination).Gold == 100 &&
            snapshot.GetTrader(trader).Gold == 90,
            "Снимок не должен меняться вместе с runtime-рынком, списком путей и деньгами бота.");
        var planned = System.Threading.Tasks.Task.Run(() => trader.PlanTurn(snapshot)).GetAwaiter().GetResult();
        Require(planned.SelectedPath == path && planned.Departs && planned.SellOrders.Count == 0 &&
            planned.BuyOrders.Count == 1 && planned.BuyOrders[0].Amount == 1 && ReferenceEquals(planned.BuyOrders[0].Item, item),
            "Планирование в фоне использует снимок: прежний рынок и деньги бота, а не изменённые.");
    }

    private static void CheckBotDifficulty(List<UnityEngine.Object> objects)
    {
        var origin = CreateRoot(objects).AddComponent<City>();
        var destination = CreateRoot(objects).AddComponent<City>();
        var path = CreateRoot(objects).AddComponent<PathCellInitializer>();
        var trader = CreateRoot(objects).AddComponent<AITrader>();
        var profile = Create<TraderProfile>(objects); profile.startGold = 1000;
        // Нулевая волатильность: цена партии равна цене единицы, бюджеты сложностей видны напрямую.
        GoodMarket Market(float buy, float sell, float volatility = 0f) =>
            new GoodMarket(new PriceCurve(buy, 1, 1000, volatility), new PriceCurve(sell, 1, 1000, volatility), 100);
        Dictionary<int, GoodMarket> One(GoodMarket market) => new Dictionary<int, GoodMarket> { [0] = market };
        var goods = new[] { new GoodSnapshot(Create<Item>(objects), "silk") };
        GameSnapshot Snapshot(CitySnapshot from, CitySnapshot to, int seed = 1) => new GameSnapshot(
            new[] { from, to }, new[] { new TraderSnapshot(trader, from.City, 1000, false, null, null, null, seed) }, goods, 1);
        var city = new CitySnapshot(origin, 100000, One(Market(10, 10)), new[] { path }, new[] { destination }, new[] { 2 });
        var market = new CitySnapshot(destination, 100000, One(Market(10, 20)));
        var snapshot = Snapshot(city, market);
        foreach (var difficulty in new[] { BotDifficulty.Easy, BotDifficulty.Normal, BotDifficulty.Hard })
        {
            trader.Initialize(profile, origin, difficulty);
            var plan = System.Threading.Tasks.Task.Run(() => trader.PlanTurn(snapshot)).GetAwaiter().GetResult();
            int budget = AiStrategy.BudgetPercent(difficulty) * 1000 / 100, expected = budget / 10;
            Require(plan.BuyOrders.Count == 1 && plan.BuyOrders[0].Amount == expected && plan.BuyOrders[0].MaxCost == budget &&
                plan.SelectedPath == path && plan.Departs,
                $"Сложность {difficulty}: ожидалось {expected}, заявок {plan.BuyOrders.Count}, количество {(plan.BuyOrders.Count > 0 ? plan.BuyOrders[0].Amount : 0)}, путь совпадает {plan.SelectedPath == path}.");
        }
        var noProfit = Snapshot(city, new CitySnapshot(destination, 100000, One(Market(10, 10))));
        Require(trader.PlanTurn(noProfit).BuyOrders.Count == 0, "Сложный бот не закупается без ожидаемой прибыли.");

        // Кривая цены: при росте 2% за единицу тот же бюджет даёт меньше единиц, как у игрока.
        var rising = new CitySnapshot(origin, 100000, One(Market(10, 10, .02f)), new[] { path }, new[] { destination }, new[] { 2 });
        var curved = trader.PlanTurn(Snapshot(rising, market));
        Require(curved.BuyOrders.Count == 1 && curved.BuyOrders[0].Amount < 30 &&
            MarketPricing.QuoteBuy(new PriceCurve(10, 1, 1000, .02f), curved.BuyOrders[0].Amount) <= 300,
            "Сложный бот считает закупку по растущей цене и укладывается в бюджет.");

        // Одно зерно — одинаковое решение; разные зёрна меняют выбор дороги.
        var roads = new[] { path, CreateRoot(objects).AddComponent<PathCellInitializer>(), CreateRoot(objects).AddComponent<PathCellInitializer>() };
        var varietyGoods = new[] { new GoodSnapshot(Create<Item>(objects), "a"), new GoodSnapshot(Create<Item>(objects), "b"),
            new GoodSnapshot(Create<Item>(objects), "c") };
        var variety = new CitySnapshot(origin, 100000,
            new Dictionary<int, GoodMarket> { [0] = Market(10, 10), [1] = Market(10, 10), [2] = Market(10, 10) },
            roads, new[] { destination, destination, destination }, new[] { 2, 2, 2 });
        trader.Initialize(profile, origin, BotDifficulty.Normal);
        var buyer = new CitySnapshot(destination, 100000,
            new Dictionary<int, GoodMarket> { [0] = Market(10, 20), [1] = Market(10, 20), [2] = Market(10, 20) });
        TurnIntent PlanWithSeed(int seed) => trader.PlanTurn(new GameSnapshot(new[] { variety, buyer },
            new[] { new TraderSnapshot(trader, origin, 1000, false, null, null, null, seed) }, varietyGoods, 1));
        var first = PlanWithSeed(42);
        var again = PlanWithSeed(42);
        Require(first.SelectedPath == again.SelectedPath && first.BuyOrders.Count == 1 && again.BuyOrders.Count == 1 &&
            first.BuyOrders[0].Item == again.BuyOrders[0].Item && first.BuyOrders[0].Amount == again.BuyOrders[0].Amount,
            "Одно и то же зерно даёт одинаковый план бота.");
        var seenRoads = new HashSet<PathCellInitializer>();
        var seenItems = new HashSet<Item>();
        for (int seed = 0; seed < 30; seed++)
        {
            var plan = PlanWithSeed(seed);
            Require(plan.Departs && plan.BuyOrders.Count == 1, $"При зерне {seed} бот должен выбрать дорогу и товар.");
            seenRoads.Add(plan.SelectedPath);
            seenItems.Add(plan.BuyOrders[0].Item);
        }
        Require(seenRoads.Count > 1 && seenItems.Count > 1, "Зерно хода влияет на случайный выбор дороги и товара.");
        Require(JsonUtility.FromJson<CaravanSaveData>("{}").botDifficulty == BotDifficulty.Normal,
            "Старое сохранение получает обычную сложность.");
        var emptyQueue = new TurnQueue(new List<ITrader>(), null);
        var turn = emptyQueue.ProcessTurnCoroutine();
        while (turn.MoveNext()) { }
        Require(emptyQueue.TurnNumber == 1, "Партия без ботов завершает очередь ИИ.");
    }

    private static void CheckDestinationTreasury(List<UnityEngine.Object> objects)
    {
        var origin = CreateRoot(objects).AddComponent<City>();
        var rich = CreateRoot(objects).AddComponent<City>();
        var poor = CreateRoot(objects).AddComponent<City>();
        var toRich = CreatePath(objects, rich, 2);
        var toPoor = CreatePath(objects, poor, 1);
        var trader = CreateRoot(objects).AddComponent<AITrader>();
        var profile = Create<TraderProfile>(objects);
        var goods = new[] { new GoodSnapshot(Create<Item>(objects), "silk"), new GoodSnapshot(Create<Item>(objects), "tea") };
        GoodMarket Market(int sell, int stock = 0, float volatility = 0) =>
            new GoodMarket(new PriceCurve(10, 1, 1000, 0), new PriceCurve(sell, 1, 1000, volatility), stock);
        CitySnapshot Source(int stock, int sell = 5, int firstLength = 1) => new CitySnapshot(origin, 1000,
            new Dictionary<int, GoodMarket> { [0] = Market(sell, stock) },
            new[] { toPoor, toRich }, new[] { poor, rich }, new[] { firstLength, 2 });
        CitySnapshot Buyer(City city, int gold, int price, float volatility = 0) => new CitySnapshot(city, gold,
            new Dictionary<int, GoodMarket> { [0] = Market(price, volatility: volatility), [1] = Market(25) });
        TurnIntent Plan(CitySnapshot from, CitySnapshot first, CitySnapshot second, int silk = 0, int tea = 0,
            int seed = 1, float silkCost = 8)
        {
            var self = new TraderSnapshot(trader, origin, 1000, false, null,
                new Dictionary<int, int> { [0] = silk, [1] = tea }, new Dictionary<int, float> { [0] = silkCost, [1] = 8 }, seed);
            return trader.PlanTurn(new GameSnapshot(new[] { from, first, second }, new[] { self }, goods, 1));
        }

        var source = Source(10);
        var variety = new CitySnapshot(origin, 1000,
            new Dictionary<int, GoodMarket> { [0] = Market(5, 10), [1] = Market(5, 10) },
            new[] { toRich }, new[] { rich }, new[] { 2 });
        var empty = Buyer(poor, 0, 100);
        var limited = Buyer(rich, 55, 20);
        foreach (var difficulty in new[] { BotDifficulty.Easy, BotDifficulty.Normal, BotDifficulty.Hard })
        {
            trader.Initialize(profile, origin, difficulty);
            for (int seed = 0; seed < 10; seed++)
            {
                var plan = Plan(source, empty, limited, seed: seed);
                Require(plan.SelectedPath == toRich && plan.BuyOrders.Count == 1 && plan.BuyOrders[0].Amount == 2,
                    $"{difficulty} выбирает платёжеспособный город и везёт только две единицы по 20 при казне 55.");
                var affordable = Plan(variety, empty, Buyer(rich, 25, 50), seed: seed);
                Require(affordable.BuyOrders.Count == 1 && affordable.BuyOrders[0].Item == goods[1].Item &&
                    affordable.BuyOrders[0].Amount == 1, $"{difficulty} выбирает чай, если на шёлк у города не хватает денег.");
            }
            var broke = Plan(source, empty, Buyer(rich, 19, 20));
            Require(broke.Departs && broke.BuyOrders.Count == 0,
                $"{difficulty} продолжает путь без закупки, если ни один сосед не выкупит даже единицу.");
            var deadEnd = new CitySnapshot(origin, 100, new Dictionary<int, GoodMarket> { [0] = Market(12, 10) });
            var local = Plan(deadEnd, empty, limited, silk: 1);
            Require(!local.Departs && local.SellOrders.Count == 1 && local.BuyOrders.Count == 0,
                $"{difficulty} без дорог может продать товар на месте, но не закупает новый.");
            var shared = Plan(source, empty, limited, tea: 1);
            Require(shared.BuyOrders.Count == 1 && shared.BuyOrders[0].Amount == 1,
                $"{difficulty} после выкупа чая за 25 оставляет на шёлк только 30 монет.");
            var full = Plan(source, empty, limited, silk: 2);
            Require(full.SelectedPath == toRich && full.BuyOrders.Count == 0,
                $"{difficulty} везёт имеющийся груз без докупки, если казны хватает только на него.");
            var falling = Plan(source, empty, Buyer(rich, 70, 40, .25f), silk: 1);
            Require(falling.BuyOrders.Count == 1 && falling.BuyOrders[0].Amount == 1,
                $"{difficulty} учитывает падение цены шёлка с 40 до 30 и может израсходовать казну ровно.");
            var expensiveCargo = Plan(source, empty, Buyer(rich, 70, 20, .4f), silk: 1, silkCost: 18);
            Require(expensiveCargo.SelectedPath == toRich && expensiveCargo.BuyOrders.Count == 0,
                $"{difficulty} не докупает шёлк, если вторая единица уйдёт за 12 при новой средней цене 14.");
            var soldHere = Plan(Source(10, 12), empty, limited, silk: 1);
            Require(soldHere.SellOrders.Count == 1 && soldHere.BuyOrders.Count == 1 && soldHere.BuyOrders[0].Amount == 2,
                $"{difficulty} не вычитает из казны назначения стоимость уже проданного груза.");
        }

        trader.Initialize(profile, origin, BotDifficulty.Hard);
        var equalRoads = Plan(Source(10, firstLength: 2), empty, Buyer(rich, 1000, 20));
        Require(equalRoads.SelectedPath == toRich && equalRoads.BuyOrders.Count == 1 && equalRoads.BuyOrders[0].Amount == 10,
            "При равной длине дорог сложный бот везёт 10 единиц по 20 и игнорирует предложение 100 при пустой казне.");
        var small = Buyer(poor, 30, 30);
        var large = Buyer(rich, 200, 20);
        var profitable = Plan(source, small, large);
        Require(profitable.SelectedPath == toRich && profitable.BuyOrders.Count == 1 && profitable.BuyOrders[0].Amount == 10,
            "На длинной дороге 100 прибыли за две клетки выгоднее 20 за одну клетку на короткой.");
        var cargoOnly = Plan(Source(0), small, large, silk: 10);
        Require(cargoOnly.SelectedPath == toRich && cargoOnly.BuyOrders.Count == 0,
            "При оценке груза сложный бот учитывает только ту часть, которую город сможет выкупить.");
        Require(Plan(source, small, Buyer(rich, 60, 20)).SelectedPath == toPoor,
            "Сложный бот сравнивает прибыль на клетку с учётом доступной казны обоих городов.");
        Debug.Log("AI_TREASURY_CHECKS_PASSED");
    }

    private static void CheckBotPopulation(List<UnityEngine.Object> objects)
    {
        var profile = Create<TraderProfile>(objects);
        var prefab = CreateRoot(objects);
        prefab.AddComponent<AITrader>(); profile.tokenPrefab = prefab;
        var city = CreateRoot(objects).AddComponent<City>();
        var catalog = Create<SaveGameCatalog>(objects);
        catalog.Configure(new[] { new SaveGameCatalog.Entry { id = "bot-profile", asset = profile } });
        AITurnManager CreateManager()
        {
            var created = CreateRoot(objects).AddComponent<AITurnManager>();
            Set(created, "aiProfiles", new[] { profile }); Set(created, "aiStartCities", new[] { city });
            return created;
        }

        // Состав ботов задаёт GameSceneBootstrap через явный вызов Initialize, без Start.
        foreach (int count in new[] { 0, 5 })
        foreach (var difficulty in new[] { BotDifficulty.Easy, BotDifficulty.Normal, BotDifficulty.Hard })
        {
            var manager = CreateManager();
            manager.Initialize(count, difficulty, null);
            foreach (var bot in manager.AiTraders) objects.Add(bot.gameObject);
            Require(manager.IsReady && manager.AiTraders.Count == count && manager.Difficulty == difficulty,
                $"Создание {count} ботов сложности {difficulty}.");
            var saved = new CaravanSaveData(); manager.CaptureSave(saved, catalog);
            var copy = JsonUtility.FromJson<CaravanSaveData>(JsonUtility.ToJson(saved));
            Require(copy.traders.Count == count && copy.botDifficulty == difficulty && manager.MatchesSave(copy, catalog),
                "Количество, сложность и повторяющиеся профили сохраняются без потери идентичности.");
            Require(profile.startGold == 100 && profile.displayName == "Unnamed Trader", "Исходный профиль не изменяется.");
        }

        var inspector = CreateManager();
        inspector.Initialize(-1, BotDifficulty.Normal, null);
        foreach (var bot in inspector.AiTraders) objects.Add(bot.gameObject);
        Require(inspector.AiTraders.Count == 1, "Без запроса меню состав ботов берётся из Inspector.");
        inspector.Initialize(5, BotDifficulty.Hard, null);
        Require(inspector.AiTraders.Count == 1 && inspector.Difficulty == BotDifficulty.Normal,
            "Повторная инициализация не создаёт ботов второй раз.");
    }

    // Явный порядок запуска: прямой запуск сцены начинает партию сам, загрузка из меню ждёт команды.
    private static void CheckSessionStart(List<UnityEngine.Object> objects)
    {
        var flowSingleton = typeof(ApplicationFlow).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var previousFlow = flowSingleton.GetValue(null);
        try
        {
            foreach (bool drivenByMenu in new[] { false, true })
            {
                ApplicationFlow flow = null;
                if (drivenByMenu)
                {
                    flow = CreateRoot(objects).AddComponent<ApplicationFlow>();
                    Set(flow, "<IsLoadingSession>k__BackingField", true);
                }
                flowSingleton.SetValue(null, flow);

                var root = CreateRoot(objects);
                var city = root.AddComponent<City>();
                var game = root.AddComponent<GameManager>();
                var player = root.AddComponent<PlayerToken>();
                Set(player, "startCity", city);
                Set(game, "playerToken", player);
                var arrivals = new List<City>();
                player.OnArrivedAtCity += arrivals.Add;
                var ai = root.AddComponent<AITurnManager>();
                var bootstrap = root.AddComponent<GameSceneBootstrap>();
                Set(bootstrap, "gameManager", game);
                Set(bootstrap, "aiTurnManager", ai);

                Invoke(bootstrap, "Start");
                Require(bootstrap.IsInitialized && ai.IsReady && ai.AiTraders.Count == 0,
                    "Bootstrap создаёт ботов до начала партии.");
                if (drivenByMenu)
                {
                    Require(!bootstrap.IsSessionStarted && game.TurnNumber == 0 && arrivals.Count == 0,
                        "При загрузке из меню bootstrap ждёт команды и не начинает партию сам.");
                    bootstrap.BeginNewGame();
                }
                Require(bootstrap.IsSessionStarted && game.TurnNumber == 1 && game.State == GameState.InCity &&
                    arrivals.Count == 1 && arrivals[0] == city, "Новая партия: первый ход и одно прибытие в стартовый город.");
                bool rejected = false;
                try { bootstrap.BeginNewGame(); }
                catch (InvalidOperationException) { rejected = true; }
                Require(rejected && game.TurnNumber == 1 && arrivals.Count == 1, "Повторный старт партии запрещён.");
            }
        }
        finally { flowSingleton.SetValue(null, previousFlow); }
    }

    // Вариант А: за дорогу соревнуются только выезды, бот в пути едет всегда.
    private static void CheckDepartureClaims(List<UnityEngine.Object> objects)
    {
        var root = CreateRoot(objects);
        var city = root.AddComponent<City>();
        var source = Create<CityData>(objects);
        Set(city, "sourceData", source);
        city.InitRuntimeData();
        objects.Add(city.RuntimeData);
        var road = CreateRoot(objects).AddComponent<PathCellInitializer>();
        var other = CreateRoot(objects).AddComponent<PathCellInitializer>();
        var first = new RouteTrader("first", road, departs: true);
        var travelling = new RouteTrader("travelling", road, departs: false);
        var late = new RouteTrader("late", road, departs: true);
        var elsewhere = new RouteTrader("elsewhere", other, departs: true);
        var queue = new TurnQueue(new List<ITrader> { first, travelling, late, elsewhere }, CreateEconomy(root, city));
        Drain(queue.ProcessTurnCoroutine());
        Require(first.MovedOn == road && travelling.MovedOn == road,
            "Бот в пути продолжает движение, даже если на его дорогу выезжает другой.");
        Require(late.Moved && late.MovedOn == null, "Второй выезд на ту же дорогу в этом ходу блокируется.");
        Require(elsewhere.MovedOn == other, "Выезд на другую дорогу не блокируется.");
    }

    // Одинаковая партия стоит игроку без торга и карт и боту одинаково: общая ценовая кривая MarketPricing.
    private static void CheckMarketParity(List<UnityEngine.Object> objects)
    {
        var modifiers = typeof(TradeCardModifiers).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var previousModifiers = modifiers.GetValue(null);
        try
        {
            modifiers.SetValue(null, null);
            var item = Create<Item>(objects);
            item.itemName = "Товар паритета";
            item.weight = 1;
            CityData.CityItem Row() => new CityData.CityItem { item = item, stock = 100, baseBuyPrice = 10, currentBuyPrice = 10,
                baseSellPrice = 10, currentSellPrice = 10, minBuyPrice = 1, maxBuyPrice = 1000, minSellPrice = 1,
                maxSellPrice = 1000, volatility = .02f };
            var playerMarket = Create<CityData>(objects);
            playerMarket.cityGold = 100000;
            var playerRow = Row();
            playerMarket.items.Add(playerRow);

            var root = CreateRoot(objects);
            var source = Create<CityData>(objects);
            source.cityGold = 100000;
            source.items.Add(Row());
            var city = root.AddComponent<City>();
            Set(city, "sourceData", source);
            city.InitRuntimeData();
            objects.Add(city.RuntimeData);
            var economy = CreateEconomy(root, city);
            var botRow = city.RuntimeData.items[0];

            var stats = CreateStats(root, objects);
            stats.ModifyBargain(-stats.Bargain);
            stats.ModifyCapacity(1000);
            var inventory = root.AddComponent<PlayerInventory>();
            Set(inventory, "playerStats", stats);
            inventory.Money = 100000;
            var profile = Create<TraderProfile>(objects);
            profile.startGold = 100000;
            var trader = CreateRoot(objects).AddComponent<AITrader>();
            trader.Initialize(profile, city);

            Require(TradeTransactionHandler.ProcessBuyTransaction(playerRow, 30, playerMarket, inventory, stats, out int playerCost),
                "Игрок покупает партию.");
            int gold = trader.Gold;
            economy.Buy(city, item, 30, trader);
            Require(gold - trader.Gold == playerCost && playerCost > 300 && trader.Inventory.GetAmount(item) == 30 &&
                botRow.stock == playerRow.stock && botRow.currentBuyPrice == playerRow.currentBuyPrice &&
                botRow.currentSellPrice == playerRow.currentSellPrice,
                $"Партия из 30 единиц стоит игроку и боту одинаково и дорожает с каждой единицей: игрок {playerCost}, бот {gold - trader.Gold}.");
            Require(Mathf.Approximately(trader.GetAveragePurchasePrice(item), playerCost / 30f),
                "Средняя цена покупки бота равна стоимости партии на количество.");

            Require(TradeTransactionHandler.ProcessSellTransaction(playerRow, 30, playerMarket, inventory, stats, out int playerRevenue),
                "Игрок продаёт партию.");
            gold = trader.Gold;
            economy.Sell(city, item, 100, trader);
            Require(trader.Gold - gold == playerRevenue && trader.Inventory.GetAmount(item) == 0 &&
                botRow.stock == playerRow.stock && botRow.currentSellPrice == playerRow.currentSellPrice,
                $"Продажа партии приносит игроку и боту одинаково, бот продаёт не больше груза: игрок {playerRevenue}, бот {trader.Gold - gold}.");

            var poor = Create<TraderProfile>(objects);
            poor.startGold = MarketPricing.QuoteBuy(MarketPricing.BuyCurve(botRow), 5);
            var small = CreateRoot(objects).AddComponent<AITrader>();
            small.Initialize(poor, city);
            economy.Buy(city, item, 30, small);
            Require(small.Inventory.GetAmount(item) == 5 && small.Gold == 0, "При нехватке денег бот покупает столько, сколько может.");
            var limited = CreateRoot(objects).AddComponent<AITrader>();
            limited.Initialize(profile, city);
            int limit = MarketPricing.QuoteBuy(MarketPricing.BuyCurve(botRow), 4);
            economy.Buy(city, item, 30, limited, limit);
            Require(limited.Inventory.GetAmount(item) == 4 && profile.startGold - limited.Gold == limit,
                "Бот не тратит больше бюджета из заявки, даже если цена выросла после снимка.");
            city.RuntimeData.cityGold = MarketPricing.QuoteSell(MarketPricing.SellCurve(botRow), 2);
            economy.Sell(city, item, 5, small);
            Require(small.Inventory.GetAmount(item) == 3 && city.RuntimeData.cityGold == 0,
                "Бот продаёт столько, сколько город может оплатить.");
        }
        finally { modifiers.SetValue(null, previousModifiers); }
    }

    private static void CheckTurnSequence(List<UnityEngine.Object> objects)
    {
        var root = CreateRoot(objects);
        var city = root.AddComponent<City>();
        var source = Create<CityData>(objects);
        Set(city, "sourceData", source);
        city.InitRuntimeData();
        objects.Add(city.RuntimeData);
        var economy = CreateEconomy(root, city);
        var trace = new List<string>();
        // Инициативы намеренно обратны очереди: они не должны влиять на порядок.
        var first = new CheckTrader("first", 1, city, trace);
        var second = new CheckTrader("second", 100, city, trace);
        var queue = new TurnQueue(new List<ITrader> { first, second }, economy);
        var aiManager = root.AddComponent<AITurnManager>();
        Set(aiManager, "_turnQueue", queue);
        var singleton = typeof(AITurnManager).GetField("<Instance>k__BackingField",
            BindingFlags.Static | BindingFlags.NonPublic);
        var previousInstance = singleton.GetValue(null);
        try
        {
            singleton.SetValue(null, aiManager);
            var game = root.AddComponent<GameManager>();
            var player = root.AddComponent<PlayerToken>();
            var controller = root.AddComponent<PathController>();
            controller.SetTokenObject(CreateRoot(objects));
            Set(player, "pathController", controller);
            Set(game, "playerToken", player);
            player.OnStepCompleted += () => trace.Add("player.step");
            player.OnArrivedAtCity += _ => trace.Add("player.city");
            var oldPath = CreatePath(objects, city, 2);
            var newPath = CreatePath(objects, city, 2);
            Invoke(game, "StartTurn");
            game.OnPathSelected(oldPath);
            Require(game.TurnNumber == 1 && game.State == GameState.DrawingCard,
                "Первый личный ход должен привести на первую клетку.");
            Require(!game.TrySelectPath(newPath) && controller.CurrentPath == oldPath && game.State == GameState.DrawingCard,
                "Выбор пути вне города отклоняется: панель города должна остаться открытой.");
            trace.Clear();
            Drain((IEnumerator)Invoke(game, "AdvanceTurnOrder"));
            Require(string.Join(",", trace) ==
                "first.trade,first.move.start,first.move.end,second.trade,second.move.start,second.move.end,player.step",
                "Игрок должен двигаться после всех AI, каждый AI должен завершить движение до следующего.");
            Require(game.TurnNumber == 2 && game.State == GameState.DrawingCard,
                "Следующий личный ход должен привести на последнюю клетку старого пути.");
            trace.Clear();
            Drain((IEnumerator)Invoke(game, "AdvanceTurnOrder"));
            Require(trace[trace.Count - 1] == "player.city" && trace.Count == 7 &&
                game.State == GameState.InCity && game.TurnNumber == 3,
                "Вход в город должен происходить после AI в начале третьего личного хода.");
            game.OnPathSelected(newPath);
            Require(game.State == GameState.DrawingCard && game.TurnNumber == 3 &&
                trace[trace.Count - 1] == "player.step" && controller.CurrentPath == newPath,
                "Выход на первую клетку нового пути должен продолжать тот же ход с городом.");

            var trader = root.AddComponent<AITrader>();
            trader.Initialize(Create<TraderProfile>(objects), city);
            var aiController = (PathController)typeof(AITrader).GetField("_pathController",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(trader);
            aiController.SetTokenObject(CreateRoot(objects));
            aiController.SetPath(oldPath);
            aiController.Step();
            aiController.Step();
            var stateField = typeof(AITrader).GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance);
            stateField.SetValue(trader, Enum.Parse(stateField.FieldType, "OnPath"));
            trader.PrepareTurn();
            Require(trader.CurrentCity == city && !aiController.HasActivePath,
                "AI должен бесплатно войти с последней клетки в город перед планированием нового шага.");
        }
        finally
        {
            singleton.SetValue(null, previousInstance);
        }
    }

    private static void CheckEncounterPhases(List<UnityEngine.Object> objects)
    {
        var root = CreateRoot(objects);
        var game = root.AddComponent<GameManager>();
        var cards = root.AddComponent<CardManager>();
        var battle = root.AddComponent<BattleManager>();
        var hand = root.AddComponent<HandManager>();
        var effects = root.AddComponent<ShadowEffectManager>();
        var inventory = root.AddComponent<PlayerInventory>();
        var team = root.AddComponent<TeamSystem>();
        var stats = CreateStats(root, objects);
        Set(inventory, "playerStats", stats);
        Set(team, "playerInventory", inventory);
        Set(team, "playerStats", stats);
        Set(effects, "playerInventory", inventory);
        Set(effects, "playerStats", stats);
        Set(game, "cardManager", cards);
        Set(game, "battleManager", battle);
        Set(game, "handManager", hand);
        Set(game, "shadowEffectManager", effects);
        Set(game, "diceSystem", root.AddComponent<DiceSystem>());
        Set(battle, "teamSystem", team);
        var battleUI = root.AddComponent<BattleUIManager>();
        Set(battle, "uiManager", battleUI);
        var continueObject = new GameObject("Продолжить", typeof(RectTransform), typeof(UnityEngine.UI.Button));
        continueObject.transform.SetParent(root.transform, false);
        var continueButton = continueObject.GetComponent<UnityEngine.UI.Button>();
        var labelObject = new GameObject("Подпись", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
        labelObject.transform.SetParent(continueObject.transform, false);
        var continueLabel = labelObject.GetComponent<TMPro.TextMeshProUGUI>();
        Set(battleUI, "endTurnButton", continueButton);
        var drawObject = new GameObject("Вытянуть карту", typeof(RectTransform), typeof(UnityEngine.UI.Button));
        drawObject.transform.SetParent(root.transform, false);
        var sharedDrawButton = drawObject.GetComponent<UnityEngine.UI.Button>();
        Set(game, "drawCardButton", sharedDrawButton);
        Set(battleUI, "diceButton", sharedDrawButton);
        Set(hand, "battleManager", battle);
        Set(hand, "effectManager", effects);
        Set(hand, "playerInventory", inventory);
        Set(cards, "gameManager", game);
        Set(cards, "battleManager", battle);
        Set(cards, "effectManager", effects);

        var gameInstance = typeof(GameManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var handInstance = typeof(HandManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var cardInstance = typeof(CardManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var oldGame = gameInstance.GetValue(null);
        var oldHand = handInstance.GetValue(null);
        var oldCards = cardInstance.GetValue(null);
        try
        {
            gameInstance.SetValue(null, game);
            handInstance.SetValue(null, hand);
            cardInstance.SetValue(null, cards);
            Invoke(game, "Subscribe");
            var bonus = Create<HandCardData>(objects);
            bonus.effectType = HandCardData.CardEffectType.AddBonus;
            bonus.value = 3;
            bonus.playTiming = HandCardData.PlayTiming.BeforeBattle;
            var debuff = Create<HandCardData>(objects);
            debuff.effectType = HandCardData.CardEffectType.EnemyAttackDebuff;
            debuff.value = 4;
            debuff.playTiming = HandCardData.PlayTiming.DuringBattle;
            var reroll = Create<HandCardData>(objects);
            reroll.effectType = HandCardData.CardEffectType.Reroll;
            reroll.playTiming = HandCardData.PlayTiming.DuringBattle;
            var oath = Create<HandCardData>(objects);
            oath.effectType = HandCardData.CardEffectType.BattlePenaltyReduce;
            oath.value = 40;
            oath.playTiming = HandCardData.PlayTiming.AfterBattle;
            var reward = Create<HandCardData>(objects);
            reward.effectType = HandCardData.CardEffectType.GoldBoost;
            reward.playTiming = HandCardData.PlayTiming.AfterBattle;
            Set(hand, "rewardPool", new List<HandCardData> { reward });
            var enemy = Create<BattleCardData>(objects);
            enemy.requiredAttack = 100;
            enemy.penaltyMoney = -100;
            enemy.rewardMoney = 50;
            Set(cards, "allBattleCards", new List<BattleCardData> { enemy });
            Invoke(cards, "RebuildDeck");
            Invoke(game, "StartTurn");
            inventory.Money = 1000;
            hand.AddCard(bonus);
            hand.AddCard(debuff);
            hand.AddCard(reroll);
            hand.AddCard(oath);
            typeof(GameManager).GetMethod("SetState", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(game, new object[] { GameState.DrawingCard });
            Require(sharedDrawButton.gameObject.activeSelf,
                "Общая со старым кубиком кнопка вытягивания должна оставаться видимой в DrawingCard.");
            Invoke(game, "OnDrawCardButtonPressed");
            Require(!sharedDrawButton.gameObject.activeSelf, "Кнопка вытягивания скрывается во время встречи.");
            Require(continueButton.gameObject.activeSelf && continueLabel.text == "Начать битву",
                "Раскрытие должно показывать кнопку начала подготовки к битве.");
            var handPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/HandCard.prefab");
            Require(handPrefab != null, "Игровой префаб руки должен существовать.");
            var handView = UnityEngine.Object.Instantiate(handPrefab, root.transform);
            var slot = handView.GetComponent<CardSlotUI>();
            slot.Setup(bonus, 0);
            var useButton = (UnityEngine.UI.Button)typeof(CardSlotUI).GetField("useButton",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(slot);
            Require(useButton != null && useButton.interactable, "Подходящая карта должна быть доступна в префабе руки.");
            Require(game.State == GameState.PreparingEncounter && !battle.HasDiceRoll,
                "Раскрытие боя должно остановиться на подготовке без броска.");
            Require(hand.CanUseCard(0) && !hand.CanUseCard(1) && !hand.CanUseCard(2) && !hand.CanUseCard(3),
                "Подготовка допускает только метку перед битвой.");
            hand.UseCard(1);
            Require(HandCount(hand) == 4, "Запрещённая карта не расходуется.");
            hand.UseCard(0);
            game.AdvancePhase();
            Require(game.State == GameState.InBattle && battle.HasDiceRoll && game.TurnNumber == 1,
                "После подготовки бой остаётся открытым для карт во время битвы.");
            hand.UseCard(0);
            hand.UseCard(0);
            Require((int)typeof(BattleManager).GetField("_enemyDebuff", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(battle) == 4, "Переброс не отменяет ослабление врага.");
            slot.Setup(oath, 0);
            Require(!useButton.interactable && continueLabel.text == "Завершить бой",
                "Во время боя карта после битвы должна быть выключена, а кнопка — завершать бой.");
            Require(!hand.CanUseCard(0), "Клятва Пути недоступна до результата боя.");
            game.AdvancePhase();
            Require(game.State == GameState.PostEncounter && battle.IsDefeat && inventory.Money == 1000,
                "Поражение открывает посткомбат до списания штрафа.");
            slot.Setup(oath, 0);
            Require(useButton.interactable && continueLabel.text == "Завершить ход",
                "Посткомбат должен включать карту после поражения и кнопку завершения хода.");
            hand.UseCard(0);
            Require(HandCount(hand) == 0, "Карта после поражения должна расходоваться.");
            Invoke(game, "CompleteEncounter");
            Require(inventory.Money == 940 && game.State == GameState.EndingTurn && game.TurnNumber == 1,
                "После посткомбата штраф 100 должен уменьшиться до 60.");
            battle.SettleBattle();
            Require(inventory.Money == 940, "Повторный расчёт не списывает штраф.");
            cards.HideEventCard();

            // Проверяем устойчивость ослабления и бонуса на исходе, а не только в полях.
            enemy.requiredAttack = team.GetTotalAttack() + 10;
            cards.DrawCard();
            hand.AddCard(bonus);
            hand.UseCard(0);
            game.AdvancePhase();
            hand.AddCard(debuff);
            hand.UseCard(0);
            game.OnDiceRolled(3);
            game.AdvancePhase();
            Require(!battle.IsDefeat && inventory.Money == 990,
                "Бонус подготовки +3 и ослабление -4 должны сохраниться до победы.");
            battle.FinalizeBattle();
            Require(inventory.Money == 990, "Повторная финализация не выдаёт награду.");
            hand.AddCard(oath);
            Require(!hand.CanUseCard(1), "Снижение штрафа нельзя тратить после победы.");
            Invoke(game, "CompleteEncounter");
            Set(hand, "currentHand", new List<HandCardData>());
            cards.HideEventCard();

            var shadow = Create<ShadowCardData>(objects);
            shadow.effectType = ShadowEffectType.Money;
            shadow.value = 20;
            Set(cards, "allBattleCards", new List<BattleCardData>());
            Set(cards, "allShadowCards", new List<ShadowCardData> { shadow });
            Invoke(cards, "RebuildDeck");
            cards.DrawCard();
            Require(game.State == GameState.PreparingEncounter && inventory.Money == 990,
                "Событие не применяется на раскрытии.");
            game.OnDiceRolled(6);
            Require(game.State == GameState.PreparingEncounter, "Посторонний бросок не пропускает подготовку события.");
            game.AdvancePhase();
            Require(game.State == GameState.ResolvingEvent && inventory.Money == 990,
                "Окно во время события должно предшествовать эффекту.");
            var eventCard = Create<HandCardData>(objects);
            eventCard.effectType = HandCardData.CardEffectType.GoldBoost;
            eventCard.playTiming = HandCardData.PlayTiming.DuringEvent;
            hand.AddCard(eventCard);
            Require(hand.CanUseCard(0), "Метка во время события разрешена в ResolvingEvent.");
            hand.UseCard(0);
            game.CompleteEventPhase();
            Require(game.State == GameState.PostEncounter && inventory.Money == 1010,
                "Применение события должно открыть постфазу.");
            cards.ResolveCurrentEvent();
            Require(inventory.Money == 1010, "Событие применяется один раз.");
            eventCard.playTiming = HandCardData.PlayTiming.AfterEvent;
            hand.AddCard(eventCard);
            Require(hand.CanUseCard(0), "Метка после события разрешена в постфазе.");
            hand.UseCard(0);
            Invoke(game, "CompleteEncounter");
            cards.HideEventCard();

            var cancel = Create<HandCardData>(objects);
            cancel.effectType = HandCardData.CardEffectType.CancelCard;
            cancel.playTiming = HandCardData.PlayTiming.BeforeEvent | HandCardData.PlayTiming.DuringEvent;
            for (int i = 0; i < 2; i++)
            {
                cards.DrawCard();
                if (i == 1) game.AdvancePhase();
                hand.AddCard(cancel);
                hand.UseCard(0);
                Require(game.State == GameState.PostEncounter && inventory.Money == 1010,
                    "Отмена в подготовке или событии должна открыть постфазу без эффекта.");
                cards.ResolveCurrentEvent();
                Require(inventory.Money == 1010, "Отменённое событие нельзя применить прямым вызовом.");
                Invoke(game, "CompleteEncounter");
                cards.HideEventCard();
            }

            Set(cards, "allShadowCards", new List<ShadowCardData>());
            Set(cards, "allBattleCards", new List<BattleCardData> { enemy });
            Invoke(cards, "RebuildDeck");
            var escape = Create<HandCardData>(objects);
            escape.effectType = HandCardData.CardEffectType.EscapeBattle;
            escape.playTiming = HandCardData.PlayTiming.BeforeBattle | HandCardData.PlayTiming.DuringBattle;
            for (int i = 0; i < 2; i++)
            {
                cards.DrawCard();
                if (i == 1) game.AdvancePhase();
                hand.AddCard(escape);
                hand.UseCard(0);
                Require(game.State == GameState.PostEncounter && !battle.IsActive && inventory.Money == 1010,
                    "Побег до или во время битвы должен открыть посткомбат без выплат.");
                Invoke(game, "CompleteEncounter");
                cards.HideEventCard();
            }

            cards.DrawCard();
            var encounter = (GameEncounterController)typeof(GameManager)
                .GetField("_encounter", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            encounter.RestoreState(true);
            foreach (var effect in new[] { HandCardData.CardEffectType.ChooseDice, (HandCardData.CardEffectType)7 })
            {
                var legacy = Create<HandCardData>(objects);
                legacy.effectType = effect;
                legacy.playTiming = HandCardData.PlayTiming.BeforeBattle;
                Set(hand, "currentHand", new List<HandCardData> { legacy });
                Require(!hand.CanUseCard(0), "Старый выбор кубика и удалённый номер эффекта недоступны.");
                hand.UseCard(0);
                Require(hand.CardCount == 1, "Отключённая карта не расходуется.");
            }
            Set(hand, "currentHand", new List<HandCardData>());
            cards.CancelCurrentCard();
            Require(game.State == GameState.PostEncounter && !encounter.PendingBattle,
                "Отмена встречи очищает состояние боя.");
            Invoke(game, "CompleteEncounter");
            cards.HideEventCard();
            Require(inventory.Money == 1010 && game.TurnNumber == 1,
                "Отменённый бой не списывает штраф и не начинает новый личный ход.");

            cards.DrawCard(() => false);
            Require(game.State == GameState.PostEncounter && cards.CurrentCard == null,
                "Несостоявшееся вытягивание разрешает завершение через постфазу.");
        }
        finally
        {
            Invoke(game, "Unsubscribe");
            gameInstance.SetValue(null, oldGame);
            handInstance.SetValue(null, oldHand);
            cardInstance.SetValue(null, oldCards);
        }
    }

    private static int HandCount(HandManager hand) =>
        ((List<HandCardData>)typeof(HandManager).GetField("currentHand", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(hand)).Count;

    private static PathCellInitializer CreatePath(List<UnityEngine.Object> objects, City city, int count)
    {
        var root = CreateRoot(objects);
        var path = root.AddComponent<PathCellInitializer>();
        Set(path, "finishCity", city);
        for (int i = 0; i < count; i++)
        {
            var cell = new GameObject("Cell");
            cell.transform.SetParent(root.transform);
            cell.AddComponent<Cell>();
        }
        return path;
    }

    private static object Invoke(object target, string method) => target.GetType()
        .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);

    private static void Drain(IEnumerator routine)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(routine);
        int iterations = 0;
        while (stack.Count > 0)
        {
            Require(++iterations < 10000, "Корутина не завершилась.");
            var current = stack.Peek();
            if (!current.MoveNext())
            {
                (current as IDisposable)?.Dispose();
                stack.Pop();
            }
            else if (current.Current is IEnumerator nested) stack.Push(nested);
            else System.Threading.Thread.Sleep(1);
        }
    }

    // Торговец с заранее заданной дорогой: выезжает из города или уже едет по ней.
    private sealed class RouteTrader : ITrader
    {
        private readonly PathCellInitializer _road;
        private readonly bool _departs;
        public bool Moved { get; private set; }
        public PathCellInitializer MovedOn { get; private set; }
        public string DisplayName { get; }
        public int Initiative => 0;
        public int Gold => 0;
        public City CurrentCity => null;
        public event Action<ITrader, City> OnArrivedAtCity { add { } remove { } }
        public event Action<ITrader, PathCellInitializer> OnPathBlocked { add { } remove { } }

        public RouteTrader(string name, PathCellInitializer road, bool departs)
        {
            DisplayName = name;
            _road = road;
            _departs = departs;
        }
        public TurnIntent PlanTurn(GameSnapshot snapshot) =>
            new TurnIntent { Trader = this, SelectedPath = _road, Departs = _departs };
        public void ExecuteTrade(TurnIntent intent, WorldEconomy economy) { }
        public IEnumerator ExecuteMovement(TurnIntent intent)
        {
            Moved = true;
            MovedOn = intent.SelectedPath;
            yield break;
        }
    }

    private sealed class CheckTrader : ITrader
    {
        public string DisplayName { get; }
        public int Initiative { get; }
        public int Gold => 100;
        public City CurrentCity { get; }
        private readonly List<string> _trace;
        public event Action<ITrader, City> OnArrivedAtCity { add { } remove { } }
        public event Action<ITrader, PathCellInitializer> OnPathBlocked { add { } remove { } }

        public CheckTrader(string name, int initiative, City city, List<string> trace)
        {
            DisplayName = name;
            Initiative = initiative;
            CurrentCity = city;
            _trace = trace;
        }
        public TurnIntent PlanTurn(GameSnapshot snapshot) => new TurnIntent { Trader = this };
        public void ExecuteTrade(TurnIntent intent, WorldEconomy economy) => _trace.Add(DisplayName + ".trade");
        public IEnumerator ExecuteMovement(TurnIntent intent)
        {
            _trace.Add(DisplayName + ".move.start");
            yield return null;
            _trace.Add(DisplayName + ".move.end");
        }
    }
    // Характеристики партии — компонент со стартовыми значениями по умолчанию (10/1/50).
    private static PlayerStats CreateStats(GameObject root, List<UnityEngine.Object> objects)
    {
        var stats = root.AddComponent<PlayerStats>();
        stats.Configure(Create<PlayerStatsConfig>(objects));
        return stats;
    }

    private static T Create<T>(List<UnityEngine.Object> objects) where T : ScriptableObject
    {
        var obj = ScriptableObject.CreateInstance<T>();
        objects.Add(obj);
        return obj;
    }

    // Экономика ИИ получает города только через CityManager, как в игровой сцене.
    private static WorldEconomy CreateEconomy(GameObject root, params City[] markets)
    {
        var cities = root.AddComponent<CityManager>();
        Set(cities, "allCities", new List<City>(markets));
        var economy = root.AddComponent<WorldEconomy>();
        Set(economy, "cityManager", cities);
        return economy;
    }

    private static GameObject CreateRoot(List<UnityEngine.Object> objects)
    {
        var root = new GameObject("CardSystemChecks");
        root.SetActive(false);
        objects.Add(root);
        return root;
    }

    private static void Set(object target, string field, object value)
        => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
