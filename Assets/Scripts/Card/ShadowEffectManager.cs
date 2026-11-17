using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Применяет и откатывает эффекты карт Тени.
/// ProcessTurn() вызывается из GameManager каждый EndTurn.
/// OnEnterCity() и ConsumeBonusTrade() — из CityManager.
/// </summary>
public partial class ShadowEffectManager : MonoBehaviour
{
    [Header("Зависимости")]
    [SerializeField] private PlayerStats      playerStats;
    [SerializeField] private PlayerInventory  playerInventory;
    [SerializeField] private TeamSystem       teamSystem;

    // ── Стек временных эффектов ──────────────────────────────────────────
    private readonly List<ActiveEffect> _activeEffects = new List<ActiveEffect>();

    // Данные эффектов, созданные менеджером во время игры (карты руки, загрузка).
    // Ассеты карт сюда не попадают и никогда не уничтожаются.
    private readonly HashSet<ShadowCardData> _runtimeCards = new HashSet<ShadowCardData>();

    // Снимок для интерфейса: просмотр не изменяет эффекты или данные карты.
    public readonly struct EffectSnapshot
    {
        public readonly string Name;
        public readonly ShadowEffectType Type;
        public readonly int Value, RemainingTurns;
        public EffectSnapshot(string name, ShadowEffectType type, int value, int remainingTurns)
        { Name = name; Type = type; Value = value; RemainingTurns = remainingTurns; }
    }

    public EffectSnapshot[] GetActiveEffects()
    {
        var result = new EffectSnapshot[_activeEffects.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var effect = _activeEffects[i];
            result[i] = new EffectSnapshot(effect.Data.cardName, effect.Data.effectType,
                effect.Data.value, effect.RemainingTurns);
        }
        return result;
    }

    public bool HasPendingWagePenalty => _wagePenaltyActive;
    public float PendingCityTradeBonus => _bonusTradePercent;

    // Карты нового набора меняют только атаку; сумма нужна для разовых боевых защит.
    public int AttackModifier
    {
        get { int sum = 0; foreach (var effect in _activeEffects)
            if (effect.Data.effectType == ShadowEffectType.Attack) sum += effect.Data.value;
            return sum; }
    }
    public int AttackPenaltyCompensation
    {
        get { int sum = 0; foreach (var effect in _activeEffects)
            if (effect.Data.effectType == ShadowEffectType.Attack && effect.Data.value < 0) sum -= effect.Data.value;
            return sum; }
    }

    public bool UndoAttackPenalty(ShadowCardData card)
    {
        if (card == null || card.effectType != ShadowEffectType.Attack || card.value >= 0) return false;
        for (int i = _activeEffects.Count - 1; i >= 0; i--)
        {
            var data = _activeEffects[i].Data;
            if (data.cardName != card.cardName || data.effectType != card.effectType || data.value != card.value) continue;
            RevertEffect(data); _activeEffects.RemoveAt(i); ReleaseRuntimeCard(data); return true;
        }
        return false;
    }

    // ── Отложенные флаги (применяются при входе в город) ────────────────
    private bool  _wagePenaltyActive  = false;
    private float _bonusTradePercent  = 0f;

    // ─────────────────────────────────────────────────────────────────────
    // Публичный API
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Применить эффект карты Тени.</summary>
    public void ApplyCard(ShadowCardData card)
    {
        if (card == null) return;

        switch (card.effectType)
        {
            case ShadowEffectType.Money:
                ApplyMoney(card.value);
                break;

            case ShadowEffectType.FireCrewMember:
                ApplyFireCrewMember();
                break;

            case ShadowEffectType.WagePenalty:
                _wagePenaltyActive = true;
                GameLog.Info("[ShadowEffectManager] WagePenalty: двойное жалованье в следующем городе.");
                break;

            case ShadowEffectType.BonusTrade:
                _bonusTradePercent += card.value;
                GameLog.Info($"[ShadowEffectManager] BonusTrade: +{card.value}% к выгоде в следующем городе.");
                break;

            // Временные эффекты идут в стек
            case ShadowEffectType.Attack:
            case ShadowEffectType.Capacity:
            case ShadowEffectType.Bargain:
            case ShadowEffectType.TeamStats:
                ApplyTemporary(card);
                break;

            default:
                Debug.LogWarning($"[ShadowEffectManager] Неизвестный тип эффекта: {card.effectType}");
                break;
        }
    }

    /// <summary>
    /// Применить карту Тени через обёртку ShadowCardData, созданную на лету
    /// (используется HandManager для CapacityBoost и аналогичных карт руки).
    /// </summary>
    public void ApplyTransientCard(ShadowEffectType type, int value, int duration = 1)
    {
        var card = CreateRuntimeCard($"[Transient] {type}", type, value, duration);
        ApplyCard(card);
        // Мгновенные и отложенные эффекты не хранят данные карты после применения.
        if (!IsActive(card)) ReleaseRuntimeCard(card);
    }

