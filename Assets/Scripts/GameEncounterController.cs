using System;
using UnityEngine;

/// <summary>
/// Встреча на клетке: подготовка, событие/бой и постфаза.
/// Фаза принадлежит GameManager; контроллер меняет её только через переданный callback.
/// Не управляет движением, номером хода, эффектами конца хода или очередью ИИ.
/// </summary>
public sealed class GameEncounterController
{
    private readonly DiceSystem _diceSystem;
    private readonly BattleManager _battleManager;
    private readonly CardManager _cardManager;
    private readonly HandManager _handManager;
    private readonly Func<GameState> _getState;
    private readonly Action<GameState> _setState;
    private readonly Action _updatePhaseUI, _endPlayerTurn;
    private bool _pendingBattle;

    public GameEncounterController(DiceSystem dice, BattleManager battle, CardManager cards,
        HandManager hand, Func<GameState> getState,
        Action<GameState> setState, Action updatePhaseUI, Action endPlayerTurn)
    {
        _diceSystem = dice; _battleManager = battle; _cardManager = cards; _handManager = hand;
        _getState = getState; _setState = setState;
        _updatePhaseUI = updatePhaseUI; _endPlayerTurn = endPlayerTurn;
    }

    private GameState State => _getState();
    private void SetState(GameState state) => _setState(state);
    private void UpdatePhaseUI() => _updatePhaseUI();
    private void EndPlayerTurn() => _endPlayerTurn();

    public bool PendingBattle => _pendingBattle;
    public void ResetBattleFlag() => _pendingBattle = false;

    public void CompleteEncounter()
    {
        if (_pendingBattle) _battleManager.SettleBattle();
        _pendingBattle = false;
        _handManager?.ClearEncounterEffects();
    }

    // Формат сохранения остаётся прежним; восстановление не запускает бросок или встречу.
    public void RestoreState(bool pendingBattle) => _pendingBattle = pendingBattle;

    public HandCardData.PlayTiming CurrentHandTiming => State switch
    {
        GameState.InCity => HandCardData.PlayTiming.InCity,
        GameState.DrawingCard => HandCardData.PlayTiming.BeforeCellEvent,
        GameState.PreparingEncounter when _cardManager.CurrentCard is BattleCardData
            => HandCardData.PlayTiming.BeforeBattle,
        GameState.PreparingEncounter when _cardManager.CurrentCard is ShadowCardData
            => HandCardData.PlayTiming.BeforeEvent,
        GameState.InBattle => HandCardData.PlayTiming.DuringBattle,
        GameState.ResolvingEvent => HandCardData.PlayTiming.DuringEvent,
        GameState.PostEncounter when _cardManager.CurrentCard is BattleCardData
            => HandCardData.PlayTiming.AfterBattle,
        GameState.PostEncounter when _cardManager.CurrentCard is ShadowCardData
            => HandCardData.PlayTiming.AfterEvent,
        _ => HandCardData.PlayTiming.None,
    };

    public bool CanAdvancePhase => !GameManager.IsGameplayBlocked &&
        (State == GameState.PreparingEncounter || State == GameState.ResolvingEvent ||
         State == GameState.PostEncounter || State == GameState.RoadBattleResult ||
         (State == GameState.InBattle && _battleManager.HasDiceRoll));

    public void OnShadowCardRevealed()
    {
        _pendingBattle = false;
        BeginPreparation();
    }

    public void OnBattleCardRevealed()
    {
        _pendingBattle = true;
        BeginPreparation();
    }

    private void BeginPreparation()
    {
        SetState(GameState.PreparingEncounter);
    }

    public void OnBattleForceEnded()
    {
        _pendingBattle = false;
        SetState(GameState.PostEncounter);
        GameLog.Info("[GameManager] Бой пропущен через EscapeBattle.");
    }

    public void OnCardCancelled()
    {
        _pendingBattle = false;
        SetState(GameState.PostEncounter);
        GameLog.Info("[GameManager] Карта отменена или колода пуста.");
    }

    public void AdvancePhase()
    {
        if (!CanAdvancePhase)
        {
            Debug.LogWarning($"[GameManager] Продолжение фазы недоступно: {State}.");
            return;
        }

        switch (State)
        {
            case GameState.PreparingEncounter:
                if (_pendingBattle)
                {
                    SetState(GameState.InBattle);
                    _diceSystem.RollDice();
                }
                else SetState(GameState.ResolvingEvent);
                break;

            case GameState.InBattle:
                _battleManager.FinalizeBattle();
                SetState(GameState.PostEncounter);
                break;

            case GameState.ResolvingEvent:
                _cardManager.ResolveCurrentEvent();
                SetState(GameState.PostEncounter);
                break;

            case GameState.PostEncounter:
            case GameState.RoadBattleResult:
                EndPlayerTurn();
                break;
        }
    }

    public void OnDiceRolled(int value)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (State != GameState.InBattle || !_pendingBattle) return;
        _battleManager.ExecuteBattle(value);
        UpdatePhaseUI();
        _handManager?.RefreshUI();
    }
}
