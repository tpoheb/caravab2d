using System;
using System.Collections.Generic;
using UnityEngine;

// Сохранение содержит только данные; ссылки Unity восстанавливаются через каталог и сцену.
[Serializable] public sealed class CaravanSaveData
{
    public int version = 1;
    public string savedAt;
    public int turn;
    public GameState phase;
    public List<RoadContactSave> roadContacts = new List<RoadContactSave>();
    public List<RoadBattleReport> roadBattles = new List<RoadBattleReport>();
    public bool pendingBattle;
    // Совместимость со старыми сохранениями; выбор кубика больше не используется.
    public bool choosingDice;
    public int selectedDice;
    public string city;
    public List<string> visitedCities = new List<string>();
    public RouteSave playerRoute = new RouteSave();
    public Vector3 playerPosition;
    public bool playerVisible;
    public int money;
    public List<GoodsSave> goods = new List<GoodsSave>();
    public List<string> crew = new List<string>();
    public string guild, statsAsset;
    public int attack, bargain, capacity;
    public int initiativeDelta, cityVisitTurn;
    public List<int> multipliers = new List<int>();
    public List<string> hand = new List<string>();
    public float penaltyReduction;
    public List<string> deck = new List<string>(), discard = new List<string>();
    public string currentCard;
    public bool eventResolved, eventPenaltyUndone, eventCancelled;
    public string previewCard;
    public BattleSave battle = new BattleSave();
    public List<EffectSave> effects = new List<EffectSave>();
    public bool wagePenalty, ignoreTax;
    public float bonusTrade, saleBoost, purchaseDiscount;
    public int saleBonus;
    public List<MarketSave> markets = new List<MarketSave>();
    public List<TraderSave> traders = new List<TraderSave>();
    // economyTurn устарел: номер хода снимка берётся из очереди ИИ (aiTurn); поле читается старыми версиями.
    public int aiTurn, economyTurn;
    // Ноль соответствует обычной сложности и сохраняет поведение старых партий.
    public BotDifficulty botDifficulty;
    public UnityEngine.Random.State randomState;
    public StorySave story = new StorySave();
    public List<JournalEntryData> journal = new List<JournalEntryData>();
    // Места игроков за одним компьютером. Личные поля выше — состояние активного места;
    // неактивные места хранят своё состояние в SeatSave. Сохранение без мест — партия на одного игрока.
    public List<SeatSave> seats = new List<SeatSave>();
    public int activeSeat;
}
/// <summary>
/// Место игрока: имя и личное состояние каравана. Имена полей состояния совпадают с полями CaravanSaveData,
/// поэтому копирование между ними выполняет JsonUtility (GameManager.Seats). Новое личное поле сохранения
/// нужно добавить и сюда, иначе оно перейдёт к следующему игроку.
/// </summary>
[Serializable] public sealed class SeatSave
{
    public string name;
    // Первый ход места начинается прибытием в стартовый город.
    public bool started;
    public string city;
    public List<string> visitedCities = new List<string>();
    public RouteSave playerRoute = new RouteSave();
    public Vector3 playerPosition;
    public bool playerVisible;
    public int money;
    public List<GoodsSave> goods = new List<GoodsSave>();
    public List<string> crew = new List<string>();
    public string guild;
    public int attack, bargain, capacity;
    public int initiativeDelta, cityVisitTurn;
    public List<int> multipliers = new List<int>();
    public List<string> hand = new List<string>();
    public float penaltyReduction;
    public List<EffectSave> effects = new List<EffectSave>();
    public bool wagePenalty, ignoreTax;
    public float bonusTrade, saleBoost, purchaseDiscount;
    public int saleBonus;
    public StorySave story = new StorySave();
    public List<JournalEntryData> journal = new List<JournalEntryData>();
}
[Serializable] public sealed class RouteSave { public string path; public int cell = -1; }
// Номера караванов постоянны на протяжении партии. Сначала места людей, затем боты.
[Serializable] public struct RoadContactSave { public int first, second; }
[Serializable] public struct RoadBattleReport { public string player, opponent, outcome; }
[Serializable] public sealed class GoodsSave { public string id; public int quantity; public float averagePrice; }
[Serializable] public sealed class MarketSave
{
    public string city;
    public int gold;
    public List<MarketItemSave> items = new List<MarketItemSave>();
}
[Serializable] public sealed class MarketItemSave { public string id; public int stock; public float buy, sell; }
[Serializable] public sealed class TraderSave
{
    public string profile, city;
    public int cityVisitTurn;
    public int initiativeDelta;
    public bool eliminated;
    public int gold;
    public RouteSave route = new RouteSave();
    public Vector3 position;
    public bool visible;
    public List<GoodsSave> goods = new List<GoodsSave>();
}
[Serializable] public sealed class BattleSave { public string card; public int dice, bonus, debuff; public bool resolved, victory; public bool retryUsed, ignoreAttackPenalties, attackFloor, withdrawn; public int penaltyIncreasePercent; }
[Serializable] public sealed class EffectSave { public ShadowEffectType type; public int value, remaining; public string title; }
[Serializable] public sealed class StorySave
{
    public string city, current;
    public List<string> collected = new List<string>(), hired = new List<string>();
    public List<string> shown = new List<string>(), pending = new List<string>();
    public List<StorySystem.JournalEntryData> entries = new List<StorySystem.JournalEntryData>();
}
