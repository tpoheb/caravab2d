using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>Действие игрока, меняющее партию. Порядок значений не менять: команды передаются по сети.</summary>
public enum PlayerCommandType : byte
{
    SelectPath = 1, DrawCard, AdvancePhase, Buy, Sell, Hire, Fire, JoinGuild, LeaveGuild,
    UseHandCard, DiscardHandCard, CloseStory
}

/// <summary>
/// Команда игрока. Объекты передаются идентификаторами: ассеты — ID каталога сохранений, объекты сцены —
/// SceneId. Локально исполняемая команда дополнительно держит прямую ссылку (Target).
/// </summary>
[Serializable]
public sealed class PlayerCommand
{
    public PlayerCommandType type;
    // Круг и место, для которых игрок отдал команду.
    public int turn, seat;
    public string id;
    public int index, count;
    // Номер команды от хозяина сетевой партии; 0 — локальная команда.
    public int sequence;
    [NonSerialized] public UnityEngine.Object Target;

    public override string ToString() => $"#{sequence} {type}: круг {turn}, место {seat + 1}, {id} {index} {count}";
}

/// <summary>
/// Единая точка действий игрока. Кнопки не вызывают системы напрямую, а отдают команду.
/// Одиночная игра и игра за одним компьютером выполняют её сразу — тем же кодом, что раньше был в кнопке.
/// Сетевая партия (Router) отправляет её хозяину; пронумерованные команды выполняются на всех компьютерах
/// по порядку через очередь (Enqueue + Pump), поэтому партии на всех машинах совпадают.
/// </summary>
public static class PlayerCommands
{
    /// <summary>Сетевой маршрут: true — команда отправлена и выполнится, когда вернётся с номером хозяина.</summary>
    public static Func<PlayerCommand, bool> Router;
    /// <summary>Вызывается после выполнения каждой команды (запись партии для проверки повтора).</summary>
    public static event Action<PlayerCommand> Executed;

