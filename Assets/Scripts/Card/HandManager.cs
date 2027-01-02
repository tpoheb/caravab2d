using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>
/// Управляет картами в руке игрока.
///
/// Торговые карты (SaleBonus, IgnoreTax, SalePriceBoost, PurchaseDiscount)
/// публикуют события через TradeCardEvents → TradeCardModifiers.
///
/// Метки фаз и применимость эффекта проверяются и для UI, и для прямого вызова UseCard.
/// Снижение штрафа накапливается в посткомбате и расходуется при завершении хода.
/// </summary>
public partial class HandManager : MonoBehaviour
{
    public static HandManager Instance { get; private set; }

    [Header("Зависимости")]
    [SerializeField] private BattleManager       battleManager;
    [SerializeField] private ShadowEffectManager effectManager;
    [SerializeField] private PlayerInventory     playerInventory;

    [Header("Настройки руки")]
    [SerializeField] private int                maxHandSize = 5;
    [SerializeField] private List<HandCardData> currentHand = new List<HandCardData>();

    [Header("Пул наград")]
    [SerializeField] private List<HandCardData> rewardPool = new List<HandCardData>();

    [Header("UI")]
    [SerializeField] private Transform  handTransform;
    [SerializeField] private GameObject cardPrefab;
    [Tooltip("Кнопка закрытия руки в городе: дочерний объект handTransform вне раскладки. " +
             "Создаётся пунктом Tools → UI → Кнопка закрытия руки.")]
    [SerializeField] private Button     cityCloseButton;

    private float _pendingPenaltyReduction;
    private bool _cityHandOpen;
    private bool _wasInCity;
    public bool IsCityHandOpen => _cityHandOpen;
    public int CardCount => currentHand.Count;
    internal HandCardData CardAt(int index) => index >= 0 && index < currentHand.Count ? currentHand[index] : null;
    public float PendingPenaltyReduction => Mathf.Clamp01(_pendingPenaltyReduction);

    public float ConsumePenaltyReduction()
    {
        float reduction = Mathf.Clamp01(_pendingPenaltyReduction);
        _pendingPenaltyReduction = 0f;
        return reduction;
    }

    public void ClearEncounterEffects() => _pendingPenaltyReduction = 0f;

