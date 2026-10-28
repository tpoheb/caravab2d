using UnityEngine;

/// <summary>Действия карт руки с товарами. Сохраняет существующие варианты выбора товара.</summary>
public static class HandCardActions
{
    public static void PromptDoubleGoods(PlayerInventory playerInventory, GameObject doubleGoodsPanelPrefab)
    {
        if (GameManager.IsGameplayBlocked) return;
        if (playerInventory == null || playerInventory.Items.Count == 0)
        {
            Debug.LogWarning("[GameManager] PromptDoubleGoods: инвентарь пуст, удваивать нечего.");
            return;
        }

        if (doubleGoodsPanelPrefab == null)
        {
            // Заглушка: удваиваем первый попавшийся товар
            Debug.LogWarning("[GameManager] doubleGoodsPanelPrefab не назначен. " +
                             "Удваиваем первый товар в инвентаре.");
            playerInventory.DoubleGoods(playerInventory.Items[0].item);
            return;
        }

        // TODO: заменить на полноценный UI выбора товара (GoodsSelectorUI)
        // Пока удваиваем случайный товар из инвентаря
        var items = playerInventory.Items;
        var chosen = items[Random.Range(0, items.Count)].item;
        playerInventory.DoubleGoods(chosen);
        Debug.Log($"[GameManager] DoubleGoods: удвоен {chosen.name} (UI выбора не назначен).");
    }

    public static void DoubleGoods(PlayerInventory playerInventory, Item item)
    {
        if (GameManager.IsGameplayBlocked) return;
        playerInventory.DoubleGoods(item);
        Debug.Log($"[GameManager] DoubleGoods: выбран товар {item.name}.");
    }
}
