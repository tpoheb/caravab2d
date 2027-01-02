using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

/// <summary>Одно проверяемое автосохранение с атомарной заменой файла.</summary>
public static class GameSaveService
{
    [Serializable] private sealed class Envelope { public string checksum, payload; }
    public static string SavePath => Path.Combine(Application.persistentDataPath, "caravan-autosave.json");
    // Проверки редактора используют отдельный каталог, не затрагивая партии пользователя.
    public static string OverridePath { get; set; }
    private static string CurrentPath => OverridePath ?? SavePath;

    public static bool TryRead(out CaravanSaveData data, out string error)
    {
        data = null; error = null;
        if (!File.Exists(CurrentPath)) return false;
        try
        {
            var envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(CurrentPath));
            if (envelope == null || string.IsNullOrEmpty(envelope.payload) || Hash(envelope.payload) != envelope.checksum)
                throw new InvalidDataException("Файл сохранения повреждён.");
            data = JsonUtility.FromJson<CaravanSaveData>(envelope.payload);
            if (data == null || data.version != 1 || data.turn < 1 || !IsStablePhase(data.phase))
                throw new InvalidDataException("Сохранение несовместимо с этой версией игры.");
            return true;
        }
        // InvalidDataException не наследует IOException: без явной проверки повреждённый файл ломал главное меню.
        catch (Exception exception) when (exception is IOException || exception is InvalidDataException ||
            exception is ArgumentException || exception is UnauthorizedAccessException ||
            exception is NotSupportedException || exception is System.Security.SecurityException ||
            exception is NullReferenceException)
        { error = exception.Message; data = null; return false; }
    }

    public static bool TrySave(out string error)
    {
        error = null;
        // Сетевая партия не должна перезаписать автосохранение одиночной игры.
        if (GameManager.IsOnlineSession) { error = "Сетевая партия не сохраняется."; return false; }
        try
        {
            if (GameManager.Instance == null || ApplicationFlow.Instance == null)
                throw new InvalidOperationException("Системы сохранения ещё не готовы.");
            Write(GameManager.Instance.CaptureSave(ApplicationFlow.Instance.Catalog));
            return true;
        }
        catch (Exception exception)
        { error = "Не удалось сохранить партию: " + exception.Message; Debug.LogWarning(error); return false; }
    }

    public static void TryAutosave()
    {
        if (ApplicationFlow.Instance != null && !ApplicationFlow.Instance.IsRestoring && !GameManager.IsOnlineSession)
            ApplicationFlow.Instance.NotifySaveResult(TrySave(out var error), error);
    }

    public static void Write(CaravanSaveData data)
    {
        string payload = JsonUtility.ToJson(data);
        string json = JsonUtility.ToJson(new Envelope { checksum = Hash(payload), payload = payload }, true);
        Directory.CreateDirectory(Path.GetDirectoryName(CurrentPath));
        string temporary = CurrentPath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
        { writer.Write(json); writer.Flush(); stream.Flush(true); }
        if (File.Exists(CurrentPath)) File.Replace(temporary, CurrentPath, null);
        else File.Move(temporary, CurrentPath);
    }

    private static string Hash(string payload)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(payload)));
    }

    /// <summary>
    /// JSON снимка для сравнения партий (сверка сетевой партии, проверка повтора команд): без времени сохранения
    /// и без координат скрытых фишек — загрузка ставит скрытую фишку в город, живая игра оставляет её на клетке.
    /// </summary>
    public static string ComparableJson(CaravanSaveData data)
    {
        var copy = JsonUtility.FromJson<CaravanSaveData>(JsonUtility.ToJson(data));
        copy.savedAt = null;
        if (!copy.playerVisible) copy.playerPosition = Vector3.zero;
        foreach (var seat in copy.seats) if (!seat.playerVisible) seat.playerPosition = Vector3.zero;
        foreach (var trader in copy.traders) if (!trader.visible) trader.position = Vector3.zero;
        return JsonUtility.ToJson(copy);
    }

    public static T Find<T>() where T : Component => UnityEngine.Object.FindObjectsByType<T>(
        FindObjectsInactive.Include).FirstOrDefault(value =>
            GameManager.Instance != null && value.gameObject.scene == GameManager.Instance.gameObject.scene);

    public static string SceneId(Component value)
    {
        if (value == null) return null;
        string key = value.name;
        for (var node = value.transform; node.parent != null; node = node.parent)
            key = node.parent.name + "/" + node.GetSiblingIndex() + ":" + key;
        return key;
    }
    public static T Resolve<T>(string id) where T : Component
    {
        if (string.IsNullOrEmpty(id)) return null;
        var found = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include)
            .Where(value => GameManager.Instance != null &&
                value.gameObject.scene == GameManager.Instance.gameObject.scene && SceneId(value) == id).ToArray();
        if (found.Length == 1) return found[0];
        throw new InvalidDataException("Объект сцены недоступен в сохранении: " + id);
    }

    public static void Validate(CaravanSaveData data, SaveGameCatalog catalog)
    {
        if (!IsStablePhase(data.phase) || data.turn < 1)
            throw new InvalidDataException("Некорректное состояние партии.");
        bool waiting = data.cityVisitTurn > data.turn;
        if ((data.phase == GameState.WaitingInCity && (!waiting || string.IsNullOrEmpty(data.city) ||
             !string.IsNullOrEmpty(data.playerRoute.path))) || (data.phase == GameState.InCity && waiting))
            throw new InvalidDataException("Некорректная очередь в городе.");
        if (catalog.Get<PlayerStatsConfig>(data.statsAsset) == null) throw new InvalidDataException("Нет характеристик игрока.");
        ValidatePlayer(data, catalog);
        // Места игроков за одним компьютером: активное хранится в полях верхнего уровня, остальные — в своих SeatSave.
        if (data.seats != null && data.seats.Count > 0)
        {
            if (data.seats.Count > GameManager.MaxSeats || data.activeSeat < 0 || data.activeSeat >= data.seats.Count ||
                data.seats.Any(seat => seat == null || string.IsNullOrWhiteSpace(seat.name)) || !data.seats[data.activeSeat].started)
                throw new InvalidDataException("Некорректный состав игроков.");
            for (int index = 0; index < data.seats.Count; index++)
            {
                if (index == data.activeSeat || !data.seats[index].started) continue;
                var seat = new CaravanSaveData();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(data.seats[index]), seat);
                ValidatePlayer(seat, catalog);
            }
        }
        if (data.roadContacts != null)
        {
            int count = Math.Max(1, data.seats?.Count ?? 0) + data.traders.Count;
            var seen = new HashSet<(int, int)>();
            foreach (var pair in data.roadContacts)
                if (pair.first < 0 || pair.first >= pair.second || pair.second >= count || !seen.Add((pair.first, pair.second)))
                    throw new InvalidDataException("Некорректные участники боя караванов.");
        }
        if (data.phase == GameState.RoadBattleResult &&
            (data.roadBattles == null || data.roadBattles.Count == 0 || !string.IsNullOrEmpty(data.currentCard) ||
             data.pendingBattle || string.IsNullOrEmpty(data.playerRoute.path)))
            throw new InvalidDataException("Некорректный результат боя караванов.");
        foreach (var id in data.deck.Concat(data.discard)) RequireAsset<ICard>(catalog, id);
        if (!string.IsNullOrEmpty(data.previewCard) &&
            (!data.deck.Contains(data.previewCard) || !string.IsNullOrEmpty(data.currentCard)))
            throw new InvalidDataException("Некорректный предпросмотр карты.");
        catalog.Get<ICard>(data.previewCard);
        catalog.Get<ICard>(data.currentCard); catalog.Get<BattleCardData>(data.battle.card);
        var allCards = data.deck.Concat(data.discard).Concat(string.IsNullOrEmpty(data.currentCard) ? Array.Empty<string>() : new[] { data.currentCard }).ToArray();
        if (allCards.Distinct().Count() != allCards.Length || data.selectedDice < 0 || data.selectedDice > 6 || data.battle.dice < 0 || data.battle.dice > 6)
            throw new InvalidDataException("Некорректное состояние карт.");
        var cities = Find<CityManager>().AllCities;
        if (data.markets.Count != cities.Count || data.markets.Select(value => value.city).Distinct().Count() != cities.Count)
            throw new InvalidDataException("Состав городов изменился.");
        foreach (var market in data.markets)
        {
            var city = Resolve<City>(market.city);
            if (!cities.Contains(city) || market.items.Count != city.RuntimeData.items.Count ||
                market.items.Select(item => item.id).Distinct().Count() != market.items.Count)
                throw new InvalidDataException("Состав рынка изменился.");
            foreach (var saved in market.items)
                if (saved.stock < 0 || !Finite(saved.buy) || !Finite(saved.sell) ||
                    !city.RuntimeData.items.Any(item => item.item == catalog.Get<Item>(saved.id)))
                    throw new InvalidDataException("Некорректный рынок.");
        }
        foreach (var trader in data.traders)
        {
            if (trader.gold < 0 || trader.eliminated && (trader.gold != 0 || trader.visible ||
                trader.cityVisitTurn != 0 || !string.IsNullOrEmpty(trader.route.path)))
                throw new InvalidDataException("Некорректное состояние каравана ИИ.");
            RequireAsset<TraderProfile>(catalog, trader.profile); Resolve<City>(trader.city); ValidateRoute(trader.route);
            foreach (var good in trader.goods)
            {
                if (good.quantity < 0 || !Finite(good.averagePrice)) throw new InvalidDataException("Некорректный груз каравана ИИ.");
                if (good.quantity > 0) ResolveTraderItem(catalog, good.id);
            }
        }
        if (AITurnManager.Instance != null && !AITurnManager.Instance.MatchesSave(data, catalog))
            throw new InvalidDataException("Состав караванов ИИ изменился.");
    }

    /// <summary>Личное состояние одного игрока: деньги, груз, команда, рука, маршрут и история.</summary>
    private static void ValidatePlayer(CaravanSaveData data, SaveGameCatalog catalog)
    {
        if (data.money < 0 || data.capacity < 0) throw new InvalidDataException("Некорректное состояние партии.");
        Resolve<City>(data.city); ValidateRoute(data.playerRoute);
        if (data.visitedCities != null)
            foreach (var id in data.visitedCities)
                if (Resolve<City>(id) == null) throw new InvalidDataException("Некорректный посещённый город.");
        foreach (var item in data.goods)
        { RequireAsset<Item>(catalog, item.id); if (item.quantity <= 0 || !Finite(item.averagePrice)) throw new InvalidDataException("Некорректный груз."); }
        foreach (var id in data.crew) RequireAsset<UnitData>(catalog, id);
        catalog.Get<GuildData>(data.guild);
        foreach (var id in data.hand) RequireAsset<HandCardData>(catalog, id);
        if (Find<StorySystem.StoryManager>() != null && !Find<StorySystem.StoryManager>().MatchesSave(data.story))
            throw new InvalidDataException("История сохранения несовместима с этой версией.");
    }
    /// <summary>
    /// Товар каравана ИИ по ID каталога. Старые сохранения хранили название товара:
    /// оно принимается, только если в каталоге ровно один товар с таким названием.
    /// </summary>
    public static Item ResolveTraderItem(SaveGameCatalog catalog, string id)
    {
        if (catalog.TryGet<Item>(id, out var item)) return item;
        var named = catalog.All<Item>().Where(candidate => candidate.itemName == id).Take(2).ToList();
        if (named.Count == 1) return named[0];
        throw new InvalidDataException("Неизвестный товар каравана ИИ: " + id);
    }

    private static void RequireAsset<T>(SaveGameCatalog catalog, string id) where T : class
    { if (catalog.Get<T>(id) == null) throw new InvalidDataException("Пустая ссылка на ассет."); }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static void ValidateRoute(RouteSave route)
    {
        var path = Resolve<PathCellInitializer>(route.path);
        if (path != null && (route.cell < -1 || route.cell >= path.CellCount))
            throw new InvalidDataException("Сохранённая клетка маршрута отсутствует.");
    }
    internal static bool IsStablePhase(GameState phase) => phase is
        GameState.InCity or GameState.WaitingInCity or GameState.DrawingCard or GameState.PreparingEncounter or
        GameState.InBattle or GameState.ResolvingEvent or GameState.PostEncounter or GameState.RoadBattleResult or GameState.GameOver;
}
