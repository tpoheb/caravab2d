using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ИИ-торговец. Зеркало PlayerToken:
///   - В городе: выбирает путь, торгует
///   - В пути: делает один шаг за ход
///   - Последняя клетка: в следующем ходе входит в город. Торгует и уезжает в свой круг.
/// Планирование идёт в фоне только по снимку (TraderSnapshot); груз и деньги меняются на главном потоке.
/// </summary>
public partial class AITrader : MonoBehaviour, ITrader
{
    // --- ITrader ---
    public string    DisplayName { get; private set; }
    public int       Initiative  { get; private set; }
    public int       Attack      => _profile.attack;
    public bool      IsEliminated { get; private set; }
    public Cell      CurrentCell => IsOnPath ? _pathController.CurrentCell : null;
    public int       Gold        { get; private set; }
    public City      CurrentCity { get; private set; }
    public Inventory Inventory   { get; } = new Inventory();

    // Средняя цена покупки единицы груза — для решения о продаже.
    private readonly Dictionary<Item, float> _avgPurchasePrices = new Dictionary<Item, float>();

    public event Action<ITrader, City>                OnArrivedAtCity;
    public event Action OnStepCompleted;
    public event Action<ITrader, PathCellInitializer> OnPathBlocked;

    // --- Состояние ---
    private enum TraderState { InCity, OnPath }
    private TraderState _state = TraderState.InCity;

    // --- Внутренние ---
    private TraderProfile  _profile;
    private AiStrategy     _strategy;
    private PathController _pathController;

    // Путь выбранный в городе — сохраняем до момента движения
    private PathCellInitializer _chosenPath;

    /// <summary>Бот едет по маршруту и в этом ходу не торгует.</summary>
    public bool IsOnPath => _state == TraderState.OnPath;
    public PathCellInitializer ChosenPath => _chosenPath;
    public int RemainingSteps => IsOnPath ? _pathController.RemainingSteps : 0;
    public int CityVisitTurn { get; internal set; }

    // ------------------------------------------------------------------
    // Инициализация
    // ------------------------------------------------------------------

    public void Initialize(TraderProfile profile, City startCity,
        BotDifficulty difficulty = BotDifficulty.Normal, int number = 0)
    {
        _profile        = profile;
        DisplayName     = number > 0 ? $"{profile.displayName} {number}" : profile.displayName;
        Initiative      = profile.initiative;
        IsEliminated    = false;
        Gold            = profile.startGold;
        CurrentCity     = startCity;
        CityVisitTurn   = 0;
        _state          = TraderState.InCity;
        _strategy       = new AiStrategy(difficulty);

        _pathController = GetComponent<PathController>();
        if (_pathController == null)
        {
            _pathController = gameObject.AddComponent<PathController>();
            GameLog.Info($"[AITrader] {DisplayName}: PathController добавлен автоматически.");
        }
        _pathController.SetTokenObject(gameObject);
    }

    // ------------------------------------------------------------------
    // ITrader — планирование
    // Вызывается из Task.Run() в начале каждого хода
    // ------------------------------------------------------------------

    /// <summary>Бесплатный вход в город перед планированием очередного шага.</summary>
    public void PrepareTurn()
    {
        if (_state == TraderState.OnPath && _pathController.IsReadyToArrive)
            ArriveAtDestination(_pathController.CurrentPath);
    }

    /// <summary>
    /// Фоновое планирование: читает только снимок своего торговца, а не поля этого объекта.
    /// Случайность берётся из зерна снимка, поэтому решения воспроизводимы после загрузки.
    /// </summary>
    public TurnIntent PlanTurn(GameSnapshot snapshot)
    {
        var self = snapshot.GetTrader(this);
        if (self == null) return new TurnIntent { Trader = this };

        // На пути: просто продолжаем идти, торговли нет.
        if (self.OnPath) return new TurnIntent { Trader = this, SelectedPath = self.ChosenPath };
        if (self.WaitingInCity) return new TurnIntent { Trader = this };

        // В городе: товар и путь выбирает стратегия. Путь фиксируется при исполнении, после проверки выезда.
        return _strategy.Evaluate(snapshot, self, new System.Random(self.Seed));
    }

    // ------------------------------------------------------------------
    // ITrader — торговля
    // Вызывается TurnQueue только если ИИ в городе
    // ------------------------------------------------------------------

