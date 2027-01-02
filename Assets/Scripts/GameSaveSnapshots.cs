using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Частичные классы держат запись состояния рядом с моделью, без доступа через Reflection.
public partial class GameManager
{
    public bool CanSave => GameSaveService.IsStablePhase(State);

    public CaravanSaveData CaptureSave(SaveGameCatalog catalog)
    {
        if (!CanSave) throw new InvalidOperationException("Дождитесь окончания движения и хода ИИ.");
        var data = new CaravanSaveData
        {
            savedAt = DateTime.UtcNow.ToString("O"), turn = TurnNumber, phase = State,
            roadContacts = new List<RoadContactSave>(_roadContacts),
            roadBattles = new List<RoadBattleReport>(_roadBattles),
            pendingBattle = Encounter.PendingBattle, statsAsset = catalog.Id(playerStats.Config),
            randomState = GameRandom.State
        };
        CapturePlayer(data, catalog);
        foreach (var city in GameSaveService.Find<CityManager>().AllCities)
        {
            var market = new MarketSave { city = GameSaveService.SceneId(city), gold = city.RuntimeData.cityGold };
            foreach (var item in city.RuntimeData.items)
                market.items.Add(new MarketItemSave { id = catalog.Id(item.item), stock = item.stock,
                    buy = item.currentBuyPrice, sell = item.currentSellPrice });
            data.markets.Add(market);
        }
        cardManager.CaptureSave(data, catalog);
        battleManager.CaptureSave(data, catalog);
        AITurnManager.Instance?.CaptureSave(data, catalog);
        CaptureSeats(data);
        return data;
    }

