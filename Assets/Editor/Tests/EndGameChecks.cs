using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class EndGameChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem("Tools/Проверки/Конец игры при нулевом балансе")]
    public static void Run()
    {
        if (Application.isPlaying || GameManager.Instance != null || PauseMenuController.Instance != null ||
            ApplicationFlow.Instance != null || AITurnManager.Instance != null)
            throw new InvalidOperationException("Запустите проверку вне Play Mode.");

        var objects = new List<UnityEngine.Object>();
        float timeScale = Time.timeScale;
        bool audioPause = AudioListener.pause;
        string oldPath = GameSaveService.OverridePath;
        string path = Path.Combine(Application.temporaryCachePath, "endgame-check-" + Guid.NewGuid() + ".json");
        try
        {
            // Каждая причина поражения проверяется на отдельном состоянии партии.
            CheckBankruptcy(objects, inventory => inventory.TrySpendMoney(10));
            CheckBankruptcy(objects, inventory => inventory.Money = 0);
            CheckBankruptcy(objects, inventory => inventory.AddMoney(-100));
            CheckBattlePenalty(objects, 4, 6);
            CheckBattlePenalty(objects, 10, 0);
            CheckBattlePenalty(objects, 25, 0);
            CheckRoadBankruptcy(objects);
            CheckLastPurchase(objects);
            CheckMandatoryExpenses(objects);

            GameSaveService.OverridePath = path;
            GameSaveService.Write(new CaravanSaveData { turn = 1, money = 0, phase = GameState.GameOver });
            Require(GameSaveService.TryRead(out var saved, out _) && saved.phase == GameState.GameOver,
                "Завершённая партия должна сохраняться и читаться без отката.");
            CheckUnreadableSaves(path);
            Require((int)GameState.PostEncounter == 9, "Числа существующих фаз сохранения нельзя менять.");
            Debug.Log("END_GAME_CHECKS_PASSED");
        }
        finally
        {
            SetInstance(null);
            for (int i = objects.Count - 1; i >= 0; i--)
                if (objects[i] != null) UnityEngine.Object.DestroyImmediate(objects[i]);
            Time.timeScale = timeScale;
            AudioListener.pause = audioPause;
            GameSaveService.OverridePath = oldPath;
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
        }
    }

    private static GameManager CreateGame(List<UnityEngine.Object> objects, out PlayerInventory inventory)
    {
        SetInstance(null);
        var root = new GameObject("EndGameChecks");
        root.SetActive(false);
        objects.Add(root);
        var config = ScriptableObject.CreateInstance<PlayerStatsConfig>();
        objects.Add(config);
        var stats = root.AddComponent<PlayerStats>();
        stats.Configure(config);
        inventory = root.AddComponent<PlayerInventory>();
        Set(inventory, "playerStats", stats);
        inventory.Money = 10;
        var game = root.AddComponent<GameManager>();
        Set(game, "playerInventory", inventory);
        Set(game, "playerStats", stats);
        Set(game, "_gameStarted", true);
        Set(game, "<State>k__BackingField", GameState.InCity);
        Set(game, "<TurnNumber>k__BackingField", 1);
        inventory.OnMoneyChanged += () => Invoke(game, "CheckBankruptcy");
        SetInstance(game);
        return game;
    }

    private static void CheckBankruptcy(List<UnityEngine.Object> objects, Action<PlayerInventory> loseMoney)
    {
        var game = CreateGame(objects, out var inventory);
        int changes = 0;
        inventory.OnMoneyChanged += () => changes++;
        Require(!inventory.TrySpendMoney(11) && !game.IsGameOver && inventory.Money == 10,
            "Отклонённая трата не должна завершать игру.");
        Require(!inventory.TrySpendMoney(-1), "Отрицательная трата недопустима.");
        loseMoney(inventory);
        Require(changes == 1 && inventory.Money == 0 && game.IsGameOver && game.CanSave && !game.CanAdvancePhase,
            "Нулевой баланс должен немедленно завершать партию и один раз уведомлять UI.");
        game.OnCardCancelled();
        game.OnBattleForceEnded();
        game.RequestEndTurn();
        game.ContinueMovement();
        game.OnPathSelected(null);
        inventory.AddMoney(100);
        Require(game.IsGameOver && !inventory.TrySpendMoney(1), "Поражение должно быть необратимым.");
        var queue = new TurnQueue(new List<ITrader>(), null);
        Require(!queue.ProcessTurnCoroutine().MoveNext() && queue.TurnNumber == 0,
            "После поражения очередь ИИ не должна начинать ход.");
        var nextTurn = (IEnumerator)Invoke(game, "AdvanceTurnOrder");
        Require(!nextTurn.MoveNext() && game.TurnNumber == 1, "После поражения личный ход не увеличивается.");
    }

    private static void CheckRoadBankruptcy(List<UnityEngine.Object> objects)
    {
        foreach (bool activeLoses in new[] { false, true })
        {
            var game = CreateGame(objects, out var inventory);
            inventory.Money = 100;
            Set(game, "<State>k__BackingField", GameState.Moving);
            var seats = (List<SeatSave>)Get(game, "_seats");
            seats.Add(new SeatSave { name = "Аня", started = true });
            var other = new SeatSave { name = "Борис", started = true, money = 47, attack = 14 };
            if (!activeLoses) other.multipliers.Add(-50);
            seats.Add(other);
            typeof(GameManager).GetMethod("ResolveRoadBattle", Private).Invoke(game, new object[] { 0, 1 });
            int loser = activeLoses ? 0 : 1;
            Require(game.IsGameOver && !game.CanAdvancePhase && game.BankruptSeat == loser &&
                game.RoadDefeatReason.Contains(game.SeatName(loser)) &&
                game.SeatMoney(loser) == 0 && game.SeatMoney(1 - loser) == 147,
                "Проигравший отдаёт последние деньги. Партия заканчивается для обоих участников.");
            Require(game.Initiative == (activeLoses ? 4 : 6) &&
                other.initiativeDelta == (activeLoses ? 1 : -1) && other.journal.Count == 1,
                "Инициатива и журнал второго игрока учитывают бой до завершения партии.");
        }
        Debug.Log("ROAD_BATTLE_BANKRUPTCY_PASSED");
    }

    private static void CheckBattlePenalty(List<UnityEngine.Object> objects, int penalty, int expectedMoney)
    {
        var game = CreateGame(objects, out var inventory);
        var team = game.gameObject.AddComponent<TeamSystem>();
        Set(team, "playerInventory", inventory);
        Set(team, "playerStats", game.GetComponent<PlayerStats>());
        var battle = game.gameObject.AddComponent<BattleManager>();
        Set(battle, "teamSystem", team);
        Set(game, "battleManager", battle);
        var card = ScriptableObject.CreateInstance<BattleCardData>();
        objects.Add(card);
        card.enemyName = "EndGameCheckEnemy";
        card.requiredAttack = 1000;
        card.penaltyMoney = penalty;
        battle.PrepareBattle(card);
        game.OnBattleCardRevealed();
        battle.ExecuteBattle(1);
        Set(game, "<State>k__BackingField", GameState.InBattle);
        game.RequestEndTurn();
        Require(battle.IsDefeat && inventory.Money == 10 && game.State == GameState.PostEncounter,
            "До завершения посткомбата проигрыш не должен списывать штраф или завершать партию.");

        if (expectedMoney == 0) game.RequestEndTurn();
        else Invoke(game, "CompleteEncounter");
        Require(inventory.Money == expectedMoney && game.IsGameOver == (expectedMoney == 0),
            "Обязательный штраф должен списываться даже при нехватке денег и завершать игру при нуле.");
        Require(!battle.IsDefeat && !battle.IsActive,
            "После расчёта штрафа состояние боя должно быть очищено.");
        battle.SettleBattle();
        Require(inventory.Money == expectedMoney, "Штраф нельзя списать повторно.");
        if (expectedMoney == 0)
            Require(game.TurnNumber == 1 && !game.CanAdvancePhase,
                "Смертельный штраф должен остановить завершение хода до запуска ИИ.");
    }

    private static void CheckLastPurchase(List<UnityEngine.Object> objects)
    {
        var game = CreateGame(objects, out var inventory);
        var item = ScriptableObject.CreateInstance<Item>();
        objects.Add(item);
        var city = ScriptableObject.CreateInstance<CityData>();
        objects.Add(city);
        var stock = new CityData.CityItem { item = item, stock = 2, currentBuyPrice = 10,
            baseBuyPrice = 10, maxBuyPrice = 100, maxSellPrice = 100 };
        city.items.Add(stock);
        Require(TradeTransactionHandler.ProcessBuyTransaction(stock, 1, city, inventory, null, out var cost) &&
            cost == 10 && game.IsGameOver && inventory.Money == 0 && inventory.GetItemStock(item) == 1 &&
            city.cityGold == 10 && stock.stock == 1,
            "Покупка на последние деньги должна завершить расчёты и вызвать поражение даже при наличии груза.");
        Require(!TradeTransactionHandler.ProcessSellTransaction(stock, 1, city, inventory, null, out _),
            "После поражения нельзя продать груз.");

        var root = new GameObject("EndGameMenuChecks");
        objects.Add(root);
        var menu = root.AddComponent<PauseMenuController>();
        Set(menu, "_font", AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Bricemont SDF.asset"));
        Set(menu, "_buttonSprite", AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resurses/Button.png"));
        Invoke(menu, "Awake");
        menu.ShowGameOver();
        var panel = (GameObject)Get(menu, "_gameOverPanel");
        Require(panel.activeSelf && !((GameObject)Get(menu, "_menuPanel")).activeSelf &&
            Time.timeScale == 0 && panel.GetComponentsInChildren<Button>().Length == 1,
            "Окно поражения должно останавливать время и оставлять только выход в меню.");
        menu.TogglePause();
        Require(panel.activeSelf && Time.timeScale == 0, "Esc не должен закрывать окно поражения.");
    }

    // Жалованье, штраф события и доплата в городе обязательны: списываются до нуля и завершают партию.
    private static void CheckMandatoryExpenses(List<UnityEngine.Object> objects)
    {
        var unit = ScriptableObject.CreateInstance<UnitData>();
        objects.Add(unit);
        unit.salaryPerTurn = 30;

        var game = CreateGame(objects, out var inventory);
        var team = game.gameObject.AddComponent<TeamSystem>();
        Set(team, "playerInventory", inventory);
        team.CurrentTeam.Add(new TeamMember(unit));
        inventory.Money = 100;
        team.PaySalaries();
        Require(inventory.Money == 70 && !game.IsGameOver, "Жалованье списывается полностью, если денег хватает.");
        inventory.Money = 10;
        team.PaySalaries();
        Require(inventory.Money == 0 && game.IsGameOver, "Нехватка на жалованье списывает остаток до нуля и завершает партию.");
        Require(inventory.PayMandatory(5) == 0 && inventory.Money == 0, "После поражения обязательные расходы не списываются.");

        game = CreateGame(objects, out inventory);
        team = game.gameObject.AddComponent<TeamSystem>();
        Set(team, "playerInventory", inventory);
        team.CurrentTeam.Add(new TeamMember(unit));
        Require(team.PayAdditionalCityWages(1f) == 10 && inventory.Money == 0 && game.IsGameOver,
            "Доплата в городе ограничена кошельком и при нуле завершает партию.");

        game = CreateGame(objects, out inventory);
        var effects = game.gameObject.AddComponent<ShadowEffectManager>();
        Set(effects, "playerInventory", inventory);
        var penalty = ScriptableObject.CreateInstance<ShadowCardData>();
        objects.Add(penalty);
        penalty.effectType = ShadowEffectType.Money;
        penalty.value = -50;
        effects.ApplyCard(penalty);
        Require(inventory.Money == 0 && game.IsGameOver, "Денежный штраф события больше баланса списывается до нуля.");
    }

    // Повреждённый или несовместимый файл не должен выбрасывать исключение в главное меню.
    private static void CheckUnreadableSaves(string path)
    {
        void RequireUnreadable(string message)
        {
            bool read = true; CaravanSaveData data = null; string error = null;
            try { read = GameSaveService.TryRead(out data, out error); }
            catch (Exception exception) { throw new InvalidOperationException(message + " Исключение: " + exception.GetType().Name); }
            Require(!read && data == null && !string.IsNullOrEmpty(error), message);
        }

        File.WriteAllText(path, "{\"checksum\":\"wrong\",\"payload\":\"{}\"}");
        RequireUnreadable("Неверная контрольная сумма возвращает ошибку чтения.");
        GameSaveService.Write(new CaravanSaveData { version = 2, turn = 1, money = 10, phase = GameState.InCity });
        RequireUnreadable("Сохранение другой версии возвращает ошибку чтения.");
        File.WriteAllText(path, "{broken save}");
        RequireUnreadable("Неразборчивый файл возвращает ошибку чтения.");
        File.Delete(path);
        Require(!GameSaveService.TryRead(out var missing, out var missingError) && missing == null && missingError == null,
            "Отсутствующее сохранение не считается ошибкой.");
    }

    private static void SetInstance(GameManager game) => typeof(GameManager)
        .GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, game);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Private).SetValue(target, value);
    private static object Get(object target, string name) => target.GetType().GetField(name, Private).GetValue(target);
    private static object Invoke(object target, string name) => target.GetType().GetMethod(name, Private).Invoke(target, null);
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
