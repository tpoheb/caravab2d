using UnityEngine;

/// <summary>
/// Стартовые характеристики каравана. Только настройки: состояние партии хранит компонент PlayerStats.
/// GUID скрипта унаследован от прежнего ассета PlayerStats, поэтому существующий ассет и сохранения его находят.
/// </summary>
[CreateAssetMenu(fileName = "New Player Stats", menuName = "Game/Player Stats")]
public sealed class PlayerStatsConfig : ScriptableObject
{
    [Header("Базовые характеристики (Начальные)")]
    [SerializeField, Range(1, 100)]   private int _baseAttack   = 10;
    [SerializeField, Range(-20, 20)]  private int _baseBargain  = 1;
    [SerializeField, Range(10, 5000)] private int _baseCapacity = 50;
    [SerializeField, Min(0)] private int _baseInitiative = 5;

    public int BaseAttack   => _baseAttack;
    public int BaseBargain  => _baseBargain;
    public int BaseCapacity => _baseCapacity;
    public int BaseInitiative => _baseInitiative;
}
