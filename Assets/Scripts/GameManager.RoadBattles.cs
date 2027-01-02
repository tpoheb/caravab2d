using System;
using System.Collections.Generic;
using UnityEngine;

public partial class GameManager
{
    private const int RoadBattleGold = 100;
    private readonly List<RoadContactSave> _roadContacts = new();
    private readonly List<RoadBattleReport> _roadBattles = new();

    public event Action<string, string> RoadBattleReported;
    public string RoadDefeatReason { get; private set; }

    // Номера участников не зависят от активного места и от выбывания других ботов.
    internal void OnBotRoadStep(int bot) => ResolveRoadMeetings(SeatCount + bot);
    internal void OnBotLeftRoad(int bot) => LeaveRoad(SeatCount + bot);

    private void LeaveRoad(int id) => _roadContacts.RemoveAll(pair => pair.first == id || pair.second == id);

    private AITrader RoadBot(int id) => AITurnManager.Instance.AiTraders[id - SeatCount];

    private Cell OccupiedCell(int id)
    {
        if (id >= SeatCount) return RoadBot(id).CurrentCell;
        if (id == _activeSeat) return playerToken.RouteController.CurrentCell;
        var seat = _seats[id];
        var route = seat.playerRoute;
        if (!seat.started || route == null || route.cell < 0 || string.IsNullOrEmpty(route.path)) return null;
        var path = GameSaveService.Resolve<PathCellInitializer>(route.path);
        return path.GetCell(route.cell);
    }

    private void ResolveRoadMeetings(int mover)
    {
        if (!_gameStarted || IsGameOver) return;
        var cell = OccupiedCell(mover);
        if (cell == null) return;
        int count = SeatCount + (AITurnManager.Instance != null ? AITurnManager.Instance.AiTraders.Count : 0);
        // Оба направления дороги ссылаются на одни и те же клетки в обратном порядке.
        // Проверка после каждого шага замечает и встречу между двумя соседними клетками.
        for (int other = 0; other < count; other++)
        {
            if (mover == other || OccupiedCell(other) != cell) continue;
            int first = Math.Min(mover, other), second = Math.Max(mover, other);
            // Если караваны идут вместе, вторая общая клетка не начинает новый бой.
            if (_roadContacts.Exists(pair => pair.first == first && pair.second == second)) continue;
            _roadContacts.Add(new RoadContactSave { first = first, second = second });
            ResolveRoadBattle(mover, other);
            if (IsGameOver || (mover >= SeatCount && RoadBot(mover).IsEliminated)) break;
        }
    }

    private readonly struct RoadFighter
    {
        public readonly int Id, Attack, Initiative, Gold;
        public readonly string Name;
        public int Strength => Attack + Initiative;

        public RoadFighter(int id, string name, int attack, int initiative, int gold)
        {
            Id = id;
            Name = name.Replace('<', '[').Replace('>', ']');
            Attack = attack;
            Initiative = initiative;
            Gold = gold;
        }

        public override string ToString() => $"{Name} ({Attack} + {Initiative} = {Strength})";
    }

    private RoadFighter Fighter(int id)
    {
        if (id >= SeatCount)
        {
            var bot = RoadBot(id);
            return new RoadFighter(id, bot.DisplayName, bot.Attack, bot.Initiative, bot.Gold);
        }
        int attack = id == _activeSeat ? playerStats.Attack :
            PlayerStats.ApplyMultipliers(_seats[id].attack, _seats[id].multipliers);
        return new RoadFighter(id, SeatName(id), attack, SeatInitiative(id), SeatMoney(id));
    }

    private void ResolveRoadBattle(int mover, int other)
    {
        var a = Fighter(mover);
        var b = Fighter(other);
        string forces = $"{a}  —  {b}";
        string result = "Ничья. Золото и инициатива без изменений.";
        string outcome = result;
        if (a.Strength != b.Strength)
        {
            var winner = a.Strength > b.Strength ? a : b;
            var loser = winner.Id == mover ? b : a;
            int amount = Math.Min(RoadBattleGold, loser.Gold);
            result = $"{winner.Name} получает {amount} золота.";
            if (mover < SeatCount)
            {
                bool lostPoint = playerStats.PermanentInitiative > 0;
                outcome = winner.Id == mover
                    ? $"Победа!\nЗолото +{amount}    Инициатива +1"
                    : $"Поражение.\nЗолото -{amount}    Инициатива {(lostPoint ? "-1" : "0")}";
            }
            if (amount == loser.Gold)
            {
                result += $" Караван «{loser.Name}» разорён.";
                outcome += $"\nКараван «{loser.Name}» выбыл.";
                if (loser.Id < SeatCount) RoadDefeatReason = result;
            }
            // Сначала начисляем выигрыш. Списание с последнего кошелька может завершить игру.
            ApplyRoadResult(winner.Id, amount, 1);
            ApplyRoadResult(loser.Id, -amount, -1);
        }
        string message = $"{a}\n{b}\n{result}";
        RecordRoadBattle(mover, message);
        RecordRoadBattle(other, message);
        GameLog.Info($"Бой караванов. {forces}. {result}");
        if (mover < SeatCount)
            _roadBattles.Add(new RoadBattleReport { player = a.ToString(), opponent = b.ToString(), outcome = outcome });
        else RoadBattleReported?.Invoke(forces, result);
    }

    private void ApplyRoadResult(int id, int gold, int initiative)
    {
        if (id >= SeatCount)
        {
            var bot = RoadBot(id);
            bot.ModifyInitiative(initiative);
            if (gold > 0) bot.AddGold(gold);
            else bot.SpendGold(-gold);
            if (bot.Gold == 0 && initiative < 0)
            {
                bot.Eliminate();
                LeaveRoad(id);
            }
        }
        else if (id == _activeSeat)
        {
            playerStats.ModifyInitiative(initiative);
            if (gold > 0) playerInventory.AddMoney(gold);
            else playerInventory.PayMandatory(-gold);
        }
        else
        {
            var seat = _seats[id];
            seat.initiativeDelta = Math.Max(-playerStats.BaseInitiative, seat.initiativeDelta + initiative);
            seat.money += gold;
            if (seat.money == 0) EndForBankruptcy(id);
        }
    }

    private void RecordRoadBattle(int id, string message)
    {
        if (id >= SeatCount) return;
        var entry = new JournalEntryData(message, TurnNumber) { roadBattle = true };
        if (id == _activeSeat) GameJournal.Instance?.AddEntry(entry);
        else _seats[id].journal.Add(entry);
    }
}
