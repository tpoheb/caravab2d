using System.Collections.Generic;

/// <summary>
/// Груз торговца ИИ: количество по ассету товара. Используется только на главном потоке;
/// для планирования груз копируется в TraderSnapshot.
/// </summary>
public class Inventory
{
    private readonly Dictionary<Item, int> _items = new Dictionary<Item, int>();

    public bool Has(Item item) => item != null && _items.TryGetValue(item, out var amount) && amount > 0;

    public int GetAmount(Item item) => item != null && _items.TryGetValue(item, out var amount) ? amount : 0;

    public void Add(Item item, int amount)
    {
        if (item == null || amount <= 0) return;
        _items[item] = GetAmount(item) + amount;
    }

    public bool Remove(Item item, int amount)
    {
        if (amount <= 0 || GetAmount(item) < amount) return false;
        int left = _items[item] - amount;
        if (left > 0) _items[item] = left;
        else _items.Remove(item);
        return true;
    }

    public IReadOnlyDictionary<Item, int> GetAll() => _items;
    public void Clear() => _items.Clear();
}
