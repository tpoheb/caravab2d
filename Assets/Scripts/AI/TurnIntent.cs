using System.Collections.Generic;

/// <summary>
/// Намерение торговца на один ход.
/// Формируется в PlanTurn(), применяется в ExecuteTurn().
/// Использует City и PathCellInitializer напрямую — без координат.
/// </summary>
public class TurnIntent
{
    public ITrader Trader { get; set; }

    /// <summary>Путь по которому торговец хочет двинуться из текущего города.</summary>
    public PathCellInitializer SelectedPath { get; set; }

    /// <summary>
    /// Торговец выезжает из города на SelectedPath. За дорогу соревнуются только выезды:
    /// кто уже едет по маршруту, продолжает движение всегда.
    /// </summary>
    public bool Departs { get; set; }

    /// <summary>Все выезды заняты. Уведомление отправляется при исполнении хода.</summary>
    public PathCellInitializer BlockedPath { get; set; }

    // Прогноз этого бота для согласования планов в фоне. Живой рынок здесь не хранится.
    internal TradeForecast Forecast { get; set; }

    /// <summary>Список товаров для покупки в текущем городе.</summary>
    public List<TradeOrder> BuyOrders { get; set; } = new List<TradeOrder>();

    /// <summary>Список товаров для продажи в текущем городе.</summary>
    public List<TradeOrder> SellOrders { get; set; } = new List<TradeOrder>();
}

/// <summary>Одна торговая заявка: товар и количество.</summary>
public class TradeOrder
{
    /// <summary>Товар — ссылка-идентификатор из снимка; заявка исполняется на главном потоке.</summary>
    public Item Item   { get; set; }
    public int  Amount { get; set; }

    /// <summary>
    /// Предел трат на покупку (бюджет сложности бота); 0 — без предела.
    /// Если другой торговец поднял цену после снимка, бот купит меньше, но не выйдет за бюджет.
    /// </summary>
    public int MaxCost { get; set; }
}