    /// <summary>Личное состояние активного игрока: поля верхнего уровня сохранения (они же поля SeatSave).</summary>
    private void CapturePlayer(CaravanSaveData data, SaveGameCatalog catalog)
    {
        data.cityVisitTurn = CityVisitTurn;
        playerInventory.CaptureSave(data, catalog);
        playerStats.CaptureSave(data);
        var team = GameSaveService.Find<TeamSystem>();
        data.crew = team.CurrentTeam.Select(member => catalog.Id(member.unitData)).ToList();
        var guild = GameSaveService.Find<GuildSystem>();
        if (guild != null) data.guild = catalog.Id(guild.CurrentGuild);
        var cities = GameSaveService.Find<CityManager>();
        data.city = GameSaveService.SceneId(cities.PlayerCurrentCity);
        data.visitedCities = cities.VisitedCities.Select(GameSaveService.SceneId).OrderBy(id => id).ToList();
        data.playerRoute = playerToken.GetComponent<PathController>().CaptureRoute();
        data.playerPosition = playerToken.transform.position;
        data.playerVisible = playerToken.gameObject.activeSelf;
        handManager.CaptureSave(data, catalog);
        shadowEffectManager.CaptureSave(data);
        GameSaveService.Find<TradeCardModifiers>()?.CaptureSave(data);
        GameSaveService.Find<StorySystem.StoryStateAdapter>()?.CaptureSave(data.story);
        GameSaveService.Find<StorySystem.StoryManager>()?.CaptureSave(data.story);
        if (GameJournal.Instance != null) data.journal = GameJournal.Instance.GetQuestEntries();
    }

    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        // Первичная загрузка клиента и повторная синхронизация не меняют режим уже начатой партии.
        _onlineSession |= OnlineRoom.IsInMatch;
        // Все ссылки проверены сервисом до первой мутации мира. Рынки и колода общие и восстанавливаются
        // до личного состояния: открытая панель города читает рынок, рука — текущую карту.
        foreach (var market in data.markets)
        {
            var city = GameSaveService.Resolve<City>(market.city);
            city.RuntimeData.cityGold = market.gold;
            foreach (var saved in market.items)
            {
                var item = city.RuntimeData.items.Single(entry => entry.item == catalog.Get<Item>(saved.id));
                item.stock = saved.stock; item.currentBuyPrice = saved.buy; item.currentSellPrice = saved.sell;
                item.UpdateDemand();
            }
        }
        if (State == GameState.RoadBattleResult) GetUIManager()?.ClearEncounterText();
        cardManager.RestoreSave(data, catalog);
        RestorePlayer(data, catalog);
        AITurnManager.Instance?.RestoreSave(data, catalog);
        TurnNumber = data.turn;
        RestoreSeats(data, catalog);
        _roadContacts.Clear();
        if (data.roadContacts != null) _roadContacts.AddRange(data.roadContacts);
        _roadBattles.Clear();
        if (data.roadBattles != null) _roadBattles.AddRange(data.roadBattles);
        Encounter.RestoreState(data.pendingBattle);
        battleManager.RestoreSave(data, catalog);
        SetState(data.phase);
        if (data.phase == GameState.InCity || data.phase == GameState.WaitingInCity)
            GameSaveService.Find<CityManager>().ReopenCity();
        GameRandom.State = data.randomState;
        // Восстановленная партия считается начатой: дальше работают проверка банкротства и автосохранение.
        _gameStarted = true;
    }

    /// <summary>
    /// Личное состояние в компоненты игрока: при загрузке сохранения и при смене активного места.
    /// Эффекты прибытия в город не применяются повторно: восстановление не вызывает прибытие.
    /// </summary>
    private void RestorePlayer(CaravanSaveData data, SaveGameCatalog catalog)
    {
        playerStats.RestoreSave(data);
        GameSaveService.Find<TeamSystem>().RestoreCrew(data.crew, catalog);
        GameSaveService.Find<GuildSystem>()?.RestoreGuild(catalog.Get<GuildData>(data.guild));
        playerInventory.RestoreSave(data, catalog);
        var controller = playerToken.GetComponent<PathController>();
        controller.RestoreRoute(data.playerRoute);
        // Координаты карты могут измениться между сценами; маршрут уже поставил фишку на актуальную клетку.
        if (!controller.HasActivePath)
            playerToken.transform.position = GameSaveService.Resolve<City>(data.city)?.transform.position ?? data.playerPosition;
        playerToken.gameObject.SetActive(data.playerVisible);
        var cities = GameSaveService.Find<CityManager>();
        cities.RestoreVisits((data.visitedCities ?? new List<string>()).Select(GameSaveService.Resolve<City>),
            GameSaveService.Resolve<City>(data.city));
        cities.RestoreCity(GameSaveService.Resolve<City>(data.city), false);
        handManager.RestoreSave(data, catalog);
        shadowEffectManager.RestoreSave(data);
        GameSaveService.Find<TradeCardModifiers>()?.RestoreSave(data);
        GameSaveService.Find<StorySystem.StoryStateAdapter>()?.RestoreSave(data.story);
        GameSaveService.Find<StorySystem.StoryManager>()?.RestoreSave(data.story);
        GameJournal.Instance?.RestoreEntries(data.journal);
    }
}

