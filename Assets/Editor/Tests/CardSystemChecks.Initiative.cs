using System.Collections.Generic;
using UnityEngine;

public static partial class CardSystemChecks
{
    private static void CheckInitiative(List<Object> objects)
    {
        var root = CreateRoot(objects);
        var stats = CreateStats(root, objects);
        var inventory = root.AddComponent<PlayerInventory>();
        Set(inventory, "playerStats", stats);
        inventory.Money = 1000;
        var team = root.AddComponent<TeamSystem>();
        Set(team, "playerInventory", inventory);
        Set(team, "playerStats", stats);
        var battle = root.AddComponent<BattleManager>();
        Set(battle, "teamSystem", team);
        var enemy = Create<BattleCardData>(objects);
        void Fight(int strength)
        {
            enemy.requiredAttack = strength;
            Require(battle.PrepareBattle(enemy), "Бой начинается.");
            battle.ExecuteBattle(1);
            battle.FinalizeBattle();
        }

        Require(stats.Initiative == 5, "Начальная инициатива должна быть равна 5.");
        Fight(1);
        battle.FinalizeBattle();
        battle.SettleBattle();
        Require(stats.Initiative == 6, "Победа даёт одно очко сразу и только один раз.");
        Fight(80);
        Require(stats.Initiative == 6, "До конца постфазы проигрыш обратим.");
        battle.RetryBattle(100);
        battle.SettleBattle();
        Require(stats.Initiative == 7, "Победная переигровка не снимает очко за предварительный проигрыш.");
        Fight(80);
        battle.WithdrawBattle();
        battle.SettleBattle();
        battle.SettleBattle();
        Require(stats.Initiative == 6, "Окончательное поражение с отступлением снимает одно очко.");
        battle.PrepareBattle(enemy);
        battle.ForceEndBattle(true);
        battle.SettleBattle();
        Require(stats.Initiative == 6, "Побег не меняет инициативу.");

        var member = Create<UnitData>(objects);
        member.hireCost = 1;
        member.initiativeBonus = 1;
        Require(team.TryHireUnit(member) && stats.Initiative == 7, "Временный бонус наёмника.");
        var catalog = Create<SaveGameCatalog>(objects);
        catalog.Configure(new[] { new SaveGameCatalog.Entry { id = "crew", asset = member } });
        var saved = new CaravanSaveData();
        stats.CaptureSave(saved);
        team.FireUnit(team.CurrentTeam[0]);
        Require(stats.Initiative == 6 && saved.initiativeDelta == 1, "Увольнение убирает только бонус наёмника.");
        stats.RestoreSave(saved);
        team.RestoreCrew(new List<string> { "crew" }, catalog);
        Require(stats.Initiative == 7, "Бонус после загрузки учитывается один раз.");
        for (int i = 0; i < 8; i++) { Fight(80); battle.SettleBattle(); }
        Require(stats.Initiative == 1 && team.FireRandomCrewMember() && stats.Initiative == 0,
            "Штрафы не расходуют бонус команды, вынужденный уход оставляет минимум 0.");
        Fight(1);
        battle.SettleBattle();
        Require(stats.Initiative == 1, "Первая победа после серии поражений даёт очко.");
        stats.RestoreSave(new CaravanSaveData());
        Require(stats.Initiative == 5, "Сохранение без инициативы получает стартовое значение.");
        Debug.Log("INITIATIVE_CHECKS_PASSED");
    }
}
