using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Места игроков за одним компьютером. Компоненты игрока в сцене (кошелёк, характеристики, команда, рука,
/// эффекты, сюжет, фишка) всегда содержат состояние активного места. Состояние остальных лежит в SeatSave и
/// подменяется на стыке личных ходов теми же методами, что сохранение и загрузка партии.
/// Круг: игрок 1 → … → игрок N → боты; номер хода (TurnNumber) — номер круга.
/// </summary>
public partial class GameManager
{
    public const int MaxSeats = 4;
    private readonly List<SeatSave> _seats = new List<SeatSave>();
    private int _activeSeat;
    private bool _switchingSeat;
    private SaveGameCatalog _catalog;

    public int SeatCount => Math.Max(1, _seats.Count);
    public int ActiveSeat => _activeSeat;
    public int CityVisitTurn => StoredSeat(_activeSeat)?.cityVisitTurn ?? 0;
    public bool WaitingForCity => CityVisitTurn > TurnNumber;
    public int Initiative => playerStats != null ? playerStats.Initiative : 0;
    /// <summary>Партия на нескольких игроков: между ходами показывается экран передачи хода.</summary>
    public bool IsMultiSeat => _seats.Count > 1;
    public string ActiveSeatName => SeatName(_activeSeat);
    /// <summary>Сохранённое состояние места. У активного места оно устарело — читайте компоненты игрока.</summary>
    public SeatSave StoredSeat(int seat) => seat >= 0 && seat < _seats.Count ? _seats[seat] : null;

    /// <summary>Сменилось активное место: компоненты игрока уже содержат его состояние.</summary>
    public event Action SeatChanged;
    /// <summary>Начался личный ход места: шаг по дороге или прибытие в стартовый город уже выполнены.</summary>
    public event Action<int> SeatTurnStarted;

    public string SeatName(int seat) =>
        seat >= 0 && seat < _seats.Count && !string.IsNullOrWhiteSpace(_seats[seat].name)
            ? _seats[seat].name : DefaultSeatName(seat);

    public static string DefaultSeatName(int seat) => "Игрок " + (seat + 1);

    public int SeatMoney(int seat) => seat == _activeSeat ? playerInventory.Money : StoredSeat(seat)?.money ?? 0;

    private int SeatInitiative(int index)
    {
        if (index == _activeSeat) return Initiative;
        var seat = _seats[index];
        return Mathf.Max(0, playerStats.BaseInitiative + seat.initiativeDelta) +
            seat.crew.Sum(id => _catalog.Get<UnitData>(id).initiativeBonus);
    }

    /// <summary>Места по убыванию денег — итог партии.</summary>
    public IReadOnlyList<(string name, int money)> Standings() => Enumerable.Range(0, SeatCount)
        .Select(seat => (SeatName(seat), SeatMoney(seat))).OrderByDescending(entry => entry.Item2).ToList();

    /// <summary>Новая партия: все места начинают с одинаковым состоянием, первым ходит место 0.</summary>
    private void InitializeSeats(IReadOnlyList<string> names, SaveGameCatalog catalog)
    {
        _seats.Clear(); _activeSeat = 0; _catalog = catalog;
        int count = Mathf.Clamp(names?.Count ?? 1, 1, MaxSeats);
        CaravanSaveData initial = null;
        if (count > 1)
        {
            if (catalog == null) throw new InvalidOperationException("Партии на нескольких игроков нужен каталог сохранений.");
            initial = new CaravanSaveData();
            CapturePlayer(initial, catalog);
        }
        for (int seat = 0; seat < count; seat++)
        {
            string name = names != null && seat < names.Count ? names[seat]?.Trim() : null;
            var state = new SeatSave { name = string.IsNullOrEmpty(name) ? DefaultSeatName(seat) : name, started = seat == 0 };
            if (initial != null) CopyPlayer(initial, state);
            _seats.Add(state);
        }
        if (IsMultiSeat) SeatHandoverUI.Attach(this);
        SeatChanged?.Invoke();
    }

    /// <summary>Порядок после личного хода: следующий игрок того же круга или боты и новый круг.</summary>
    private IEnumerator AdvanceTurnOrder()
    {
        if (IsGameOver) yield break;
        int next = _activeSeat + 1;
        if (next < SeatCount)
        {
            // Кадр между ходами: интерфейс закончившегося хода успевает закрыться до подмены состояния.
            yield return null;
            while (PauseMenuController.IsPaused && !IsGameOver) yield return null;
            if (IsGameOver) yield break;
            BeginSeatTurn(next);
            yield break;
        }

        if (AITurnManager.Instance != null)
            yield return AITurnManager.Instance.ProcessAITurnAndWait();
        while (PauseMenuController.IsPaused && !IsGameOver) yield return null;
        if (IsGameOver) yield break;

        // Начинается следующий круг. Вход в город не завершает ход:
        // после городских действий OnPathSelected приведёт на первую клетку.
        TurnNumber++;
        AssignCityVisits();
        BeginSeatTurn(0);
    }

    private City QueuedCity(int index)
    {
        var seat = _seats[index];
        if (seat.cityVisitTurn < TurnNumber) return null;
        return index == _activeSeat ? GameSaveService.Find<CityManager>()?.PlayerCurrentCity :
            GameSaveService.Resolve<City>(seat.city);
    }

    // К началу фазы ИИ все люди уже сделали шаг либо остались в городе.
    internal IEnumerable<(City city, int turns)> WaitingPlayers()
    {
        for (int i = 0; i < _seats.Count; i++)
        {
            int turns = _seats[i].cityVisitTurn - TurnNumber;
            if (turns > 0) yield return (QueuedCity(i), turns);
        }
    }

    // До первого хода круга видны последние клетки всех участников, включая неактивные места.
    private void AssignCityVisits()
    {
        var queue = new CityInitiative(TurnNumber);
        for (int i = 0; i < _seats.Count; i++)
        {
            var seat = _seats[i];
            City city;
            if (i == _activeSeat)
            {
                var route = playerToken.RouteController;
                city = route != null && route.IsReadyToArrive ? route.CurrentPath.FinishCity : QueuedCity(i);
            }
            else
            {
                var path = GameSaveService.Resolve<PathCellInitializer>(seat.playerRoute?.path);
                city = path != null && seat.playerRoute.cell >= path.CellCount - 1 ? path.FinishCity : QueuedCity(i);
            }
            if (city != null) queue.Add(city, seat.cityVisitTurn, SeatInitiative(i), visit => seat.cityVisitTurn = visit);
        }
        if (AITurnManager.Instance != null) queue.AddBots(AITurnManager.Instance.AiTraders);
        queue.Assign();
    }

    private void BeginSeatTurn(int seat)
    {
        SwitchToSeat(seat);
        var state = StoredSeat(seat);
        if (state != null && !state.started)
        {
            // Первый ход места — прибытие в стартовый город, как в начале партии.
            state.started = true;
            Encounter.ResetBattleFlag();
            playerToken.EnterStartCity();
        }
        else if (CityVisitTurn > 0 && CityVisitTurn >= TurnNumber && !playerToken.RouteController.HasActivePath)
        {
            // Повторный вход снова применил бы эффекты прибытия. Только открываем город.
            SetState(CityState);
            GameSaveService.Find<CityManager>().ReopenCity();
        }
        else
        {
            SetState(GameState.Moving);
            ContinueMovement();
        }
        GameSaveService.TryAutosave();
        SeatTurnStarted?.Invoke(seat);
    }

    /// <summary>Подмена состояния: уходящее место сохраняется в SeatSave, входящее загружается в компоненты.</summary>
    private void SwitchToSeat(int seat)
    {
        if (seat == _activeSeat || seat < 0 || seat >= _seats.Count) return;
        _switchingSeat = true;
        try
        {
            var outgoing = new CaravanSaveData();
            CapturePlayer(outgoing, _catalog);
            CopyPlayer(outgoing, _seats[_activeSeat]);
            _activeSeat = seat;
            var incoming = new CaravanSaveData();
            ApplyPlayer(_seats[seat], incoming);
            RestorePlayer(incoming, _catalog);
        }
        finally { _switchingSeat = false; }
        GameLog.Info($"[GameManager] Ходит {ActiveSeatName} (место {seat + 1} из {SeatCount}).");
        SeatChanged?.Invoke();
    }

    private void CaptureSeats(CaravanSaveData data)
    {
        data.activeSeat = _activeSeat;
        // Состояние активного места — только в полях верхнего уровня; в его SeatSave остаются имя и флаг старта.
        data.seats = _seats.Select((seat, index) => index == _activeSeat
            ? new SeatSave { name = seat.name, started = seat.started } : Clone(seat)).ToList();
        if (data.seats.Count == 0) data.seats.Add(new SeatSave { name = DefaultSeatName(0), started = true });
    }

    private void RestoreSeats(CaravanSaveData data, SaveGameCatalog catalog)
    {
        _catalog = catalog;
        _seats.Clear();
        if (data.seats == null || data.seats.Count == 0)
        {
            // Сохранение до появления мест — партия на одного игрока.
            _seats.Add(new SeatSave { name = DefaultSeatName(0), started = true });
            _activeSeat = 0;
        }
        else
        {
            foreach (var seat in data.seats) _seats.Add(Clone(seat));
            _activeSeat = Mathf.Clamp(data.activeSeat, 0, _seats.Count - 1);
        }
        _seats[_activeSeat].cityVisitTurn = data.cityVisitTurn;
        if (IsMultiSeat) SeatHandoverUI.Attach(this);
        SeatChanged?.Invoke();
    }

    // Личные поля SeatSave и CaravanSaveData называются одинаково: JsonUtility переносит только совпадающие.
    private static void CopyPlayer(CaravanSaveData from, SeatSave to) => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(from), to);
    private static void ApplyPlayer(SeatSave from, CaravanSaveData to) => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(from), to);
    private static SeatSave Clone(SeatSave seat) => JsonUtility.FromJson<SeatSave>(JsonUtility.ToJson(seat));
}
