using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Окно «Инфо»: инвентарь и активные эффекты игрока.
/// Открывается кнопкой в TopBar, закрывается той же кнопкой или крестиком.
///
/// Подключение:
///   1. Создай Panel в Canvas поверх остальных элементов
///   2. Добавь ScrollView внутрь для списка товаров
///   3. Повесь этот компонент на корневой объект панели
///   4. Назначь ссылки в инспекторе
///   5. Кнопку в TopBar подключи к методу Toggle()
/// </summary>
public class InventoryPanel : MonoBehaviour
{
    [Header("Зависимости")]
    [SerializeField] private PlayerInventory playerInventory;

    [Header("UI")]
    [SerializeField] private GameObject panel;
    [SerializeField] private Transform  itemsContainer;
    [SerializeField] private GameObject inventoryItemPrefab;
    [SerializeField] private Button     closeButton;
    [SerializeField] private TMP_Text   totalWeightText;
    [SerializeField] private TMP_Text   emptyLabel;

    private readonly List<GameObject> _rows = new List<GameObject>();
    private TMP_Text _effectsText;
    private string _lastEffects;
    private float _nextEffectsRefresh;

    // ------------------------------------------------------------------
    // Unity
    // ------------------------------------------------------------------

    private void Awake()
    {
        if (closeButton != null)
            closeButton.onClick.AddListener(Close);

        // Панель из сцены может впервые получить Awake прямо во время Open().
        // Не закрываем её здесь: исходная видимость задана в сцене.
    }

    // ------------------------------------------------------------------
    // Публичные методы — вызываются из кнопок TopBar
    // ------------------------------------------------------------------

    /// <summary>Переключить видимость панели.</summary>
    public void Toggle()
    {
        if (panel.activeSelf)
            Close();
        else
            Open();
    }

    public void Open()
    {
        UIAudioService.SetPanelActive(panel, true);
        Refresh();
    }

    public void Close()
    {
        UIAudioService.SetPanelActive(panel, false);
        ClearRows();
    }

    // ------------------------------------------------------------------
    // Обновление данных
    // ------------------------------------------------------------------

    private void Refresh()
    {
        ClearRows();

        if (playerInventory == null)
        {
            Debug.LogError("[InventoryPanel] PlayerInventory не назначен!");
            return;
        }

        var items = playerInventory.Items;

        bool isEmpty = items == null || items.Count == 0;
        // Пустой инвентарь не должен перекрывать или скрывать список эффектов.
        if (emptyLabel != null) emptyLabel.gameObject.SetActive(false);
        if (isEmpty) AddTextRow("EmptyInventoryText", "Инвентарь пуст.");

        if (items != null) foreach (var entry in items)
        {
            if (entry.item == null || entry.quantity <= 0) continue;

            var go  = Instantiate(inventoryItemPrefab, itemsContainer);
            var row = go.GetComponent<InventoryItemUI>();

            if (row != null)
                row.Setup(entry.item.itemName, entry.quantity, entry.averagePurchasePrice);

            _rows.Add(go);
        }

        // Итоговый вес
        if (totalWeightText != null)
        {
            int current = playerInventory.GetCurrentWeight();
            int max     = playerInventory.GetRemainingCapacity() + current;
            totalWeightText.text = $"Вес: {current}/{max}";
        }

        AddTextRow("ActiveEffectsHeading", "Активные эффекты");
        _lastEffects = DescribeEffects();
        _effectsText = AddTextRow("ActiveEffectsText", _lastEffects);
        Canvas.ForceUpdateCanvases();
        var scroll = itemsContainer.GetComponentInParent<ScrollRect>();
        if (scroll != null) { scroll.StopMovement(); scroll.verticalNormalizedPosition = 1; }
    }

    // Обновляем только текст эффектов, не сбрасывая прокрутку открытого окна.
    private void Update()
    {
        if (panel == null || !panel.activeInHierarchy || _effectsText == null ||
            Time.unscaledTime < _nextEffectsRefresh) return;
        _nextEffectsRefresh = Time.unscaledTime + .25f;
        string description = DescribeEffects();
        if (description == _lastEffects) return;
        _lastEffects = description;
        _effectsText.text = description;
        ResizeTextRow(_effectsText);
    }

    private TMP_Text AddTextRow(string objectName, string text)
    {
        var go = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(itemsContainer, false);
        var label = go.GetComponent<TextMeshProUGUI>();
        var style = emptyLabel != null ? emptyLabel : totalWeightText;
        if (style != null) { label.font = style.font; label.color = style.color; }
        label.fontSize = 26;
        label.alignment = TextAlignmentOptions.TopLeft;
        label.richText = false;
        label.raycastTarget = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.text = text;
        var scroll = itemsContainer.GetComponentInParent<ScrollRect>();
        float width = scroll != null && scroll.viewport != null
            ? scroll.viewport.rect.width - 32 : ((RectTransform)itemsContainer).rect.width;
        label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(100, width));
        ResizeTextRow(label);
        _rows.Add(go);
        return label;
    }

    private static void ResizeTextRow(TMP_Text label)
    {
        float height = label.GetPreferredValues(label.text, label.rectTransform.rect.width, Mathf.Infinity).y + 20;
        label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
    }

    private void ClearRows()
    {
        foreach (var row in _rows)
            if (row != null) { row.SetActive(false); Destroy(row); }
        _rows.Clear();
        _effectsText = null;
    }
    private static string DescribeEffects()
    {
        var text = new System.Text.StringBuilder();
        var manager = GameSaveService.Find<ShadowEffectManager>();
        if (manager != null)
        {
            foreach (var effect in manager.GetActiveEffects())
            {
                string stat = effect.Type switch
                {
                    ShadowEffectType.Attack => "Атака",
                    ShadowEffectType.Capacity => "Грузоподъёмность",
                    ShadowEffectType.Bargain => "Торг",
                    ShadowEffectType.TeamStats => "Характеристики команды",
                    _ => "Эффект"
                };
                string title = string.IsNullOrEmpty(effect.Name) || effect.Name.StartsWith("[Transient]")
                    ? "Эффект карты руки" : effect.Name;
                string unit = effect.Type == ShadowEffectType.TeamStats ? "%" : "";
                text.AppendLine(title).AppendLine($"{stat}: {effect.Value:+0;-0;0}{unit} · Осталось ходов: {effect.RemainingTurns}").AppendLine();
            }
            if (manager.HasPendingWagePenalty)
                text.AppendLine("Дополнительное жалованье\nОдна дополнительная выплата при следующем прибытии в город.\n");
            if (manager.PendingCityTradeBonus != 0)
                text.AppendLine($"Торговый бонус: {manager.PendingCityTradeBonus:+0.##;-0.##;0}%\nАктивируется при прибытии в город для следующей продажи.\n");
        }
        var trade = GameSaveService.Find<TradeCardModifiers>();
        if (trade != null)
        {
            if (trade.PendingSaleBonus != 0)
                text.AppendLine($"Бонус следующей продажи: {trade.PendingSaleBonus:+0;-0;0} дин.\n");
            if (trade.PendingSalePriceBoost != 0)
                text.AppendLine($"Цена следующей продажи: {trade.PendingSalePriceBoost * 100:+0.##;-0.##;0}%\n");
            if (trade.PendingPurchaseDiscount != 0)
                text.AppendLine($"Скидка следующей покупки: {trade.PendingPurchaseDiscount:P0}\n");
        }
        if (text.Length == 0) text.Append("Активных эффектов нет.");
        else text.Append("Длительность уменьшается в конце вашего хода.\nБоевые модификаторы текущей встречи показаны в окне боя.");
        return text.ToString();
    }
}