    public bool CanUseCard(int index)
    {
        if (GameManager.IsGameplayBlocked) return false;
        if (index < 0 || index >= currentHand.Count || currentHand[index] == null) return false;
        var game = GameManager.Instance;
        if (game == null) return false;
        var card = currentHand[index];
        if (!System.Enum.IsDefined(typeof(HandCardData.CardEffectType), card.effectType)) return false;
        if (!string.IsNullOrEmpty(card.unavailableReason)) return false;
        if ((card.playTiming & game.CurrentHandTiming) == 0) return false;

        // Метка задаёт окно; дополнительно проверяем, что эффект применим сейчас.
        switch (card.effectType)
        {
            case HandCardData.CardEffectType.Unsupported:
            case HandCardData.CardEffectType.ChooseDice:
                return false;
            case HandCardData.CardEffectType.RetryBattle:
                return game.State == GameState.PostEncounter && battleManager != null && battleManager.CanRetry;
            case HandCardData.CardEffectType.WithdrawBattle:
                return game.State == GameState.PostEncounter && battleManager != null && battleManager.CanWithdraw;
            case HandCardData.CardEffectType.BoostDice:
                return game.State == GameState.InBattle && battleManager != null && battleManager.IsActive && battleManager.HasDiceRoll;
            case HandCardData.CardEffectType.CloseBattleBonus:
                return game.State == GameState.InBattle && battleManager != null && battleManager.IsCloseBattle;
            case HandCardData.CardEffectType.IgnoreAttackPenalties:
            case HandCardData.CardEffectType.RiskAttackBonus:
            case HandCardData.CardEffectType.AttackFloor:
                return (game.State == GameState.PreparingEncounter || game.State == GameState.InBattle) &&
                    battleManager != null && battleManager.IsActive;
            case HandCardData.CardEffectType.UndoEventPenalty:
                return game.State == GameState.PostEncounter && CardManager.Instance != null && CardManager.Instance.CanUndoEventPenalty;
            case HandCardData.CardEffectType.RedrawEvent:
                return (game.State == GameState.PreparingEncounter || game.State == GameState.ResolvingEvent) &&
                    CardManager.Instance != null && CardManager.Instance.CanRedrawEvent;
            case HandCardData.CardEffectType.CancelEvent:
                return (game.State == GameState.PreparingEncounter || game.State == GameState.ResolvingEvent) &&
                    CardManager.Instance != null && CardManager.Instance.CurrentCard is ShadowCardData;
            case HandCardData.CardEffectType.PeekEncounter:
                return game.State == GameState.DrawingCard && CardManager.Instance != null && CardManager.Instance.CanPreview;

            case HandCardData.CardEffectType.Reroll:
                return game.State == GameState.InBattle && battleManager != null &&
                       battleManager.IsActive && battleManager.HasDiceRoll;
            case HandCardData.CardEffectType.AddBonus:
            case HandCardData.CardEffectType.EnemyAttackDebuff:
            case HandCardData.CardEffectType.EscapeBattle:
                return (game.State == GameState.PreparingEncounter || game.State == GameState.InBattle) &&
                       battleManager != null && battleManager.IsActive;
            case HandCardData.CardEffectType.BattlePenaltyReduce:
                return game.State == GameState.PostEncounter && battleManager != null && battleManager.IsDefeat;
            case HandCardData.CardEffectType.CancelCard:
                return (game.State == GameState.PreparingEncounter || game.State == GameState.ResolvingEvent) &&
                       CardManager.Instance != null && CardManager.Instance.CurrentCard != null;
            case HandCardData.CardEffectType.CapacityBoost:
            case HandCardData.CardEffectType.GoldBoost:
                return effectManager != null;
            default:
                return true;
        }
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        if (cityCloseButton != null)
        {
            cityCloseButton.onClick.AddListener(CloseCityHand);
            UIButtonSound.Attach(cityCloseButton);
        }
    }

    private void OnDestroy()
    {
        if (cityCloseButton != null) cityCloseButton.onClick.RemoveListener(CloseCityHand);
    }

    private void Start() => RefreshUI();

    // ── Управление картами ────────────────────────────────────────────────

    public bool AddCard(HandCardData card)
    {
        if (card == null) return false;
        if (currentHand.Count >= maxHandSize)
        {
            Debug.LogWarning("[HandManager] Рука полна!");
            return false;
        }
        currentHand.Add(card);
        GameLog.Info($"[HandManager] Добавлена карта '{card.cardName}'.");
        RefreshUI();
        return true;
    }

    public void UseCard(int index)
    {
        if (index < 0 || index >= currentHand.Count) return;

        if (!CanUseCard(index))
        {
            Debug.LogWarning("[HandManager] Карта недоступна в текущей фазе.");
            return;
        }
        ExecuteCardEffect(currentHand[index], index);
        RefreshUI();
    }

