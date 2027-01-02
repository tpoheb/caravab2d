using UnityEngine;
using System.Collections.Generic;

public partial class CityManager : MonoBehaviour
{
    [Header("Зависимости")]
    [SerializeField] private CityPanel cityPanel;
    [SerializeField] private PlayerToken playerToken;
    [SerializeField] private ShadowEffectManager _effectManager;
    [SerializeField] private TeamSystem _teamSystem;
    [SerializeField] private TradeCardModifiers _tradeModifiers;

    [Header("Данные")]
    [SerializeField] private List<City> allCities;

    private readonly HashSet<City> _visitedCities = new();
    public bool HasVisited(City city) => city != null && _visitedCities.Contains(city);
    public IReadOnlyCollection<City> VisitedCities => _visitedCities;
    public PlayerToken Player => playerToken;

    public void RestoreVisits(IEnumerable<City> cities, City lastCity)
    {
        _visitedCities.Clear();
        if (cities != null)
            foreach (var city in cities)
                if (city != null) _visitedCities.Add(city);
        if (lastCity != null) _visitedCities.Add(lastCity);
    }

    private City lastArrivedCity;
    private Dictionary<City, Vector3> _cityPositions = new();

    /// <summary>Текущий город, в котором находится игрок.</summary>
    public City PlayerCurrentCity => lastArrivedCity;

    /// <summary>Список всех городов на сцене (только для чтения).</summary>
    public IReadOnlyList<City> AllCities => allCities;

    /// <summary>Возвращает сохранённую при старте мировую позицию города.</summary>
    public Vector3 GetCityPosition(City city)
        => _cityPositions.TryGetValue(city, out var pos) ? pos : city.transform.position;

    // --------------------
    // ЖИЗНЕННЫЙ ЦИКЛ
    // --------------------

    private void Awake()
    {
        InitializeCities();
        ValidateReferences();
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    // --------------------
    // ИНИЦИАЛИЗАЦИЯ
    // --------------------

    private void InitializeCities()
    {
        if (allCities == null || allCities.Count == 0) return;

        foreach (City city in allCities)
        {
            if (city != null)
            {
                city.InitRuntimeData();
            }
        }

        GameLog.Info("CityManager: Все данные городов успешно скопированы для PlayMode (Runtime).");
    }
    // --------------------
    // ПОДПИСКИ
    // --------------------

    private void Subscribe()
    {
        if (playerToken != null)
            playerToken.OnArrivedAtCity += HandlePlayerArrivedAtCity;
        TradeUIManager.OnTradeClosedRequest += HandleTradeClosed;
    }

    private void Unsubscribe()
    {
        if (playerToken != null)
            playerToken.OnArrivedAtCity -= HandlePlayerArrivedAtCity;
        TradeUIManager.OnTradeClosedRequest -= HandleTradeClosed;
    }

    // --------------------
    // ЛОГИКА
    // --------------------

    private void HandlePlayerArrivedAtCity(City city)
    {
        if (city == null)
        {
            Debug.LogWarning("CityManager: Получен null-город");
            return;
        }
        lastArrivedCity = city;
        _visitedCities.Add(city);
        ApplyDeferredCityEffects();
        GameLog.Info($"CityManager: Игрок прибыл в город {city.CityName}");
        OpenCityPanel(city);
    }

    private void ApplyDeferredCityEffects()
    {
        if (_effectManager == null) return;
        if (_teamSystem != null)
        {
            float multiplier = _effectManager.OnEnterCity();
            // Обычное жалованье платится за дорожный шаг. В городе списывается только доплата.
            if (multiplier > 1f) _teamSystem.PayAdditionalCityWages(multiplier - 1f);
        }
        if (_tradeModifiers != null)
            _tradeModifiers.AddDeferredCityBonus(_effectManager.ConsumeBonusTrade() * 0.01f);
    }

    private void HandleTradeClosed() => ReopenCity();

    public void ReopenCity()
    {
        if (lastArrivedCity == null)
        {
            Debug.LogWarning("CityManager: Нечего переоткрывать — город не сохранён");
            return;
        }
        GameLog.Info($"CityManager: Возврат к панели города {lastArrivedCity.CityName}");
        OpenCityPanel(lastArrivedCity);
    }

    private void OpenCityPanel(City city)
    {
        if (cityPanel == null)
        {
            Debug.LogError("CityManager: CityPanel не назначен");
            return;
        }
        cityPanel.OpenPanel(city);
    }

    // --------------------
    // ВАЛИДАЦИЯ
    // --------------------

    private void ValidateReferences()
    {
        if (cityPanel == null)
            Debug.LogError("CityManager: CityPanel не назначен");
        if (playerToken == null)
            Debug.LogError("CityManager: PlayerToken не назначен");
        if (_effectManager == null || _teamSystem == null || _tradeModifiers == null)
            Debug.LogWarning("CityManager: Не назначены зависимости отложенных городских эффектов");
        if (allCities == null || allCities.Count == 0)
            Debug.LogWarning("CityManager: Список городов пуст или не задан");
    }
}
