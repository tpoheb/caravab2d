using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Один караван на город за круг. Новички занимают места после уже ожидающих.</summary>
internal sealed class CityInitiative
{
    private readonly int _turn;
    private readonly Dictionary<City, int> _lastVisit = new();
    private readonly List<(City city, int initiative, Action<int> assign)> _arrivals = new();

    public CityInitiative(int turn) => _turn = turn;

    public void Add(City city, int reservedTurn, int initiative, Action<int> assign)
    {
        if (city == null) return;
        if (reservedTurn >= _turn)
        {
            _lastVisit.TryGetValue(city, out int last);
            _lastVisit[city] = Math.Max(last, reservedTurn);
        }
        else _arrivals.Add((city, initiative, assign));
    }

    public void AddBots(IEnumerable<AITrader> bots)
    {
        foreach (var bot in bots)
        {
            if (bot.IsEliminated) continue;
            // В стартовых городах нет очереди. С последней клетки бот входит до планирования.
            City city = bot.IsOnPath
                ? (bot.RemainingSteps == 0 ? bot.ChosenPath.FinishCity : null)
                : (bot.CityVisitTurn >= _turn ? bot.CurrentCity : null);
            Add(city, bot.CityVisitTurn, bot.Initiative, value => bot.CityVisitTurn = value);
        }
    }

    public void Assign()
    {
        // Устойчивая сортировка сохраняет порядок мест, затем профилей ботов при равенстве.
        foreach (var arrival in _arrivals.OrderByDescending(entry => entry.initiative))
        {
            int slot = _lastVisit.TryGetValue(arrival.city, out int last) ? last + 1 : _turn;
            _lastVisit[arrival.city] = slot;
            arrival.assign(slot);
        }
    }
}
