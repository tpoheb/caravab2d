using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public static partial class GameMenuPlayModeChecks
{
    private static CaravanSaveData _beforeInitiative;
    private static int _waitingMoney;

    // Подводим караваны к одному городу. С начала круга работают обычные ходы и автосохранения.
    private static void StartContestedVisit(SaveGameCatalog catalog)
    {
        var game = GameManager.Instance;
        if (SeatHandoverUI.IsShowing) SeatHandoverUI.Instance.StartTurn();
        var route = SeatRoute();
        var state = game.CaptureSave(catalog);
        state.phase = GameState.DrawingCard;
        state.turn = 2;
        state.aiTurn = 1;
        state.playerRoute = new RouteSave { path = GameSaveService.SceneId(route), cell = route.CellCount - 1 };
        state.playerVisible = true;
        state.initiativeDelta = 0;
        if (game.IsMultiSeat)
        {
            var other = state.seats[1];
            other.playerRoute = state.playerRoute;
            other.initiativeDelta = 0;
            other.crew = new List<string> { catalog.Id(catalog.All<UnitData>().First(unit => unit.initiativeBonus == 1)) };
        }
        foreach (var bot in state.traders) bot.route = state.playerRoute;
        if (!game.IsMultiSeat)
        {
            game.RestoreSave(state, catalog);
            Invoke(game, "AssignCityVisits");
            Require(game.CityVisitTurn == 2 && AITurnManager.Instance.AiTraders[0].CityVisitTurn == 3 &&
                AITurnManager.Instance.AiTraders[1].CityVisitTurn == 4, "При равенстве игрок ходит до ботов.");
            state.initiativeDelta = -1;
        }
        game.RestoreSave(state, catalog);
        Invoke(game, "AssignCityVisits");
        typeof(GameManager).GetMethod("BeginSeatTurn", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(game, new object[] { 0 });
        Require(GameSaveService.Find<CityManager>().PlayerCurrentCity == route.FinishCity,
            "Ожидающий караван прибыл в город.");
        _waitingMoney = GameSaveService.Find<PlayerInventory>().Money;
    }

    private static void CheckWaitAndFinish(SaveGameCatalog catalog, int turn, int visit)
    {
        var game = GameManager.Instance;
        Require(game.isActiveAndEnabled && game.State == GameState.WaitingInCity && game.TurnNumber == turn && game.CityVisitTurn == visit,
            $"Ожидание в круге {turn} до круга {visit}.");
        var panel = GameSaveService.Find<CityPanel>();
        if (!game.IsMultiSeat && turn == 2)
            MenuPreviewCapture.Save(Get<TMP_Text>(panel, "cityNameText").canvas.rootCanvas, "CityInitiative.png");
        Require(GameSaveService.TryRead(out var save, out _) && save.cityVisitTurn == visit && save.turn == turn,
            "Автосохранение в ожидании хранит назначенный круг.");
        GameSaveService.Validate(save, catalog);
        if (!game.IsMultiSeat && turn == 2)
            Require(save.traders[0].cityVisitTurn == 2 && save.traders[1].cityVisitTurn == 3,
                "При равенстве инициативы действует порядок профилей.");
        game.RestoreSave(save, catalog);
        Require(game.isActiveAndEnabled, "Скрытая в городе фишка не отключает управление ходами.");
        var team = GameSaveService.Find<TeamSystem>();
        var unit = catalog.All<UnitData>().First(u => u.initiativeBonus == 1);
        var market = GameSaveService.Find<CityManager>().PlayerCurrentCity;
        var row = market.RuntimeData.items.First(value => value.stock > 0);
        int stock = row.stock;
        PlayerCommands.Buy(GameSaveService.Find<TradeSystem>(), row, 1);
        PlayerCommands.Execute(new PlayerCommand { type = PlayerCommandType.Hire, phase = game.State, Target = unit });
        Require(row.stock == stock && team.CurrentTeam.Count == 0 && !team.TryHireUnit(unit) &&
            GameSaveService.Find<PlayerInventory>().Money == _waitingMoney, "Ожидание исключает сделки, наём и повторное жалованье.");
        var button = Get<List<Button>>(panel, "_pathButtons").Single();
        Require(button.name == "WaitInCityButton" && button.gameObject.activeInHierarchy &&
            !Get<Button>(panel, "hireTeamButton").gameObject.activeSelf && !Get<Button>(panel, "buyGoodsButton").gameObject.activeSelf,
            "После загрузки доступно только завершение ожидания.");
        if (game.IsMultiSeat)
        {
            // Отправка и получение команды в том же виде, что в сетевой партии.
            PlayerCommands.Router = command =>
            {
                PlayerCommands.Enqueue(JsonUtility.FromJson<PlayerCommand>(JsonUtility.ToJson(command)));
                return true;
            };
            try { button.onClick.Invoke(); }
            finally { PlayerCommands.Router = null; }
            PlayerCommands.Pump();
        }
        else button.onClick.Invoke();
        Require(!panel.gameObject.activeSelf && game.State == GameState.WaitingForAI, "Ожидание завершает личный ход.");
    }

    private static void CheckCityUnlocked(int turn)
    {
        var game = GameManager.Instance;
        var panel = GameSaveService.Find<CityPanel>();
        Require(game.State == GameState.InCity && game.CityVisitTurn == turn && game.TurnNumber == turn &&
            Get<Button>(panel, "hireTeamButton").gameObject.activeInHierarchy &&
            Get<Button>(panel, "buyGoodsButton").gameObject.activeInHierarchy &&
            Get<List<Button>>(panel, "_pathButtons").Any(b => b.name != "WaitInCityButton"),
            "В назначенный круг становятся доступны торговля, наём и выезд.");
        if (game.ActiveSeat == 0)
            Require(GameSaveService.Find<PlayerInventory>().Money == _waitingMoney, "За ожидание нет платы за дорожный шаг.");
        else
        {
            Get<Button>(panel, "hireTeamButton").onClick.Invoke();
            var hire = GameSaveService.Find<HirePanelUI>();
            var card = Get<Transform>(hire, "currentTeamContainer").GetComponentInChildren<UnitCardUI>();
            var stats = Get<TMP_Text>(card, "statsText");
            Require(hire.gameObject.activeInHierarchy && stats.text.Contains("Инициатива +1"),
                "На карточке наёмника в команде виден бонус инициативы.");
            MenuPreviewCapture.Save(stats.canvas.rootCanvas, "HireInitiative.png");
            hire.ClosePanel();
        }
    }
}