    public void DiscardCard(int index)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (index < 0 || index >= currentHand.Count) return;
        GameLog.Info($"[HandManager] Сброшена карта '{currentHand[index].cardName}'.");
        currentHand.RemoveAt(index);
        RefreshUI();
    }

    public void GiveRandomReward()
    {
        if (rewardPool == null || rewardPool.Count == 0)
        {
            Debug.LogError("[HandManager] Пул наград пуст!");
            return;
        }
        var available = rewardPool.FindAll(card => card != null &&
            string.IsNullOrEmpty(card.unavailableReason) && card.effectType != HandCardData.CardEffectType.Unsupported);
        if (available.Count > 0) AddCard(available[GameRandom.Range(0, available.Count)]);
    }

    // ── Диспетчер эффектов ────────────────────────────────────────────────

    private void ExecuteCardEffect(HandCardData card, int index)
    {
        switch (card.effectType)
        {
            case HandCardData.CardEffectType.RetryBattle:
                ConsumeCard(index); battleManager.RetryBattle(card.value); break;
            case HandCardData.CardEffectType.IgnoreAttackPenalties:
                ConsumeCard(index); battleManager.IgnoreAttackPenalties(); break;
            case HandCardData.CardEffectType.RiskAttackBonus:
                ConsumeCard(index); battleManager.AddRiskBonus(card.value); break;
            case HandCardData.CardEffectType.BoostDice:
                ConsumeCard(index); battleManager.BoostDice(card.value); break;
            case HandCardData.CardEffectType.AttackFloor:
                ConsumeCard(index); battleManager.EnsureBaseAttack(); break;
            case HandCardData.CardEffectType.CloseBattleBonus:
                ConsumeCard(index); battleManager.AddAttackBonus(card.value); break;
            case HandCardData.CardEffectType.WithdrawBattle:
                ConsumeCard(index); battleManager.WithdrawBattle(); break;
            case HandCardData.CardEffectType.UndoEventPenalty:
                ConsumeCard(index); CardManager.Instance.UndoEventPenalty(); break;
            case HandCardData.CardEffectType.RedrawEvent:
                ConsumeCard(index); CardManager.Instance.RedrawEvent(); break;
            case HandCardData.CardEffectType.PeekEncounter:
                ConsumeCard(index); CardManager.Instance.PreviewNextCard(); break;
            case HandCardData.CardEffectType.CancelEvent:
                ConsumeCard(index); CardManager.Instance.CancelCurrentCard(); break;

            // ── Существующие боевые/тактические ──────────────────────────

            case HandCardData.CardEffectType.Reroll:
                ConsumeCard(index);
                battleManager.RequestNewRoll();
                break;

            case HandCardData.CardEffectType.AddBonus:
                ConsumeCard(index);
                battleManager.AddAttackBonus(card.value);
                GameLog.Info($"[HandManager] AddBonus: +{card.value} к атаке команды.");
                break;

            case HandCardData.CardEffectType.CapacityBoost:
                ConsumeCard(index);
                effectManager.ApplyTransientCard(ShadowEffectType.Capacity, card.value, duration: 1);
                GameLog.Info($"[HandManager] CapacityBoost: +{card.value} к грузоподъёмности на 1 ход.");
                break;

            case HandCardData.CardEffectType.GoldBoost:
                ConsumeCard(index);
                effectManager.ApplyTransientCard(ShadowEffectType.BonusTrade, card.value, duration: 0);
                GameLog.Info($"[HandManager] GoldBoost: +{card.value}% к следующей сделке.");
                break;

            case HandCardData.CardEffectType.EscapeBattle:
                ConsumeCard(index);
                battleManager.ForceEndBattle(escaped: true);
                GameLog.Info("[HandManager] EscapeBattle: бой избегнут.");
                break;

            case HandCardData.CardEffectType.CancelCard:
                ConsumeCard(index);
                CardManager.Instance.CancelCurrentCard();
                GameLog.Info("[HandManager] CancelCard: текущая карта отменена.");
                break;

            // ── Новые торговые (публикуют событие) ───────────────────────

            case HandCardData.CardEffectType.SaleBonus:
                ConsumeCard(index);
                TradeCardEvents.SaleBonusActivated(card.value);
                GameLog.Info($"[HandManager] SaleBonus: +{card.value} монет к продаже.");
                break;

            case HandCardData.CardEffectType.IgnoreTax:
                ConsumeCard(index);
                TradeCardEvents.IgnoreTaxActivated();
                GameLog.Info("[HandManager] IgnoreTax: пошлина будет проигнорирована.");
                break;

            case HandCardData.CardEffectType.SalePriceBoost:
                ConsumeCard(index);
                TradeCardEvents.SalePriceBoostActivated(card.value * 0.01f);
                GameLog.Info($"[HandManager] SalePriceBoost: +{card.value}% к цене продажи.");
                break;

            case HandCardData.CardEffectType.PurchaseDiscount:
                ConsumeCard(index);
                TradeCardEvents.PurchaseDiscountActivated(card.value * 0.01f);
                GameLog.Info($"[HandManager] PurchaseDiscount: -{card.value}% к цене покупки.");
                break;

            // ── Новые боевые (Consume-паттерн) ───────────────────────────

            case HandCardData.CardEffectType.EnemyAttackDebuff:
                ConsumeCard(index);
                battleManager.AddEnemyAttackDebuff(card.value);
                GameLog.Info($"[HandManager] EnemyDebuff: -{card.value} к атаке противника.");
                break;

            case HandCardData.CardEffectType.BattlePenaltyReduce:
                _pendingPenaltyReduction += card.value * 0.01f;
                ConsumeCard(index);
                battleManager.RefreshPostCombatPreview();
                GameLog.Info($"[HandManager] PenaltyReduce: -{card.value}% штрафа после поражения.");
                break;

            default:
                Debug.LogWarning($"[HandManager] Неизвестный тип эффекта: {card.effectType}");
                break;
        }
    }

    // ── UI ────────────────────────────────────────────────────────────────

    public void ToggleCityHand()
    {
        if (GameManager.IsGameplayBlocked || GameManager.Instance == null ||
            GameManager.Instance.State != GameState.InCity) return;
        // Явный запрос открытия не сбрасывается при первом обновлении в городе.
        _wasInCity = true;
        _cityHandOpen = !_cityHandOpen;
        RefreshUI();
        UIAudioService.Play(_cityHandOpen ? UIAudioCue.Open : UIAudioCue.Close);
    }

    /// <summary>Кнопка закрытия в открытой руке: панель руки перекрывает кнопку вызова в городе.</summary>
    public void CloseCityHand()
    {
        if (_cityHandOpen) ToggleCityHand();
    }

    public void RefreshUI()
    {
        bool inCity = GameManager.Instance != null &&
            (GameManager.Instance.State == GameState.InCity || GameManager.Instance.State == GameState.WaitingInCity);
        // Каждый приезд начинает с закрытой руки; обновления карт не закрывают её повторно.
        if (!inCity || !_wasInCity || GameManager.Instance.State == GameState.WaitingInCity) _cityHandOpen = false;
        _wasInCity = inCity;
        if (handTransform == null) return;

        bool roadBattle = GameManager.Instance != null && GameManager.Instance.State == GameState.RoadBattleResult;
        handTransform.gameObject.SetActive(!roadBattle && (!inCity || _cityHandOpen));
        // В пути рука видна постоянно, закрывать её нечего.
        if (cityCloseButton != null) cityCloseButton.gameObject.SetActive(inCity && _cityHandOpen);
        if (cardPrefab == null) return;

        foreach (Transform child in handTransform)
        {
            if (cityCloseButton != null && child == cityCloseButton.transform) continue;
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }

        for (int i = 0; i < currentHand.Count; i++)
        {
            GameObject obj  = Instantiate(cardPrefab, handTransform);
            UIButtonSound.AttachHierarchy(obj);
            var        slot = obj.GetComponent<CardSlotUI>();
            slot?.Setup(currentHand[i], i);
        }
        // Новые карты добавляются в конец; кнопка остаётся поверх них.
        if (cityCloseButton != null) cityCloseButton.transform.SetAsLastSibling();
    }

    // ── Вспомогательные ───────────────────────────────────────────────────

    private void ConsumeCard(int index)
    {
        currentHand.RemoveAt(index);
        RefreshUI();
    }
}