    public void ExecuteTrade(TurnIntent intent, WorldEconomy economy)
    {
        if (IsEliminated || _state != TraderState.InCity) return;

        foreach (var order in intent.SellOrders)
            economy.Sell(CurrentCity, order.Item, order.Amount, this);

        foreach (var order in intent.BuyOrders)
            economy.Buy(CurrentCity, order.Item, order.Amount, this, order.MaxCost > 0 ? order.MaxCost : int.MaxValue);
    }

    // ------------------------------------------------------------------
    // ITrader — движение (один шаг за ход)
    // ------------------------------------------------------------------

    public IEnumerator ExecuteMovement(TurnIntent intent)
    {
        if (IsEliminated) yield break;
        if (intent.SelectedPath == null)
        {
            GameLog.Info($"[AITrader] {DisplayName}: путь не выбран — стоим в {CurrentCity?.CityName}.");
            yield break;
        }

        // Новый путь — устанавливаем
        if (_pathController.CurrentPath != intent.SelectedPath)
        {
            _pathController.SetPath(intent.SelectedPath);
            CityVisitTurn = 0;
            _state = TraderState.OnPath;
            _chosenPath = intent.SelectedPath;
            GameLog.Info($"[AITrader] {DisplayName}: выходит из {CurrentCity?.CityName} " +
                      $"по пути '{intent.SelectedPath.name}'.");
        }

        // Один шаг
        bool arrived = _pathController.Step();

        if (arrived)
        {
            ArriveAtDestination(intent.SelectedPath);
        }
        else
        {
            _pathController.MoveCurrent();
            OnStepCompleted?.Invoke();
            if (IsEliminated || GameManager.IsGameOverActive) yield break;
            yield return new WaitForSeconds(AITurnManager.Instance.StepDelay);
        }
    }

    // ------------------------------------------------------------------
    // Прибытие в город
    // ------------------------------------------------------------------

    private void ArriveAtDestination(PathCellInitializer path)
    {
        City finish = path.FinishCity;
        _pathController.ResetPath();
        _chosenPath = null;
        _state      = TraderState.InCity;

        if (finish != null)
        {
            CurrentCity = finish;
            GameLog.Info($"[AITrader] {DisplayName} прибыл в {finish.CityName}");
            OnArrivedAtCity?.Invoke(this, finish);
        }
    }

    // ------------------------------------------------------------------
    // Уведомления
    // ------------------------------------------------------------------

    public void NotifyPathBlocked(PathCellInitializer path)
    {
        GameLog.Info($"[AITrader] {DisplayName}: путь '{path?.name}' занят — стоим.");
        if (_state == TraderState.InCity) _chosenPath = null;
        OnPathBlocked?.Invoke(this, path);
    }

    // ------------------------------------------------------------------
    // Экономика (только главный поток: вызывает WorldEconomy)
    // ------------------------------------------------------------------

    public void AddGold(int amount)   => Gold += amount;
    public void SpendGold(int amount) => Gold  = Mathf.Max(0, Gold - amount);

    internal void ModifyInitiative(int change) => Initiative = Mathf.Max(0, Initiative + change);

    // Профиль и номер остаются в партии для сохранений и сетевого повтора.
    internal void Eliminate()
    {
        IsEliminated = true;
        CityVisitTurn = 0;
        CurrentCity = null;
        _chosenPath = null;
        _state = TraderState.InCity;
        _pathController.ResetPath();
    }

    /// <summary>Средняя цена покупки единицы товара — для решения о продаже.</summary>
    public float GetAveragePurchasePrice(Item item) =>
        item != null && _avgPurchasePrices.TryGetValue(item, out var price) ? price : 0f;

    /// <summary>Покупка партии: средняя цена пересчитывается по грузу до добавления новой партии.</summary>
    public void AddPurchase(Item item, int amount, int totalCost)
    {
        if (item == null || amount <= 0) return;
        int held = Inventory.GetAmount(item);
        float previousTotal = GetAveragePurchasePrice(item) * held;
        Inventory.Add(item, amount);
        _avgPurchasePrices[item] = (previousTotal + totalCost) / (held + amount);
    }

    /// <summary>Снимает проданный груз; когда товар закончился, его средняя цена забывается.</summary>
    public bool RemoveGoods(Item item, int amount)
    {
        if (!Inventory.Remove(item, amount)) return false;
        if (!Inventory.Has(item)) _avgPurchasePrices.Remove(item);
        return true;
    }
}
