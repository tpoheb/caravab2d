using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class InventoryItem
{
    public Item item;
    public int quantity;
    public float averagePurchasePrice;
}

public partial class PlayerInventory : MonoBehaviour
{
    [Header("Настройки")]
    [SerializeField] private int startMoney = 1000;
    [SerializeField] private PlayerStats playerStats;

    [Header("Товары")]
    [SerializeField] private List<InventoryItem> items = new List<InventoryItem>();

    private int _money;
    public int Money
    {
        get => _money;
        set
        {
            int balance = Mathf.Max(0, value);
            if (_money == balance) return;
            _money = balance;
            OnMoneyChanged?.Invoke();
        }
    }
    public IReadOnlyList<InventoryItem> Items => items.AsReadOnly();

    public event System.Action OnInventoryChanged;
    public event System.Action OnMoneyChanged;

    private void Awake()
    {
        ValidateReferences();
        Money = startMoney;
    }

    private void ValidateReferences()
    {
        if (playerStats == null)
            Debug.LogError("[PlayerInventory] Не назначен компонент характеристик игрока (PlayerStats).", this);
    }

    #region Inventory Operations

    public bool AddItem(Item item, int quantity, int totalTransactionCost = 0)
    {
        if (item == null || quantity <= 0 || totalTransactionCost < 0)
            return false;

        if (!CanCarryItem(item, quantity))
        {
            Debug.LogWarning($"[PlayerInventory] Нельзя добавить {quantity} ед. {item.itemName}: недостаточно грузоподъёмности.");
            return false;
        }

        var existing = items.Find(i => i.item == item);
        if (existing != null)
        {
            float currentTotalValue = existing.quantity * existing.averagePurchasePrice;
            existing.quantity += quantity;
            existing.averagePurchasePrice = (currentTotalValue + totalTransactionCost) / existing.quantity;
        }
        else
        {
            float initialAvgPrice = (float)totalTransactionCost / quantity;
            items.Add(new InventoryItem
            {
                item = item,
                quantity = quantity,
                averagePurchasePrice = initialAvgPrice
            });
        }

        OnInventoryChanged?.Invoke();
        return true;
    }

    public float GetItemAveragePrice(Item item)
    {
        var existing = items.Find(i => i.item == item);
        return existing != null ? existing.averagePurchasePrice : 0f;
    }

    public bool RemoveItem(Item item, int quantity)
    {
        if (item == null || quantity <= 0)
            return false;

        var existing = items.Find(i => i.item == item);
        if (existing == null || existing.quantity < quantity)
            return false;

        existing.quantity -= quantity;
        if (existing.quantity <= 0)
            items.Remove(existing);

        OnInventoryChanged?.Invoke();
        return true;
    }

    public int GetItemStock(Item item)
    {
        if (item == null) return 0;
        return items.Find(i => i.item == item)?.quantity ?? 0;
    }

    public bool HasItem(Item item, int minQuantity = 1) =>
        item != null && minQuantity > 0 && GetItemStock(item) >= minQuantity;

    #endregion

    #region Money Operations

    /// <summary>Добровольная трата (покупка, найм, гильдия): при нехватке денег отклоняется целиком.</summary>
    public bool TrySpendMoney(int amount)
    {
        if (amount < 0 || Money < amount || GameManager.IsGameOverActive)
            return false;

        Money -= amount;
        return true;
    }

    /// <summary>
    /// Обязательный расход (жалованье, штрафы): списывает до нуля без долга.
    /// Нулевой баланс завершает партию. Возвращает фактически списанную сумму.
    /// </summary>
    public int PayMandatory(int amount)
    {
        if (amount <= 0 || GameManager.IsGameOverActive) return 0;
        int payment = Mathf.Min(amount, Money);
        Money -= payment;
        return payment;
    }

    public void AddMoney(int amount)
    {
        Money += amount;
    }

    #endregion

    #region Capacity Calculations

    public bool CanCarryItem(Item item, int quantity) =>
        item != null && quantity > 0 && item.weight >= 0 && playerStats != null &&
        (long)GetCurrentWeight() + (long)item.weight * quantity <= playerStats.Capacity &&
        (long)GetItemStock(item) + quantity <= int.MaxValue;

    public bool CanCarryMore(int weightToAdd) =>
        playerStats != null && weightToAdd >= 0 &&
        (long)GetCurrentWeight() + weightToAdd <= playerStats.Capacity;

    public int GetCurrentWeight()
    {
        int total = 0;
        foreach (var item in items)
            total += item.item.weight * item.quantity;
        return total;
    }

    public int GetRemainingCapacity() =>
        playerStats != null ? playerStats.Capacity - GetCurrentWeight() : 0;

    #endregion
}
