using UnityEngine;
using System;
using System.Collections.Generic;
using StorySystem;

public class TradeSystem : MonoBehaviour
{
    // --- ИЗДАТЕЛЬ (События) ---
    public static event Action<City> OnTradeRequest; 

    // --- Зависимости (Системы) ---
    [Header("Системы и Зависимости")]
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerStats playerStats;
    [SerializeField] private TradeUIManager tradeUIManager; 
    
    // --- НОВОЕ: Глобальная экономика ---
    [Header("Глобальная экономика")]
    [SerializeField] private PlayerToken playerToken; // Ссылка на фишку для отслеживания шагов

    [Tooltip("Единственный список городов сцены: их цены восстанавливаются после шага игрока")]
    [SerializeField] private CityManager cityManager;

    // --- Данные ---
    private City _currentCity; 

    private void Awake()
    {
        // Подписываемся на собственное статическое событие
        OnTradeRequest += OpenTrade; 
        
        // НОВОЕ: Подписываемся на шаги игрока
        if (playerToken != null)
        {
            playerToken.OnStepCompleted += RegenerateGlobalEconomy;
        }
        
        ValidateReferences();
    }

    private void OnDestroy()
    {
        // Обязательная отписка
        OnTradeRequest -= OpenTrade;

        // НОВОЕ: Отписка от шагов
        if (playerToken != null)
        {
            playerToken.OnStepCompleted -= RegenerateGlobalEconomy;
        }
    }

    // --- Главный вход (Вызывается через событие OnTradeRequest) ---
    private void OpenTrade(City city)
    {
        // ИСПРАВЛЕНИЕ: Используем RuntimeData вместо CityData
        if (city == null || city.RuntimeData == null) 
        {
            Debug.LogError("Попытка открыть торговлю с пустым городом или данными города!");
            return;
        }

        _currentCity = city;
        tradeUIManager.OpenTradePanel(_currentCity.RuntimeData, playerInventory); 
        GameLog.Info($"Открытие торговли с городом: {_currentCity.CityName}");
    }

    /// <summary>Цена одной единицы с учётом торга и активных карточных бонусов.</summary>
    public int GetUnitPrice(CityData.CityItem cityItem, bool isBuying)
        => TradeTransactionHandler.GetTransactionPrice(cityItem, 1, isBuying, playerStats);

    /// <summary>
    /// Рынок для команды сделки без открытия панели: у наблюдателей сетевой партии торговое окно не открывалось,
    /// поэтому команда задаёт город ходящего игрока явно.
    /// </summary>
    public void SetMarketCity(City city)
    {
        if (city != null && city.RuntimeData != null) _currentCity = city;
    }

    /// <summary>Строка рынка текущего города для товара (команда сделки передаёт только товар).</summary>
    public CityData.CityItem FindCityItem(Item item) =>
        item == null ? null : _currentCity?.RuntimeData?.items.Find(entry => entry.item == item);

    // --- Методы, вызываемые командами сделок (PlayerCommands) ---
    public void BuyItem(CityData.CityItem cityItem, int quantity)
    {
        if (GameManager.IsGameplayBlocked || (GameManager.Instance != null && GameManager.Instance.WaitingForCity)) return;
        // ИСПРАВЛЕНИЕ: Используем RuntimeData
        if (_currentCity?.RuntimeData == null) return;

        bool success = TradeTransactionHandler.ProcessBuyTransaction(cityItem, quantity,
            _currentCity.RuntimeData, playerInventory, playerStats, out int totalCost);

        if (success && cityItem?.item != null)
        {
            GameEvents.ItemBought(cityItem.item.itemName, quantity, totalCost, _currentCity.CityName);
        }

        UIAudioService.Play(success ? UIAudioCue.Success : UIAudioCue.Reject);
        UpdateTradeUI();
    }

    public void SellItem(CityData.CityItem cityItem, int quantity)
    {
        if (GameManager.IsGameplayBlocked || (GameManager.Instance != null && GameManager.Instance.WaitingForCity)) return;
        // ИСПРАВЛЕНИЕ: Используем RuntimeData
        if (_currentCity?.RuntimeData == null) return;

        bool success = TradeTransactionHandler.ProcessSellTransaction(cityItem, quantity,
            _currentCity.RuntimeData, playerInventory, playerStats, out int totalValue);
    
        if (success && cityItem?.item != null)
        {
            GameEvents.ItemSold(cityItem.item.itemName, quantity, totalValue, _currentCity.CityName);
        }

        UIAudioService.Play(success ? UIAudioCue.Success : UIAudioCue.Reject);
        UpdateTradeUI();
    }

    private void UpdateTradeUI()
    {
        tradeUIManager.UpdateMoneyUI(playerInventory, _currentCity.RuntimeData);
        tradeUIManager.RefreshItemStocks(playerInventory);
    }

    public void CloseTrade()
    {
        tradeUIManager.CloseTradePanel();
    }

    // --- НОВОЕ: Метод регенерации экономики ---
    /// <summary>
    /// Вызывается автоматически после каждого шага PlayerToken.
    /// </summary>
    private void RegenerateGlobalEconomy()
    {
        var cities = cityManager != null ? cityManager.AllCities : null;
        if (cities == null || cities.Count == 0) return;

        foreach (var city in cities)
        {
            // ИСПРАВЛЕНИЕ: Проверяем наличие рантайм-копии и обращаемся к ней
            if (city == null || city.RuntimeData == null || city.RuntimeData.items == null) continue;

            foreach (var cityItem in city.RuntimeData.items)
            {
                cityItem.RegeneratePrice();
            }
        }
        
        // Опционально: можно добавить лог для проверки, что цены обновляются
        // GameLog.Info("TradeSystem: Экономика сделала шаг, цены обновлены.");
    }

    private void ValidateReferences()
    {
        if (playerInventory == null) Debug.LogError($"{nameof(PlayerInventory)} не назначен!");
        if (playerStats == null) Debug.LogError($"{nameof(PlayerStats)} не назначен!");
        if (tradeUIManager == null) Debug.LogError($"{nameof(TradeUIManager)} не назначен!");
        
        if (playerToken == null) Debug.LogWarning("TradeSystem: PlayerToken не назначен, цены не будут обновляться по ходам.");
        if (cityManager == null) Debug.LogWarning("TradeSystem: CityManager не назначен, цены городов не будут восстанавливаться по ходам.");
    }

    public static void RequestTrade(City city)
    {
        OnTradeRequest?.Invoke(city);
    }
    
    // ИСПРАВЛЕНИЕ: Возвращаем RuntimeData
    public CityData CurrentCityData => _currentCity?.RuntimeData;
}