    private ShadowCardData CreateRuntimeCard(string cardName, ShadowEffectType type, int value, int duration)
    {
        var card = ScriptableObject.CreateInstance<ShadowCardData>();
        card.cardName    = cardName;
        card.effectType  = type;
        card.value       = value;
        card.isTemporary = duration > 0;
        card.duration    = duration;
        card.hideFlags   = HideFlags.DontSave;
        _runtimeCards.Add(card);
        return card;
    }

    private bool IsActive(ShadowCardData card)
    {
        foreach (var effect in _activeEffects)
            if (effect.Data == card) return true;
        return false;
    }

    /// <summary>Уничтожает данные эффекта, если их создал менеджер. Ассеты карт не трогает.</summary>
    private void ReleaseRuntimeCard(ShadowCardData card)
    {
        if (card == null || !_runtimeCards.Remove(card)) return;
        if (Application.isPlaying) Destroy(card);
        else DestroyImmediate(card);
    }

    private void ClearActiveEffects()
    {
        foreach (var effect in _activeEffects) ReleaseRuntimeCard(effect.Data);
        _activeEffects.Clear();
    }

    private void OnDestroy()
    {
        ClearActiveEffects();
        foreach (var card in new List<ShadowCardData>(_runtimeCards)) ReleaseRuntimeCard(card);
    }

    /// <summary>
    /// Тик в конце каждого хода — уменьшает счётчики и откатывает истёкшие эффекты.
    /// </summary>
    public void ProcessTurn()
    {
        for (int i = _activeEffects.Count - 1; i >= 0; i--)
        {
            _activeEffects[i].RemainingTurns--;
            if (_activeEffects[i].RemainingTurns <= 0)
            {
                var expired = _activeEffects[i].Data;
                RevertEffect(expired);
                GameLog.Info($"[ShadowEffectManager] Эффект '{expired.cardName}' истёк.");
                _activeEffects.RemoveAt(i);
                ReleaseRuntimeCard(expired);
            }
        }
    }

    /// <summary>
    /// Вызывается из CityManager при входе в город.
    /// Возвращает множитель жалованья: 1.0 = норма, 2.0 = двойное.
    /// </summary>
    public float OnEnterCity()
    {
        if (!_wagePenaltyActive) return 1f;

        _wagePenaltyActive = false;
        GameLog.Info("[ShadowEffectManager] WagePenalty применён: двойное жалованье.");
        return 2f;
    }

    /// <summary>
    /// Вызывается из CityManager при прибытии: процент передаётся в бонус следующей продажи.
    /// Возвращает накопленный % бонус и сбрасывает его.
    /// </summary>
    public float ConsumeBonusTrade()
    {
        float bonus = _bonusTradePercent;
        _bonusTradePercent = 0f;
        if (bonus > 0f)
            GameLog.Info($"[ShadowEffectManager] BonusTrade применён: +{bonus}%.");
        return bonus;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Приватные методы
    // ─────────────────────────────────────────────────────────────────────

    private void ApplyMoney(int amount)
    {
        if (playerInventory == null) return;

        // Штраф события обязателен, как жалованье и штраф боя: списывается до нуля.
        if (amount >= 0) playerInventory.AddMoney(amount);
        else             playerInventory.PayMandatory(-amount);

        GameLog.Info($"[ShadowEffectManager] Money: {amount:+0;-0} динаров.");
    }

    private void ApplyFireCrewMember()
    {
        if (teamSystem == null)
        {
            Debug.LogWarning("[ShadowEffectManager] TeamSystem не назначен — FireCrewMember пропущен.");
            return;
        }

        bool fired = teamSystem.FireRandomCrewMember();
        GameLog.Info(fired
            ? "[ShadowEffectManager] FireCrew: случайный член команды уволен."
            : "[ShadowEffectManager] FireCrew: команда уже пуста.");
    }

    private void ApplyTemporary(ShadowCardData card)
    {
        _activeEffects.Add(new ActiveEffect(card));
        ModifyStats(card.effectType, card.value);
        GameLog.Info($"[ShadowEffectManager] '{card.cardName}' применён на {card.duration} ходов.");
    }

    private void ModifyStats(ShadowEffectType type, int value)
    {
        if (playerStats == null) return;

        switch (type)
        {
            case ShadowEffectType.Attack:    playerStats.ModifyAttack(value);                  break;
            case ShadowEffectType.Capacity:  playerStats.ModifyCapacity(value);                break;
            case ShadowEffectType.Bargain:   playerStats.ModifyBargain(value);                 break;
            case ShadowEffectType.TeamStats: playerStats.ApplyTeamStatsMultiplier(value);      break;
        }
    }

    private void RevertEffect(ShadowCardData card)
    {
        if (card.effectType == ShadowEffectType.TeamStats)
            playerStats?.RevertTeamStatsMultiplier(card.value);
        else
            ModifyStats(card.effectType, -card.value);
    }

    // ─────────────────────────────────────────────────────────────────────

    private sealed class ActiveEffect
    {
        public ShadowCardData Data           { get; }
        public int            RemainingTurns { get; set; }

        public ActiveEffect(ShadowCardData data)
        {
            Data           = data;
            RemainingTurns = data.duration;
        }
    }
}
