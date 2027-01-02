using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Характеристики каравана в текущей партии. Живёт в игровой сцене (объект Managers)
/// и заполняется из ассета PlayerStatsConfig; состояние не переживает сцену и не попадает в ассет.
/// </summary>
public partial class PlayerStats : MonoBehaviour
{
    [Header("Стартовые значения")]
    [SerializeField] private PlayerStatsConfig config;

    private int _currentAttack;
    private int _currentBargain;
    private int _currentCapacity;
    private int _initiativeDelta;
    private int _crewInitiative;

    // Накопленный множитель команды (100 = норма, 50 = лихорадка -50%).
    // Стек нужен, потому что несколько эффектов TeamStats могут висеть одновременно.
    private List<int> _teamMultiplierStack = new List<int>();

    public PlayerStatsConfig Config => config;

    public int Attack   => ApplyMultipliers(_currentAttack, _teamMultiplierStack);
    public int Bargain  => ApplyMultipliers(_currentBargain, _teamMultiplierStack);
    public int Capacity => _currentCapacity; // грузоподъёмность не масштабируется командой
    public int Initiative => PermanentInitiative + _crewInitiative;
    internal int PermanentInitiative => BaseInitiative + _initiativeDelta;
    internal int BaseInitiative => config != null ? config.BaseInitiative : 0;

    public event Action OnStatsChanged;

    // ──────────────────────────────────────────────────────────────────────

    // Awake раньше любого Start: системы получают готовые характеристики.
    private void Awake() => Initialize();

    /// <summary>Назначает настройки и сбрасывает характеристики к ним (сборка сцены и проверки).</summary>
    public void Configure(PlayerStatsConfig value)
    {
        config = value;
        Initialize();
    }

    public void Initialize()
    {
        if (config == null)
            Debug.LogError("[PlayerStats] Не назначен ассет стартовых характеристик (PlayerStatsConfig).", this);

        _currentAttack   = config != null ? config.BaseAttack : 0;
        _currentBargain  = config != null ? config.BaseBargain : 0;
        _currentCapacity = config != null ? config.BaseCapacity : 0;
        _initiativeDelta = _crewInitiative = 0;
        _teamMultiplierStack = new List<int>();

        OnStatsChanged?.Invoke();
        GameLog.Info("[PlayerStats] Характеристики сброшены к начальным значениям.");
    }

    // ── Прямые изменения ──────────────────────────────────────────────────

    public void ModifyAttack(int value)
    {
        _currentAttack += value;
        OnStatsChanged?.Invoke();
    }

    public void ModifyBargain(int value)
    {
        _currentBargain += value;
        OnStatsChanged?.Invoke();
    }

    public void ModifyCapacity(int value)
    {
        _currentCapacity += value;
        OnStatsChanged?.Invoke();
    }

    // Штраф не расходует временные очки команды. В старых сохранениях поправка равна нулю.
    public void ModifyInitiative(int amount)
    {
        _initiativeDelta = Mathf.Max(-BaseInitiative, _initiativeDelta + amount);
        OnStatsChanged?.Invoke();
    }

    internal void SetCrewInitiative(int value)
    {
        _crewInitiative = value;
        OnStatsChanged?.Invoke();
    }

    // ── Командный множитель (Лихорадка и подобные) ────────────────────────

    /// <summary>
    /// Применяет множитель к боевым характеристикам команды.
    /// percent = -50 означает «×0.5»; +20 — «×1.2».
    /// Вызывается ShadowEffectManager при применении карты TeamStats.
    /// </summary>
    public void ApplyTeamStatsMultiplier(int percent)
    {
        _teamMultiplierStack.Add(percent);
        OnStatsChanged?.Invoke();
        GameLog.Info($"[PlayerStats] TeamMultiplier добавлен: {percent:+0;-0}%. " +
                  $"Стек: [{string.Join(", ", _teamMultiplierStack)}]");
    }

    /// <summary>
    /// Убирает один экземпляр множителя из стека (откат по истечении эффекта).
    /// Вызывается ShadowEffectManager в ProcessTurn когда duration → 0.
    /// </summary>
    public void RevertTeamStatsMultiplier(int percent)
    {
        if (_teamMultiplierStack.Remove(percent))
        {
            OnStatsChanged?.Invoke();
            GameLog.Info($"[PlayerStats] TeamMultiplier снят: {percent:+0;-0}%. " +
                      $"Стек: [{string.Join(", ", _teamMultiplierStack)}]");
        }
        else
        {
            Debug.LogWarning($"[PlayerStats] RevertTeamStatsMultiplier: значение {percent} не найдено в стеке.");
        }
    }

    // ── Приватные ────────────────────────────────────────────────────────

    /// <summary>
    /// Перемножает все активные множители из стека.
    /// Порядок не важен — итог одинаков.
    /// </summary>
    internal static int ApplyMultipliers(int baseValue, List<int> multipliers)
    {
        if (multipliers == null || multipliers.Count == 0)
            return baseValue;

        float result = baseValue;
        foreach (int pct in multipliers)
            result *= (100f + pct) / 100f;

        return Mathf.RoundToInt(result);
    }
}
