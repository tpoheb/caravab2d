using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public static partial class GameMenuPlayModeChecks
{
    // Настоящие встречные направления доски. Меняем начальную расстановку, дальше нажимаем кнопки.
    private static void CheckRoadBattles(SaveGameCatalog catalog)
    {
        var game = GameManager.Instance;
        var origin = GameSaveService.Find<CityManager>().PlayerCurrentCity;
        var route = origin.Paths.First(p => p != null && p.CellCount >= 3);
        var reverse = route.FinishCity.Paths.First(p => p.FinishCity == origin);
        Require(route.GetCell(0) == reverse.GetCell(reverse.CellCount - 1), "Оба направления используют общую клетку.");
        var draw = Get<Button>(game, "drawCardButton");
        CaravanSaveData PlaceBot(int initiative, int gold)
        {
            game.RestoreSave(_beforeInitiative, catalog);
            var state = game.CaptureSave(catalog);
            state.attack = 4;
            state.initiativeDelta = initiative - 5;
            var bot = state.traders[0];
            bot.route = new RouteSave { path = GameSaveService.SceneId(reverse), cell = reverse.CellCount - 1 };
            bot.city = GameSaveService.SceneId(route.FinishCity);
            bot.visible = true;
            bot.gold = gold;
            return state;
        }

        CaravanSaveData Move(CaravanSaveData setup)
        {
            game.RestoreSave(setup, catalog);
            SelectRoute(route);
            Require(game.State == GameState.RoadBattleResult && !draw.gameObject.activeInHierarchy &&
                game.CurrentHandTiming == HandCardData.PlayTiming.None, "На клетке боя вытягивание и карты руки недоступны.");
            PlayerCommands.DrawCard(game);
            var end = game.CaptureSave(catalog);
            Require(end.deck.SequenceEqual(setup.deck) && end.discard.SequenceEqual(setup.discard) &&
                string.IsNullOrEmpty(end.currentCard) && end.roadBattles.Count > 0, "Бой оставил общую колоду нетронутой.");
            GameSaveService.Validate(end, catalog);
            return end;
        }

        var tied = Move(PlaceBot(6, 150));
        Require(tied.money == _beforeInitiative.money && tied.initiativeDelta == 1 &&
            tied.traders[0].gold == 150 && tied.traders[0].initiativeDelta == 0,
            "4 + 6 и 5 + 5 дают ничью без выплаты и изменения инициативы.");
        var lost = Move(PlaceBot(5, 150));
        Require(lost.money == _beforeInitiative.money - 100 && lost.initiativeDelta == -1 &&
            lost.traders[0].gold == 250 && lost.traders[0].initiativeDelta == 1,
            "Победа бота забирает ровно 100 у игрока.");
        foreach (int balance in new[] { 47, 100 })
        {
            var won = Move(PlaceBot(7, balance));
            Require(won.money == _beforeInitiative.money + balance && won.initiativeDelta == 3 &&
                won.traders[0].gold == 0 && won.traders[0].eliminated && !won.traders[0].visible,
                "Банкрот отдаёт остаток, в том числе при балансе ровно 100.");
        }
        var win = Move(PlaceBot(7, 350));
        Require(win.money == _beforeInitiative.money + 100 && win.traders[0].gold == 250 &&
            win.traders[0].initiativeDelta == -1 && win.roadContacts.Count == 1, "Инициатива компенсировала слабую атаку.");
        Require(GameSaveService.TrySave(out var error), "Сохранение на экране результата. " + error);
        Require(GameSaveService.TryRead(out var loaded, out _), "Чтение сохранённого результата.");
        game.RestoreSave(loaded, catalog);
        Require(GameSaveService.ComparableJson(game.CaptureSave(catalog)) == GameSaveService.ComparableJson(win),
            "Восстановление результата не повторяет выплату и бой.");
        var panel = GameSaveService.Find<EventPanelUI>();
        var text = Get<TMP_Text>(panel, "_roadReport");
        Require(text.gameObject.activeInHierarchy && text.text.Contains("100") &&
            !Get<GameObject>(panel, "deckRoot").activeInHierarchy, "После загрузки виден только итог боя.");
        MenuPreviewCapture.Save(text.canvas.rootCanvas, "RoadBattle.png");
        var journal = GameJournal.Instance;
        Require(journal != null && journal.GetQuestEntries().Last().message.Contains("100 золота"),
            "Журнал игрока содержит итог встречи после загрузки.");
        var group = PlaceBot(7, 350);
        var rival = group.traders[1];
        rival.city = group.traders[0].city;
        rival.route = new RouteSave { path = GameSaveService.SceneId(reverse), cell = reverse.CellCount - 1 };
        rival.initiativeDelta = 2;
        rival.visible = true;
        rival.gold = 350;
        var two = Move(group);
        Require(two.roadBattles.Count == 2 && two.roadContacts.Count == 2 && two.money == group.money + 100 &&
            two.traders[0].gold == 250 && two.traders[1].gold == 350 && two.roadBattles[1].outcome.Contains("Ничья"),
            "После победы над первым соперником сила вырастает до 12. Со вторым получается ничья.");
        MenuPreviewCapture.Save(text.canvas.rootCanvas, "RoadBattleGroup.png");
        var toggle = Get<Button>(journal, "toggleButton");
        var window = Get<GameObject>(journal, "journalPanel");
        Require(toggle.gameObject.activeInHierarchy && toggle.IsInteractable(), "Кнопка журнала доступна игроку.");
        toggle.onClick.Invoke();
        Require(window.activeInHierarchy, "Кнопка открывает журнал.");
        MenuPreviewCapture.Save(text.canvas.rootCanvas, "RoadJournal.png");
        var entries = window.GetComponentsInChildren<JournalEntryUI>();
        Require(entries.Length >= 2 && Mathf.Abs(entries[^1].transform.localPosition.y -
            entries[^2].transform.localPosition.y) >= ((RectTransform)entries[^1].transform).rect.height,
            "Итоги отдельных боёв занимают разные строки журнала.");
        toggle.onClick.Invoke();
        Require(!window.activeSelf, "Повторное нажатие закрывает журнал.");
        Debug.Log("ROAD_BATTLE_RESULTS_PASSED");

        // Первый бот движется вместе с игроком, а навстречу ему идёт второй, с 65 золотыми.
        var pair = PlaceBot(7, 400);
        var first = pair.traders[0];
        first.route = new RouteSave { path = GameSaveService.SceneId(route), cell = 0 };
        first.city = pair.city;
        var second = pair.traders[1];
        second.city = GameSaveService.SceneId(route.FinishCity);
        second.route = new RouteSave { path = GameSaveService.SceneId(reverse), cell = reverse.CellCount - 2 };
        second.initiativeDelta = -2;
        second.visible = true;
        second.gold = 65;
        var contact = Move(pair);
        game.RestoreSave(contact, catalog);
        ClickPhase();
    }

    private static void CheckBotRoadBattle(SaveGameCatalog catalog)
    {
        var game = GameManager.Instance;
        var state = game.CaptureSave(catalog);
        var first = state.traders[0];
        var second = state.traders[1];
        Require(first.gold == 365 && first.initiativeDelta == 0 && first.route.cell == 1 &&
            second.eliminated && second.gold == 0 && string.IsNullOrEmpty(second.route.path),
            "Первый бот получил остаток второго бота. Банкрот не исполнил запланированный шаг.");
        Require(game.State == GameState.DrawingCard && state.roadBattles.Count == 0 &&
            Get<GameObject>(GameSaveService.Find<EventPanelUI>(), "deckRoot").activeInHierarchy &&
            state.money == _beforeInitiative.money + 100 && state.initiativeDelta == 3,
            "Движение рядом на следующую клетку не вызывает повторного боя с тем же караваном.");
        GameSaveService.Validate(state, catalog);
        MenuPreviewCapture.Save(Get<TMP_Text>(GameSaveService.Find<TopBarUI>(), "moneyText").canvas.rootCanvas,
            "RoadBattleNotice.png");
        game.RestoreSave(state, catalog);
        Require(AITurnManager.Instance.AiTraders[1].IsEliminated &&
            !AITurnManager.Instance.AiTraders[1].gameObject.activeSelf,
            "Загрузка не возвращает выбывшего бота на карту.");
        Debug.Log("ROAD_BATTLE_AI_TURN_PASSED");
    }

    private static CaravanSaveData _beforeBotStep;

    private static void StartOncomingBot(SaveGameCatalog catalog)
    {
        var game = GameManager.Instance;
        game.RestoreSave(_beforeInitiative, catalog);
        var origin = GameSaveService.Find<CityManager>().PlayerCurrentCity;
        var path = origin.Paths.First(p => p != null && p.CellCount >= 3);
        var reverse = path.FinishCity.Paths.First(p => p.FinishCity == origin);
        var setup = game.CaptureSave(catalog);
        var bot = setup.traders[0];
        bot.route = new RouteSave { path = GameSaveService.SceneId(reverse), cell = reverse.CellCount - 2 };
        bot.city = GameSaveService.SceneId(path.FinishCity);
        bot.visible = true;
        bot.initiativeDelta = 20;
        setup.traders[1].gold = 0;
        setup.traders[1].eliminated = true;
        setup.traders[1].visible = false;
        game.RestoreSave(setup, catalog);
        SelectRoute(path);
        DrawType<ShadowCardData>();
        ClickPhase();
        ClickPhase();
        _beforeBotStep = game.CaptureSave(catalog);
        ClickPhase();
    }

    private static void CheckOncomingBot(SaveGameCatalog catalog)
    {
        var game = GameManager.Instance;
        var after = game.CaptureSave(catalog);
        var before = _beforeBotStep;
        Require(after.money == before.money - 100 && after.traders[0].gold == before.traders[0].gold + 100 &&
            after.initiativeDelta == before.initiativeDelta - 1 && after.traders[0].initiativeDelta == 21 &&
            after.journal.Last().roadBattle && after.roadContacts.Count == 1,
            "При встречном шаге бота золото и инициатива меняются один раз у обоих караванов.");
        Require(game.State == GameState.DrawingCard && after.playerRoute.cell == 1 &&
            after.discard.SequenceEqual(before.discard.Append(before.currentCard)) && after.deck.SequenceEqual(before.deck),
            "Встреча на ходу бота не отменяет карту человека и не отнимает карту следующей клетки.");
        DrawAny();
        Require(game.State == GameState.PreparingEncounter, "После встречи на чужом ходу можно вытянуть новую карту.");
        Debug.Log("ROAD_BATTLE_ONCOMING_BOT_PASSED");
    }
}
