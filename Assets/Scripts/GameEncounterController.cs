using System;
using UnityEngine;

/// <summary>
/// Встреча на клетке: подготовка, событие/бой, выбор кубика и постфаза.
/// Фаза принадлежит GameManager; контроллер меняет её только через переданный callback.
/// Не управляет движением, номером хода, эффектами конца хода или очередью ИИ.
/// </summary>
public sealed class GameEncounterController
{
    private readonly DiceSystem _diceSystem;
    private readonly BattleManager _battleManager;
    private readonly CardManager _cardManager;
    private readonly HandManager _handManager;
    private readonly GameObject _diceChoicePanel;
    private readonly Func<GameState> _getState;
    private readonly Action<GameState> _setState;
    private readonly Action _updatePhaseUI, _endPlayerTurn;
    private bool _pendingBattle;
    private int? _selectedDiceValue;
    private bool _awaitingDiceChoice;

    public GameEncounterController(DiceSystem dice, BattleManager battle, CardManager cards,
        HandManager hand, GameObject dicePanel, Func<GameState> getState,
        Action<GameState> setState, Action updatePhaseUI, Action endPlayerTurn)
    {
        _diceSystem = dice; _battleManager = battle; _cardManager = cards; _handManager = hand;
        _diceChoicePanel = dicePanel; _getState = getState; _setState = setState;
        _updatePhaseUI = updatePhaseUI; _endPlayerTurn = endPlayerTurn;
    }

    private GameState State => _getState();
    private void SetState(GameState state) => _setState(state);
    private void UpdatePhaseUI() => _updatePhaseUI();
    private void EndPlayerTurn() => _endPlayerTurn();

    public bool PendingBattle => _pendingBattle;
    public int? SelectedDiceValue => _selectedDiceValue;
    public bool IsChoosingDice => _awaitingDiceChoice;
    public void ResetBattleFlag() => _pendingBattle = false;

    public void CompleteEncounter()
    {
        if (_pendingBattle) _battleManager.SettleBattle();
        _pendingBattle = false;
        _handManager?.ClearEncounterEffects();
        CloseDiceChoice();
    }

    // Формат сохранения остаётся прежним; восстановление не запускает бросок или встречу.
    public void RestoreState(bool pendingBattle, int? selectedDice, bool choosingDice)
    {
        _pendingBattle = pendingBattle;
        _selectedDiceValue = selectedDice;
        _awaitingDiceChoice = choosingDice;
        if (_diceChoicePanel != null) _diceChoicePanel.SetActive(choosingDice);
    }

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

    public bool CanAdvancePhase => !GameManager.IsGameplayBlocked && !_awaitingDiceChoice &&
        (State == GameState.PreparingEncounter || State == GameState.ResolvingEvent ||
         State == GameState.PostEncounter ||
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
        _selectedDiceValue = null;
        _awaitingDiceChoice = false;
        SetState(GameState.PreparingEncounter);
    }

    public void OnBattleForceEnded()
    {
        _pendingBattle = false;
        CloseDiceChoice();
        SetState(GameState.PostEncounter);
        Debug.Log("[GameManager] Бой пропущен через EscapeBattle.");
    }

    public void OnCardCancelled()
    {
        _pendingBattle = false;
        CloseDiceChoice();
        SetState(GameState.PostEncounter);
        Debug.Log("[GameManager] Карта отменена или колода пуста.");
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
                    if (_selectedDiceValue.HasValue) OnDiceRolled(_selectedDiceValue.Value);
                    else _diceSystem.RollDice();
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
                EndPlayerTurn();
                break;
        }
    }

    private void CloseDiceChoice()
    {
        _awaitingDiceChoice = false;
        _selectedDiceValue = null;
        if (_diceChoicePanel != null) _diceChoicePanel.SetActive(false);
    }

    public void OnDiceRolled(int value)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (State != GameState.InBattle || !_pendingBattle || _awaitingDiceChoice) return;
        _battleManager.ExecuteBattle(value);
        UpdatePhaseUI();
        _handManager?.RefreshUI();
    }

    public void PromptDiceChoice()
    {
        if (!_pendingBattle || (State != GameState.PreparingEncounter && State != GameState.InBattle)) return;
        _awaitingDiceChoice = true;
        UpdatePhaseUI();
        _handManager?.RefreshUI();
        if (_diceChoicePanel == null)
        {
            Debug.LogWarning("[GameManager] _diceChoicePanel не назначен в инспекторе. " +
                             "Автоматически выбираем максимум (6).");
            ApplyDiceChoice(6);
            return;
        }

        _diceChoicePanel.SetActive(true);
        // Кнопки в _diceChoicePanel настраиваются в инспекторе:
        // каждая кнопка вызывает GameManager.Instance.OnDiceChoiceSelected(N)
    }

    public void OnDiceChoiceSelected(int value)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (!_awaitingDiceChoice) return;
        value = Mathf.Clamp(value, 1, 6);
        if (_diceChoicePanel != null) _diceChoicePanel.SetActive(false);
        ApplyDiceChoice(value);
    }

    private void ApplyDiceChoice(int value)
    {
        _awaitingDiceChoice = false;
        Debug.Log($"[GameManager] ChooseDice: выбрано {value}.");
        if (State == GameState.PreparingEncounter) _selectedDiceValue = value;
        else OnDiceRolled(value);
        UpdatePhaseUI();
        _handManager?.RefreshUI();
    }
}