    private static readonly Queue<PlayerCommand> Pending = new Queue<PlayerCommand>();
    // Недавно выполненные пронумерованные команды: после загрузки более раннего снимка их выполняют повторно.
    private const int HistoryLimit = 512;
    private static readonly List<PlayerCommand> History = new List<PlayerCommand>();
    public static int PendingCount => Pending.Count;
    /// <summary>Номер последней выполненной или пропущенной команды хозяина.</summary>
    public static int LastSequence { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { Router = null; Executed = null; Pending.Clear(); History.Clear(); LastSequence = 0; }

    // ─────────────────────────────────────────────────────────────────────
    // Кнопки
    // ─────────────────────────────────────────────────────────────────────

    // Каждая кнопка передаёт свой прежний код (local) — без сети он выполняется сразу, с теми же ссылками.
    // Сетевые и повторяемые команды выполняет Apply, находя объекты партии по идентификаторам.

    public static void SelectPath(CityPanel panel, PathCellInitializer path)
    {
        if (path == null) return;
        Submit(new PlayerCommand { type = PlayerCommandType.SelectPath, id = GameSaveService.SceneId(path), Target = path },
            () => panel.ApplyPathSelection(path));
    }
    public static void DrawCard(GameManager game) => Submit(new PlayerCommand { type = PlayerCommandType.DrawCard }, game.DrawCard);
    public static void AdvancePhase(GameManager game) => Submit(new PlayerCommand { type = PlayerCommandType.AdvancePhase }, game.RequestEndTurn);
    public static void Buy(TradeSystem trade, CityData.CityItem row, int count) =>
        SubmitAsset(PlayerCommandType.Buy, row?.item, count, 0, () => trade.BuyItem(row, count));
    public static void Sell(TradeSystem trade, CityData.CityItem row, int count) =>
        SubmitAsset(PlayerCommandType.Sell, row?.item, count, 0, () => trade.SellItem(row, count));
    public static void Hire(TeamSystem team, UnitData unit, Action refresh) =>
        SubmitAsset(PlayerCommandType.Hire, unit, 0, 0, () => { team.TryHireUnit(unit); refresh?.Invoke(); });
    public static void Fire(TeamSystem team, TeamMember member, Action refresh) =>
        Submit(new PlayerCommand { type = PlayerCommandType.Fire, index = team.CurrentTeam.IndexOf(member) },
            () => { team.FireUnit(member); refresh?.Invoke(); });
    public static void JoinGuild(GuildSystem guilds, GuildData guild, Action refresh) =>
        SubmitAsset(PlayerCommandType.JoinGuild, guild, 0, 0, () => { if (guilds.TryJoinGuild(guild)) refresh?.Invoke(); });
    public static void LeaveGuild(GuildSystem guilds, Action refresh) =>
        Submit(new PlayerCommand { type = PlayerCommandType.LeaveGuild }, () => { guilds.LeaveGuild(); refresh?.Invoke(); });
    public static void UseHandCard(HandManager hand, int index) =>
        Submit(new PlayerCommand { type = PlayerCommandType.UseHandCard, index = index }, () => hand.UseCard(index));
    public static void DiscardHandCard(HandManager hand, int index) =>
        Submit(new PlayerCommand { type = PlayerCommandType.DiscardHandCard, index = index }, () => hand.DiscardCard(index));
    public static void CloseStory(StorySystem.StoryWindowUI window) =>
        Submit(new PlayerCommand { type = PlayerCommandType.CloseStory }, window.Close);

    private static void SubmitAsset(PlayerCommandType type, ScriptableObject asset, int count, int index, Action local)
    {
        if (asset == null) return;
        var catalog = Catalog;
        Submit(new PlayerCommand { type = type, id = catalog != null ? catalog.Id(asset) : null, count = count, index = index, Target = asset }, local);
    }

    private static void Submit(PlayerCommand command, Action local)
    {
        var game = GameManager.Instance;
        if (game != null) { command.turn = game.TurnNumber; command.seat = game.ActiveSeat; }
        if (Router != null && Router(command)) return;
        local();
        Executed?.Invoke(command);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Очередь пронумерованных команд
    // ─────────────────────────────────────────────────────────────────────

    public static void Enqueue(PlayerCommand command) => Pending.Enqueue(command);

    /// <summary>Новая партия по снимку: очередь пуста, команды до номера lastSequence уже учтены в снимке.</summary>
    public static void ResetQueue(int lastSequence)
    {
        Pending.Clear(); History.Clear();
        LastSequence = lastSequence;
    }

    /// <summary>
    /// Загружен снимок, учитывающий команды до номера snapshotSequence. Уже выполненные после него команды
    /// возвращаются в начало очереди и выполнятся повторно поверх снимка.
    /// </summary>
    public static void RewindTo(int snapshotSequence)
    {
        var replay = History.Where(command => command.sequence > snapshotSequence)
            .Concat(Pending.Where(command => command.sequence > snapshotSequence)).ToList();
        History.RemoveAll(command => command.sequence > snapshotSequence);
        Pending.Clear();
        foreach (var command in replay) Pending.Enqueue(command);
        LastSequence = snapshotSequence;
    }

    /// <summary>
    /// Выполняет готовые команды очереди. Команда ждёт своего круга и места и устойчивой фазы хода
    /// (не во время движения, хода ИИ или паузы); команда прошедшего хода пропускается — одинаково на всех машинах.
    /// </summary>
    public static void Pump()
    {
        var game = GameManager.Instance;
        while (Pending.Count > 0 && game != null)
        {
            if (game.IsGameOver) { Pending.Clear(); return; }
            var next = Pending.Peek();
            int order = next.turn != game.TurnNumber ? next.turn.CompareTo(game.TurnNumber) : next.seat.CompareTo(game.ActiveSeat);
            if (order < 0)
            {
                Pending.Dequeue();
                LastSequence = Math.Max(LastSequence, next.sequence);
                Remember(next);
                GameLog.Info("[Команды] Пропущена команда прошедшего хода: " + next);
                continue;
            }
            if (order > 0 || !IsReady(game)) return;
            Execute(Pending.Dequeue());
        }
    }

    /// <summary>Партия ждёт действия игрока: можно выполнять следующую команду.</summary>
    public static bool IsReady(GameManager game) =>
        game.CanSave && !game.IsGameOver && !GameManager.IsGameplayBlocked &&
        (AITurnManager.Instance == null || !AITurnManager.Instance.IsProcessing);

    // ─────────────────────────────────────────────────────────────────────
    // Выполнение
    // ─────────────────────────────────────────────────────────────────────

    public static void Execute(PlayerCommand command)
    {
        LastSequence = Math.Max(LastSequence, command.sequence);
        Remember(command);
        try { Apply(command); }
        catch (Exception exception) { Debug.LogError("[Команды] Ошибка выполнения " + command + ": " + exception); }
        Executed?.Invoke(command);
    }

    private static void Remember(PlayerCommand command)
    {
        if (command.sequence <= 0) return;
        History.Add(command);
        if (History.Count > HistoryLimit) History.RemoveAt(0);
    }

    private static void Apply(PlayerCommand command)
    {
        var game = GameManager.Instance;
        if (game == null) return;
        switch (command.type)
        {
            case PlayerCommandType.SelectPath:
            {
                var path = command.Target as PathCellInitializer;
                if (path == null && !string.IsNullOrEmpty(command.id)) path = GameSaveService.Resolve<PathCellInitializer>(command.id);
                GameSaveService.Find<CityPanel>()?.ApplyPathSelection(path);
                break;
            }
            case PlayerCommandType.DrawCard:
                game.DrawCard();
                break;
            case PlayerCommandType.AdvancePhase:
                game.RequestEndTurn();
                break;
            case PlayerCommandType.Buy:
            case PlayerCommandType.Sell:
            {
                var trade = GameSaveService.Find<TradeSystem>();
                // Рынок — город ходящего игрока: он одинаков на всех машинах, в отличие от открытых окон.
                trade?.SetMarketCity(GameSaveService.Find<CityManager>()?.PlayerCurrentCity);
                var row = trade != null ? trade.FindCityItem(Resolve<Item>(command)) : null;
                if (row == null) { Debug.LogWarning("[Команды] Товара нет на рынке текущего города: " + command); break; }
                if (command.type == PlayerCommandType.Buy) trade.BuyItem(row, command.count);
                else trade.SellItem(row, command.count);
                break;
            }
            case PlayerCommandType.Hire:
                GameSaveService.Find<TeamSystem>()?.TryHireUnit(Resolve<UnitData>(command));
                RefreshOpenPanel<HirePanelUI>(panel => panel.RefreshContent());
                break;
            case PlayerCommandType.Fire:
            {
                var team = GameSaveService.Find<TeamSystem>();
                if (team != null && command.index >= 0 && command.index < team.CurrentTeam.Count)
                    team.FireUnit(team.CurrentTeam[command.index]);
                RefreshOpenPanel<HirePanelUI>(panel => panel.RefreshContent());
                break;
            }
            case PlayerCommandType.JoinGuild:
                GameSaveService.Find<GuildSystem>()?.TryJoinGuild(Resolve<GuildData>(command));
                RefreshOpenPanel<GuildPanelUI>(panel => panel.RefreshContent());
                break;
            case PlayerCommandType.LeaveGuild:
                GameSaveService.Find<GuildSystem>()?.LeaveGuild();
                RefreshOpenPanel<GuildPanelUI>(panel => panel.RefreshContent());
                break;
            case PlayerCommandType.UseHandCard:
                HandManager.Instance?.UseCard(command.index);
                break;
            case PlayerCommandType.DiscardHandCard:
                HandManager.Instance?.DiscardCard(command.index);
                break;
            case PlayerCommandType.CloseStory:
                GameSaveService.Find<StorySystem.StoryWindowUI>()?.Close();
                break;
        }
    }

    /// <summary>Ассет команды: прямая ссылка локальной команды или ID каталога сетевой.</summary>
    private static T Resolve<T>(PlayerCommand command) where T : ScriptableObject
    {
        if (command.Target is T target) return target;
        if (string.IsNullOrEmpty(command.id)) return null;
        var catalog = Catalog;
        return catalog != null ? catalog.Get<T>(command.id) : null;
    }

    private static void RefreshOpenPanel<T>(Action<T> refresh) where T : Component
    {
        var panel = GameSaveService.Find<T>();
        if (panel != null && panel.gameObject.activeInHierarchy) refresh(panel);
    }

    private static SaveGameCatalog Catalog => ApplicationFlow.Instance != null ? ApplicationFlow.Instance.Catalog : null;
}
