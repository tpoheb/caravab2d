using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class TeamSystem : MonoBehaviour
{
    [Header("Player Systems")]
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerStats playerStats;

    public List<TeamMember> CurrentTeam { get; private set; } = new List<TeamMember>();
    public int CurrentMoney => playerInventory.Money;

    private void Awake()
    {
        if (playerInventory == null)
            playerInventory = GetComponent<PlayerInventory>();
        // Характеристики партии — компонент PlayerStats объекта Managers, назначается в Inspector.
        if (playerStats == null)
            Debug.LogError("[TeamSystem] Не назначен компонент характеристик игрока (PlayerStats).", this);
    }

    public bool TryHireUnit(UnitData unitData)
    {
        if (GameManager.Instance != null && GameManager.Instance.WaitingForCity) return false;
        if (IsSpecialtyTaken(unitData.specialty))
        {
            GameLog.Info($"[TeamSystem] В команде уже есть {unitData.specialty}!");
            return false;
        }
        if (!playerInventory.TrySpendMoney(unitData.hireCost))
        {
            GameLog.Info("[TeamSystem] Недостаточно денег!");
            return false;
        }

        var newMember = new TeamMember(unitData);
        CurrentTeam.Add(newMember);
        newMember.ApplyBonuses(playerStats);
        RefreshInitiative();
        return true;
    }

    public bool IsSpecialtyTaken(UnitSpecialty specialty)
    {
        foreach (var member in CurrentTeam)
            if (member.unitData.specialty == specialty)
                return true;
        return false;
    }

    /// <summary>Сколько единиц веса надо освободить перед добровольным увольнением.</summary>
    public int ExcessWeightAfterFiring(TeamMember member)
    {
        int bonus = member.unitData.capacityBonus;
        if (bonus <= 0) return 0;
        int capacity = Mathf.Max(0, playerStats.Capacity - bonus);
        return Mathf.Max(0, playerInventory.GetCurrentWeight() - capacity);
    }

    public void FireUnit(TeamMember member)
    {
        if (GameManager.Instance != null && GameManager.Instance.WaitingForCity) return;
        if (member == null || ExcessWeightAfterFiring(member) > 0) return;
        RemoveMember(member);
    }

    private void RemoveMember(TeamMember member)
    {
        if (!CurrentTeam.Remove(member)) return;
        member.RemoveBonuses(playerStats);
        RefreshInitiative();
    }

    private void RefreshInitiative() =>
        playerStats.SetCrewInitiative(CurrentTeam.Sum(member => member.unitData.initiativeBonus));

    internal int BattleInitiativeChange(bool victory) => victory ? 1 : playerStats.PermanentInitiative > 0 ? -1 : 0;
    internal void ApplyBattleInitiative(int change) => playerStats.ModifyInitiative(change);

    /// <summary>
    /// Увольняет случайного члена команды без выплаты.
    /// Вызывается ShadowEffectManager для эффекта "Зов Мглы".
    /// Возвращает false если команда пуста.
    /// </summary>
    public bool FireRandomCrewMember()
    {
        if (CurrentTeam.Count == 0)
            return false;

        int index = GameRandom.Range(0, CurrentTeam.Count);
        TeamMember victim = CurrentTeam[index];

        GameLog.Info($"[TeamSystem] Зов Мглы: уходит {victim.unitData.unitName}.");
        // Вынужденный уход не отменяется из-за веса. Караван сохраняет груз до ближайшего рынка.
        RemoveMember(victim);
        return true;
    }

    /// <summary>Жалованье за шаг — обязательный расход: при нехватке списывается остаток до нуля.</summary>
    public void PaySalaries()
    {
        int total = CalculateTotalSalary();
        int payment = playerInventory.PayMandatory(total);
        if (payment < total)
            Debug.LogWarning($"[TeamSystem] Не хватило денег на жалованье: списано {payment} из {total}.");
    }

    /// <summary>Разовая доплата к обычному жалованью за шаг; кошелёк не уходит в минус.</summary>
    public int PayAdditionalCityWages(float additionalMultiplier)
    {
        if (playerInventory == null || additionalMultiplier <= 0f) return 0;
        int requested = Mathf.Max(0, Mathf.RoundToInt(CalculateTotalSalary() * additionalMultiplier));
        int payment = playerInventory.PayMandatory(requested);
        GameLog.Info($"[TeamSystem] Доплата жалованья в городе: {payment} из {requested} фелсов.");
        return payment;
    }

    private int CalculateTotalSalary()
    {
        int total = 0;
        foreach (var member in CurrentTeam)
            total += member.unitData.salaryPerTurn;
        return total;
    }

    public int GetTotalAttack()
    {
        // Бонусы команды уже включены в PlayerStats при найме или загрузке сохранения.
        return playerStats != null ? playerStats.Attack : 0;
    }

    public void AddMoney(int amount) => playerInventory.AddMoney(amount);
    // Обязательная потеря: при нехватке денег списываем остаток до нуля.
    // Покупки и найм по-прежнему используют TrySpendMoney и могут быть отклонены.
    public void RemoveMoney(int amount) => playerInventory.PayMandatory(amount);
}
