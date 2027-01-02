using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

public static partial class CardSystemChecks
{
    private static void CheckTradeCompetition(List<Object> objects)
    {
        var item = Create<Item>(objects);
        item.itemName = "Шёлк";
        var profile = Create<TraderProfile>(objects);
        profile.startGold = 1000;
        City Market(int stock, int gold = 1000, int sell = 5, float volatility = 0)
        {
            var data = Create<CityData>(objects);
            data.cityGold = gold;
            data.items.Add(new CityData.CityItem
            {
                item = item, stock = stock, baseBuyPrice = 10, currentBuyPrice = 10,
                baseSellPrice = sell, currentSellPrice = sell, volatility = volatility,
                minBuyPrice = 1, minSellPrice = 1, maxBuyPrice = 1000, maxSellPrice = 1000
            });
            var city = CreateRoot(objects).AddComponent<City>();
            Set(city, "sourceData", data);
            city.InitRuntimeData();
            objects.Add(city.RuntimeData);
            return city;
        }
        AITrader Bot(City city, BotDifficulty level = BotDifficulty.Hard)
        {
            var bot = CreateRoot(objects).AddComponent<AITrader>();
            bot.Initialize(profile, city, level);
            return bot;
        }
        PathCellInitializer Road(City from, City to, int length)
        {
            var path = CreatePath(objects, to, length);
            from.Paths.Add(path);
            return path;
        }
        WorldEconomy Economy(params City[] cities) => CreateEconomy(CreateRoot(objects), cities);
        TurnQueue Queue(WorldEconomy economy, params AITrader[] bots) =>
            new TurnQueue(new List<ITrader>(bots), economy);

        var singleton = typeof(AITurnManager).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        var previous = singleton.GetValue(null);
        try
        {
            singleton.SetValue(null, CreateRoot(objects).AddComponent<AITurnManager>());
            foreach (var level in new[] { BotDifficulty.Easy, BotDifficulty.Normal, BotDifficulty.Hard })
            {
                // Разные дороги, один срок прибытия и общий бюджет назначения.
                var left = Market(4);
                var right = Market(4);
                var buyer = Market(0, 100, 20);
                Road(left, buyer, 1);
                Road(right, buyer, 1);
                var first = Bot(left, level);
                var second = Bot(right, level);
                var queue = Queue(Economy(left, right, buyer), first, second);
                Drain(queue.ProcessTurnCoroutine());
                Require(first.Inventory.GetAmount(item) == 4 && second.Inventory.GetAmount(item) == 1 &&
                    buyer.RuntimeData.cityGold == 100 && buyer.RuntimeData.items[0].stock == 0,
                    $"{level} распределяет спрос по очереди и не списывает казну до прибытия.");
                Drain(queue.ProcessTurnCoroutine());
                Require(first.Gold == 1040 && second.Gold == 990 && buyer.RuntimeData.cityGold == 20 &&
                    second.CurrentCity == buyer && second.CityVisitTurn == 3 && second.Inventory.GetAmount(item) == 1,
                    $"{level} при равной инициативе второй бот ждёт в городе со своим грузом.");
                Drain(queue.ProcessTurnCoroutine());
                Require(first.Gold == 1040 && second.Gold == 1010 && buyer.RuntimeData.cityGold == 0 &&
                    buyer.RuntimeData.items[0].stock == 5 && first.Inventory.GetAmount(item) == 0 && second.Inventory.GetAmount(item) == 0,
                    $"{level} выкупает ровно пять единиц при казне 100 и цене 20.");

                // Занят единственный выезд. Местная продажа остаётся доступной.
                var start = Market(20);
                var end = Market(0, 100, 20);
                var path = Road(start, end, 2);
                var leader = Bot(start, level);
                var waiting = Bot(start, level);
                waiting.AddPurchase(item, 1, 1);
                int blocked = 0;
                waiting.OnPathBlocked += (_, road) => { if (road == path) blocked++; };
                Drain(Queue(Economy(start, end), leader, waiting).ProcessTurnCoroutine());
                Require(leader.ChosenPath == path && !waiting.IsOnPath && blocked == 1 &&
                    waiting.Gold == 1005 && waiting.Inventory.GetAmount(item) == 0 && start.RuntimeData.items[0].stock == 16,
                    $"{level} при занятой дороге продаёт груз на месте и не закупается.");
            }

            // Преимущество второго бота меняет и прогноз, и фактический ход торговли.
            var west = Market(4);
            var east = Market(4);
            var north = Market(4);
            var port = Market(0, 100, 20);
            Road(west, port, 1);
            Road(east, port, 1);
            Road(north, port, 2);
            var regular = Bot(west);
            profile.initiative = 6;
            var priority = Bot(east);
            profile.initiative = 9;
            var later = Bot(north);
            profile.initiative = 5;
            var line = Queue(Economy(west, east, north, port), regular, priority, later);
            Drain(line.ProcessTurnCoroutine());
            Require(regular.Inventory.GetAmount(item) == 1 && priority.Inventory.GetAmount(item) == 4 &&
                later.Inventory.GetAmount(item) == 0, "Поставки распределяются по времени и инициативе.");
            Drain(line.ProcessTurnCoroutine());
            Require(priority.Gold == 1040 && regular.CityVisitTurn == 3 && regular.Gold == 990 &&
                port.RuntimeData.cityGold == 20, "Старший по инициативе торгует первым независимо от места бота.");
            Drain(line.ProcessTurnCoroutine());
            Require(regular.Gold == 1010 && later.CityVisitTurn == 4 && port.RuntimeData.cityGold == 0,
                "Новый караван с большей инициативой не обходит уже ожидающего.");

            // Запас и выезды общие. Второму боту остаётся одна единица на другой маршрут.
            var source = Market(6);
            var main = Market(0, 100, 20);
            var other = Market(0, 1000, 15);
            var preferred = Road(source, main, 1);
            var alternate = Road(source, other, 1);
            var a = Bot(source);
            var b = Bot(source);
            var initial = Economy(source, main, other).TakeSnapshot(new[] { a });
            var reserved = new GameSnapshot(initial.Cities, initial.Traders, initial.Goods, 1,
                waitingPlayers: new[] { (main, 1) });
            Require(a.PlanTurn(initial).SelectedPath == preferred && a.PlanTurn(reserved).SelectedPath == alternate,
                "Ожидающий игрок увеличивает срок рейса, и боту выгоднее уехать в свободный город.");
            Drain(Queue(Economy(source, main, other), a, b).ProcessTurnCoroutine());
            Require(a.ChosenPath == preferred && a.Inventory.GetAmount(item) == 5 &&
                b.ChosenPath == alternate && b.Inventory.GetAmount(item) == 1 && source.RuntimeData.items[0].stock == 0,
                "Второй бот выезжает по свободной дороге с остатком товара.");

            var rising = Market(20, volatility: .5f);
            var high = Market(0, 80, 40);
            var low = Market(0, 100, 20);
            Road(rising, high, 1);
            var free = Road(rising, low, 1);
            var early = Bot(rising);
            var late = Bot(rising);
            Drain(Queue(Economy(rising, high, low), early, late).ProcessTurnCoroutine());
            Require(early.Inventory.GetAmount(item) == 2 && late.ChosenPath == free &&
                late.Inventory.GetAmount(item) == 0 && late.Gold == 1000,
                "После покупок по 10 и 15 следующая единица уже дороже цены выкупа на свободной дороге.");

            // Поздний в очереди прибывает раньше. Дальний караван меняет направление.
            var far = Market(5);
            var near = Market(5);
            var target = Market(0, 100, 20);
            var spare = Market(0, 1000, 12);
            Road(far, target, 3);
            var diversion = Road(far, spare, 1);
            var shortcut = Road(near, target, 1);
            var slow = Bot(far);
            var fast = Bot(near);
            Drain(Queue(Economy(far, near, target, spare), slow, fast).ProcessTurnCoroutine());
            Require(slow.ChosenPath == diversion && fast.ChosenPath == shortcut && fast.Inventory.GetAmount(item) == 5,
                "Короткий рейс позднего бота опережает длинный рейс первого.");

            // Бот уже в пути. На следующем ходу он будет в двух шагах от продажи за 40.
            var distant = Market(1);
            var next = Market(10);
            var declining = Market(0, 70, 40, .25f);
            declining.RuntimeData.items[0].regenRate = 0;
            Road(distant, declining, 3);
            Road(next, declining, 3);
            var travelling = Bot(distant);
            var newcomer = Bot(next);
            var world = Economy(distant, next, declining);
            Drain(Queue(world, travelling).ProcessTurnCoroutine());
            var snap = world.TakeSnapshot(new[] { newcomer, travelling });
            Require(snap.GetTrader(travelling).TurnsToArrival == 2 && snap.GetTrader(travelling).Destination == declining,
                "Снимок хранит остаток пути после первого шага.");
            TurnIntent Plan(GameSnapshot state) => Task.Run(() => newcomer.PlanTurn(state)).GetAwaiter().GetResult();
            var after = Plan(snap);
            Require(after.BuyOrders.Count == 1 && after.BuyOrders[0].Amount == 1,
                "После более ранней поставки остаётся 30 монет на одну единицу по сниженной цене.");
            declining.RuntimeData.items[0].regenRate = .1f;
            Require(Plan(world.TakeSnapshot(new[] { newcomer, travelling })).BuyOrders.Count == 0,
                "За шаг после поставки цена восстановится до 31, на выкуп у города останется только 30.");
            declining.RuntimeData.cityGold = 71;
            var oneStep = world.TakeSnapshot(new[] { newcomer, travelling });
            var twoSteps = new GameSnapshot(oneStep.Cities, oneStep.Traders, oneStep.Goods, oneStep.TurnNumber, 2);
            Require(Plan(oneStep).BuyOrders.Count == 1 && Plan(twoSteps).BuyOrders.Count == 0,
                "За два шага игроков цена восстановится до 32, одной дополнительной монеты уже не хватит.");
            var skippedStep = new GameSnapshot(oneStep.Cities, oneStep.Traders, oneStep.Goods, 1, 2,
                new[] { (distant, 4) });
            Require(Plan(skippedStep).BuyOrders.Count == 1, "Пропущенный из-за очереди шаг не восстанавливает цену.");
            declining.RuntimeData.cityGold = 70;
            next.Paths.Clear();
            Road(next, declining, 1);
            var before = Plan(world.TakeSnapshot(new[] { travelling, newcomer }));
            Require(before.BuyOrders.Count == 1 && before.BuyOrders[0].Amount == 2,
                "Более поздний груз конкурента не уменьшает выручку короткого рейса.");
            next.Paths.Clear();
            Road(next, declining, 2);
            var sameFirst = Plan(world.TakeSnapshot(new[] { newcomer, travelling }));
            var sameLast = Plan(world.TakeSnapshot(new[] { travelling, newcomer }));
            Require(sameFirst.BuyOrders.Count == 1 && sameFirst.BuyOrders[0].Amount == 2 &&
                sameLast.BuyOrders.Count == 0, "За круг ожидания цена выкупа восстановится с 30 до 31.");
            Drain(Queue(world, travelling).ProcessTurnCoroutine());
            Require(travelling.RemainingSteps == 1 && snap.GetTrader(travelling).TurnsToArrival == 2 &&
                Plan(snap).BuyOrders[0].Amount == 1 && declining.RuntimeData.cityGold == 70 &&
                declining.RuntimeData.items[0].currentSellPrice == 40,
                "Движение не меняет старый снимок, прогноз не расходует золото и не сдвигает реальные цены.");
            travelling.AddPurchase(item, 1, 990);
            var tooExpensive = Plan(world.TakeSnapshot(new[] { travelling, newcomer }));
            Require(tooExpensive.BuyOrders.Count == 1 && tooExpensive.BuyOrders[0].Amount == 2,
                "Чужой груз не расходует казну, если его владелец не станет продавать в убыток.");

            // Пять участников, по две равнозначные дороги из каждого города. Две пары прибывают одновременно.
            string RunFive()
            {
                var destination = Market(0, 100, 20);
                var cities = new List<City> { destination };
                int[] lengths = { 3, 1, 2, 1, 3 };
                int[] expected = { 0, 2, 1, 2, 0 };
                var bots = new AITrader[lengths.Length];
                for (int i = 0; i < bots.Length; i++)
                {
                    var origin = Market(2);
                    cities.Add(origin);
                    Road(origin, destination, lengths[i]);
                    Road(origin, destination, lengths[i]);
                    bots[i] = Bot(origin, BotDifficulty.Normal);
                }
                var queue = Queue(Economy(cities.ToArray()), bots);
                Drain(queue.ProcessTurnCoroutine());
                var routes = new List<int>();
                for (int i = 0; i < bots.Length; i++)
                {
                    Require(bots[i].IsOnPath && bots[i].Inventory.GetAmount(item) == expected[i],
                        $"При пяти ботах участник {i + 1} получает спрос на {expected[i]} единиц.");
                    routes.Add(bots[i].CurrentCity.Paths.IndexOf(bots[i].ChosenPath));
                }
                for (int i = 0; i < bots.Length; i++) Drain(queue.ProcessTurnCoroutine());
                for (int i = 0; i < bots.Length; i++)
                    Require(bots[i].CurrentCity == destination && bots[i].Inventory.GetAmount(item) == 0 &&
                        bots[i].Gold == 1000 + 10 * expected[i], "Все пять караванов доезжают и продают рассчитанный груз.");
                Require(destination.RuntimeData.cityGold == 0 && destination.RuntimeData.items[0].stock == 5,
                    "Пять караванов расходуют одну казну без лишних закупок.");
                return string.Join(",", routes);
            }
            var startState = Random.state;
            string firstRun = RunFive();
            Random.state = startState;
            Require(RunFive() == firstRun, "При повторе хода пяти ботов совпадают товары, количества, выручка и дороги.");
            Debug.Log("AI_COMPETITION_CHECKS_PASSED");
        }
        finally { singleton.SetValue(null, previous); }
    }
}