public partial class PlayerInventory
{
    public void CaptureSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        data.money = Money;
        data.goods = items.Select(entry => new GoodsSave { id = catalog.Id(entry.item),
            quantity = entry.quantity, averagePrice = entry.averagePurchasePrice }).ToList();
    }
    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        items.Clear();
        foreach (var entry in data.goods)
            items.Add(new InventoryItem { item = catalog.Get<Item>(entry.id), quantity = entry.quantity,
                averagePurchasePrice = entry.averagePrice });
        _money = Mathf.Max(0, data.money);
        OnMoneyChanged?.Invoke(); OnInventoryChanged?.Invoke();
    }
}
public partial class PlayerStats
{
    public void CaptureSave(CaravanSaveData data)
    {
        data.attack = _currentAttack; data.bargain = _currentBargain; data.capacity = _currentCapacity;
        data.initiativeDelta = _initiativeDelta;
        data.multipliers = new List<int>(_teamMultiplierStack);
    }
    public void RestoreSave(CaravanSaveData data)
    {
        _currentAttack = data.attack; _currentBargain = data.bargain; _currentCapacity = data.capacity;
        _initiativeDelta = Mathf.Max(-BaseInitiative, data.initiativeDelta);
        _crewInitiative = 0;
        _teamMultiplierStack = new List<int>(data.multipliers);
        OnStatsChanged?.Invoke();
    }
}
public partial class TeamSystem
{
    public void RestoreCrew(List<string> crew, SaveGameCatalog catalog)
    {
        // Бонусы атаки, торга и груза уже в снимке. Инициативу пересчитываем по составу команды.
        CurrentTeam.Clear();
        foreach (var id in crew) CurrentTeam.Add(new TeamMember(catalog.Get<UnitData>(id)));
        RefreshInitiative();
    }
}
public partial class GuildSystem
{
    public void RestoreGuild(GuildData guild) { CurrentGuild = guild; OnGuildChanged?.Invoke(); }
}
public partial class CityManager
{
    public void RestoreCity(City city, bool open)
    {
        lastArrivedCity = city;
        cityPanel.ClosePanel();
        if (open && city != null) OpenCityPanel(city);
    }
}
public partial class PathController
{
    public RouteSave CaptureRoute() => new RouteSave { path = GameSaveService.SceneId(currentPath), cell = currentCellIndex };
    public void RestoreRoute(RouteSave saved)
    {
        if (string.IsNullOrEmpty(saved.path)) { ResetPath(); return; }
        SetPath(GameSaveService.Resolve<PathCellInitializer>(saved.path));
        currentCellIndex = saved.cell;
        if (IsValidIndex(currentCellIndex)) MoveCurrent();
    }
}
public partial class CardManager
{
    public void CaptureSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        data.deck = _deck.Cards.Select(catalog.Id).ToList();
        data.discard = _discard.Select(catalog.Id).ToList();
        data.currentCard = catalog.Id(_currentCard); data.eventResolved = _eventResolved;
        data.eventPenaltyUndone = _eventPenaltyUndone; data.eventCancelled = _eventCancelled; data.previewCard = catalog.Id(_previewCard);
    }
    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        _deck.Clear(); _deck.AddRange(data.deck.Select(catalog.Get<ICard>));
        _discard.Clear(); _discard.AddRange(data.discard.Select(catalog.Get<ICard>));
        _currentCard = catalog.Get<ICard>(data.currentCard); _eventResolved = data.eventResolved;
        _eventPenaltyUndone = data.eventPenaltyUndone; _eventCancelled = data.eventCancelled; _previewCard = catalog.Get<ICard>(data.previewCard);
        deckUI?.HideCurrentCard();
        // Показ без RouteCard: не запускает подготовку или эффект повторно.
        if (_currentCard != null)
        {
            if (_eventCancelled || (_currentCard is BattleCardData && !data.pendingBattle)) deckUI?.ShowCancelledCard(_currentCard);
            else deckUI?.ShowCard(_currentCard);
        }
        if (_previewCard != null) deckUI?.ShowCard(_previewCard);
        if (_eventPenaltyUndone) deckUI?.ShowPenaltyCancelled();
        UpdateDeckCounts();
    }
}
public partial class HandManager
{
    public void CaptureSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        data.hand = currentHand.Select(catalog.Id).ToList(); data.penaltyReduction = _pendingPenaltyReduction;
    }
    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        currentHand = data.hand.Select(catalog.Get<HandCardData>).ToList();
        _pendingPenaltyReduction = data.penaltyReduction; RefreshUI();
    }
}
public partial class BattleManager
{
    public void CaptureSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        data.battle = new BattleSave { card = catalog.Id(_card), dice = _lastDiceRoll, bonus = _attackBonus,
            debuff = _enemyDebuff, resolved = _resolved, victory = _victory,
            retryUsed = _retryUsed, ignoreAttackPenalties = _ignoreAttackPenalties, attackFloor = _attackFloor,
            withdrawn = _withdrawn, penaltyIncreasePercent = _penaltyIncreasePercent };
    }
    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        var saved = data.battle;
        _card = catalog.Get<BattleCardData>(saved.card); _lastDiceRoll = saved.dice;
        _attackBonus = saved.bonus; _enemyDebuff = saved.debuff; _resolved = saved.resolved; _victory = saved.victory;
        _retryUsed = saved.retryUsed; _ignoreAttackPenalties = saved.ignoreAttackPenalties;
        _attackFloor = saved.attackFloor; _withdrawn = saved.withdrawn; _penaltyIncreasePercent = saved.penaltyIncreasePercent;
        if (_card == null) return;
        // Как при живом бое, оставляем на экране расчёт броска рядом с итогом.
        RefreshPreview();
        if (_resolved && _victory) uiManager?.DisplayBattleResult(true, _card, teamSystem.BattleInitiativeChange(true));
        RefreshPostCombatPreview();
    }
}
public partial class ShadowEffectManager
{
    public void CaptureSave(CaravanSaveData data)
    {
        data.wagePenalty = _wagePenaltyActive; data.bonusTrade = _bonusTradePercent;
        data.effects = _activeEffects.Select(effect => new EffectSave { type = effect.Data.effectType,
            value = effect.Data.value, remaining = effect.RemainingTurns, title = effect.Data.cardName }).ToList();
    }
    public void RestoreSave(CaravanSaveData data)
    {
        // Характеристики уже восстановлены из снимка PlayerStats: эффекты не откатываются, только заменяются.
        ClearActiveEffects(); _wagePenaltyActive = data.wagePenalty; _bonusTradePercent = data.bonusTrade;
        foreach (var effect in data.effects)
            _activeEffects.Add(new ActiveEffect(CreateRuntimeCard(effect.title, effect.type, effect.value, effect.remaining)));
    }
}
public partial class TradeCardModifiers
{
    public void CaptureSave(CaravanSaveData data)
    {
        data.saleBonus = _pendingSaleBonus; data.ignoreTax = _ignoreTaxActive;
        data.saleBoost = _pendingSalePriceBoost; data.purchaseDiscount = _pendingPurchaseDiscount;
    }
    public void RestoreSave(CaravanSaveData data)
    {
        _pendingSaleBonus = data.saleBonus; _ignoreTaxActive = data.ignoreTax;
        _pendingSalePriceBoost = data.saleBoost; _pendingPurchaseDiscount = data.purchaseDiscount;
    }
}
public partial class AITrader
{
    public TraderSave CaptureSave(SaveGameCatalog catalog)
    {
        var saved = new TraderSave { profile = catalog.Id(_profile), city = GameSaveService.SceneId(CurrentCity),
            initiativeDelta = Initiative - _profile.initiative, eliminated = IsEliminated,
            cityVisitTurn = CityVisitTurn,
            gold = Gold, route = _pathController.CaptureRoute(), position = transform.position, visible = gameObject.activeSelf };
        // Товары ботов сохраняются по ID каталога, как груз игрока.
        foreach (var item in Inventory.GetAll()) saved.goods.Add(new GoodsSave { id = catalog.Id(item.Key),
            quantity = item.Value, averagePrice = GetAveragePurchasePrice(item.Key) });
        return saved;
    }
    public void RestoreSave(TraderSave saved, SaveGameCatalog catalog)
    {
        Gold = saved.gold; CurrentCity = GameSaveService.Resolve<City>(saved.city);
        Initiative = Mathf.Max(0, _profile.initiative + saved.initiativeDelta);
        IsEliminated = saved.eliminated;
        CityVisitTurn = saved.cityVisitTurn;
        Inventory.Clear(); _avgPurchasePrices.Clear();
        foreach (var good in saved.goods)
        {
            // Старые сохранения содержат пустые записи и названия товаров вместо ID каталога.
            if (good.quantity == 0) continue;
            var item = GameSaveService.ResolveTraderItem(catalog, good.id);
            Inventory.Add(item, good.quantity); _avgPurchasePrices[item] = good.averagePrice;
        }
        if (IsEliminated) { Eliminate(); return; }
        _pathController.RestoreRoute(saved.route); _chosenPath = _pathController.CurrentPath;
        _state = _chosenPath != null ? TraderState.OnPath : TraderState.InCity;
        if (!_pathController.HasActivePath)
            transform.position = CurrentCity != null ? CurrentCity.transform.position : saved.position;
        gameObject.SetActive(saved.visible);
    }
}
public partial class AITurnManager
{
    public bool IsReady => _turnQueue != null;
    public bool IsProcessing => _isProcessing;
    public void CaptureSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        if (_isProcessing) throw new InvalidOperationException("Сохранение во время исполнения ИИ запрещено.");
        data.aiTurn = _turnQueue.TurnNumber;
        data.botDifficulty = Difficulty;
        data.traders = _aiTraders.Select(trader => trader.CaptureSave(catalog)).ToList();
    }
    public void RestoreSave(CaravanSaveData data, SaveGameCatalog catalog)
    {
        for (int i = 0; i < _aiTraders.Count; i++) _aiTraders[i].RestoreSave(data.traders[i], catalog);
        _turnQueue.RestoreTurnNumber(data.aiTurn);
    }
    public bool MatchesSave(CaravanSaveData data, SaveGameCatalog catalog) =>
        data.traders.Count == _aiTraders.Count && _aiTraders.Select(trader => trader.CaptureSave(catalog).profile)
            .SequenceEqual(data.traders.Select(trader => trader.profile));
}
public partial class GameJournal
{
    public void RestoreEntries(List<JournalEntryData> entries)
    { Clear(); foreach (var entry in entries) { _questEntries.Add(entry); SpawnEntry(entry); } }
}
namespace StorySystem
{
    public partial class StoryStateAdapter
    {
        public void CaptureSave(StorySave data)
        { data.city = _lastVisitedCityId; data.collected = _collectedEventCardIds.ToList(); data.hired = _hiredUnitTypes.ToList(); }
        public void RestoreSave(StorySave data)
        {
            _lastVisitedCityId = data.city; _collectedEventCardIds.Clear(); _hiredUnitTypes.Clear();
            foreach (var id in data.collected) _collectedEventCardIds.Add(id);
            foreach (var id in data.hired) _hiredUnitTypes.Add(id);
        }
    }
    public partial class StoryManager
    {
        public void CaptureSave(StorySave data)
        {
            data.shown = GetShownBeatIds(); data.pending = _pendingBeats.Select(beat => beat.beatId).ToList();
            data.current = _currentBeat != null ? _currentBeat.beatId : null;
            if (questJournal != null) data.entries = questJournal.GetAllEntries();
        }
        public bool MatchesSave(StorySave data) => data.shown.Concat(data.pending)
            .Concat(string.IsNullOrEmpty(data.current) ? Array.Empty<string>() : new[] { data.current })
            .All(id => allBeats.Any(beat => beat != null && beat.beatId == id));
        public void RestoreSave(StorySave data)
        {
            LoadShownBeatIds(data.shown); _pendingBeats.Clear(); _currentBeat = null;
            storyWindowUI?.Hide();
            foreach (var id in data.pending) _pendingBeats.Enqueue(allBeats.Single(beat => beat.beatId == id));
            questJournal?.LoadEntries(data.entries);
            if (!string.IsNullOrEmpty(data.current))
            {
                _currentBeat = allBeats.Single(beat => beat.beatId == data.current);
                storyWindowUI?.Show(_currentBeat, OnWindowClosed);
            }
        }
    }
}
