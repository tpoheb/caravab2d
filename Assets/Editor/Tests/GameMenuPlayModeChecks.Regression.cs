using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

public static partial class GameMenuPlayModeChecks
{
    private static byte[] _fileBeforeDisconnect;

    // Два клика до ответа хозяина. На исполнение поступает только то, что пережило передачу в JSON.
    private static void RepeatBeforeReply(Action click)
    {
        int sequence = 0;
        PlayerCommands.ResetQueue(0);
        PlayerCommands.Router = command =>
        {
            command.sequence = ++sequence;
            PlayerCommands.Enqueue(JsonUtility.FromJson<PlayerCommand>(JsonUtility.ToJson(command)));
            return true;
        };
        try
        {
            click();
            click();
            PlayerCommands.Pump();
            Require(sequence == 2 && PlayerCommands.PendingCount == 0 && PlayerCommands.LastSequence == 2,
                "Обе команды должны пройти через очередь, в том числе устаревшая.");
        }
        finally
        {
            PlayerCommands.Router = null;
            PlayerCommands.ResetQueue(0);
        }
    }

    private static void CheckCityCommands(GameManager game, SaveGameCatalog catalog)
    {
        var before = game.CaptureSave(catalog);
        var city = GameSaveService.Find<CityManager>().PlayerCurrentCity;
        var team = GameSaveService.Find<TeamSystem>();
        var stats = GameSaveService.Find<PlayerStats>();
        var inventory = GameSaveService.Find<PlayerInventory>();
        var trade = GameSaveService.Find<TradeSystem>();
        var row = city.RuntimeData.items.Where(r => r.stock >= 2 && r.item.weight == 1)
            .OrderBy(r => r.currentBuyPrice).First();
        int limit = stats.Capacity;
        var herder = city.AvailableUnits.First(u => u.capacityBonus > 0);
        PlayerCommands.Hire(team, herder, null);
        RepeatBeforeReply(() => PlayerCommands.Buy(trade, row, 1));
        Require(inventory.GetItemStock(row.item) == 2, "Две отдельные покупки должны пройти.");
        Require(inventory.AddItem(row.item, limit - 1), "Нужен груз на единицу тяжелее исходного лимита.");
        var first = team.CurrentTeam.Single();
        PlayerCommands.Fire(team, first, null);
        Require(team.CurrentTeam.Contains(first) && team.ExcessWeightAfterFiring(first) == 1 &&
                inventory.GetCurrentWeight() == limit + 1 && stats.Capacity == limit + herder.capacityBonus,
            "Нельзя снять бонус грузоподъёмности, пока груз превышает будущий предел.");
        var hirePanel = GameSaveService.Find<HirePanelUI>();
        hirePanel.OpenPanel(city, team);
        var card = Get<Transform>(hirePanel, "currentTeamContainer").GetComponentInChildren<UnitCardUI>();
        Require(!Get<Button>(card, "cardButton").interactable && Get<TMP_Text>(card, "hireCostText").text.Contains("1 ед."),
            "Карточка объясняет, сколько надо разгрузить.");
        MenuPreviewCapture.Save(Get<TMP_Text>(card, "hireCostText").canvas.rootCanvas, "HireCapacity.png");
        hirePanel.ClosePanel();

        var equipped = game.CaptureSave(catalog);
        Require(team.FireRandomCrewMember(), "Вынужденный уход возможен и при полной загрузке.");
        var overloaded = game.CaptureSave(catalog);
        GameSaveService.Validate(overloaded, catalog);
        game.RestoreSave(overloaded, catalog);
        Require(team.CurrentTeam.Count == 0 && inventory.GetRemainingCapacity() == -1 &&
                inventory.GetCurrentWeight() == limit + 1, "Вынужденный уход и загрузка сохраняют весь груз.");
        game.RestoreSave(equipped, catalog);
        first = team.CurrentTeam.Single();
        Require(inventory.RemoveItem(row.item, 1), "Снимаем одну единицу груза.");
        var second = city.AvailableUnits.First(u => u.specialty != herder.specialty && u.hireCost <= inventory.Money);
        PlayerCommands.Hire(team, second, null);
        Require(team.CurrentTeam.Count == 2, "Для проверки увольнения нужны два наёмника.");
        RepeatBeforeReply(() => PlayerCommands.Fire(team, first, null));
        Require(team.CurrentTeam.Single().unitData == second && stats.Capacity == limit + second.capacityBonus &&
                inventory.GetCurrentWeight() == limit, "Увольнение на границе вместимости не затрагивает соседа.");

        var hand = HandManager.Instance;
        var cards = Get<List<HandCardData>>(hand, "currentHand");
        Require(cards.Count >= 2, "Нужны две карты для проверки сдвига руки.");
        cards[1] = cards[0];
        int initialCount = hand.CardCount;
        RepeatBeforeReply(() => PlayerCommands.DiscardHandCard(hand, 0));
        Require(hand.CardCount == initialCount - 1, "Повтор сброса не расходует соседний экземпляр карты.");
        game.RestoreSave(before, catalog);
        Debug.Log("CITY_COMMAND_REGRESSION_CHECKS_PASSED");
    }

    private static void CheckEncounterPanel(bool resolved)
    {
        var panel = GameSaveService.Find<EventPanelUI>();
        var description = Get<TMP_Text>(panel, "descriptionText");
        var result = Get<TMP_Text>(panel, "resultText");
        Require(description != Get<TMP_Text>(panel, "effectTypeText") && description.gameObject.activeInHierarchy &&
                description.text == CardManager.Instance.CurrentCard.Description, "Описание карты должно оставаться видимым.");
        Require(result.gameObject.activeInHierarchy == resolved && (result.text.Length > 0) == resolved,
            "Поле результата видно ровно тогда, когда есть итог боя.");
        if (!resolved) return;
        Require(result.text.Contains("Инициатива"), "После загрузки итога боя видно изменение инициативы.");
        var phase = Get<TMP_Text>(GameSaveService.Find<BattleManager>().GetUIManager(), "phaseText");
        Canvas.ForceUpdateCanvases();
        var root = result.rectTransform.parent;
        var caption = RectTransformUtility.CalculateRelativeRectTransformBounds(root, phase.rectTransform);
        var outcome = RectTransformUtility.CalculateRelativeRectTransformBounds(root, result.rectTransform);
        Require(phase.gameObject.activeInHierarchy && caption.max.y < outcome.min.y,
            "Подпись фазы должна располагаться ниже результата боя.");
        Require(Get<TMP_Text>(panel, "effectTypeText").text.Contains("Ваша атака"),
            "Восстановленный результат показывает расчёт броска.");
        MenuPreviewCapture.Save(result.canvas.rootCanvas, "BattleResult.png");
        Debug.Log("ENCOUNTER_PANEL_CHECKS_PASSED");
    }

    // Без подключения к сервисам Unity доставляем сообщения через штатные обработчики Netcode.
    private static void CheckOnlineStart(GameManager game, SaveGameCatalog catalog)
    {
        Require(!OnlineRoom.IsInRoom && (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening),
            "Проверка старта требует локальную партию.");
        var host = OnlineMatch.Begin(true);
        try
        {
            Deliver(host, "OnReady", 1, Encoding.UTF8.GetBytes("guest"));
            host.PrepareHostSeats(new[]
            {
                new OnlineRoom.Member("host", "Аня", true, true),
                new OnlineRoom.Member("guest", "Борис", false, false)
            });
            host.HostStarted(game, game.CaptureSave(catalog));
            PlayerCommands.AdvancePhase(game);
            Require(!host.ReadyToPlay && PlayerCommands.PendingCount == 0,
                "Хозяин ждёт подтверждения восстановления и не рассылает действия.");
            Deliver(host, "OnLoaded", 2, Array.Empty<byte>());
            Require(!host.ReadyToPlay, "Подтверждение постороннего места не открывает ход.");
            Deliver(host, "OnLoaded", 1, Array.Empty<byte>());
            Require(host.ReadyToPlay, "Запрос до загрузки хозяина должен учитываться после назначения мест.");

            var snapshot = Get<byte[]>(host, "_startPayload");
            var trade = GameSaveService.Find<TradeSystem>();
            var row = GameSaveService.Find<CityManager>().PlayerCurrentCity.RuntimeData.items
                .Where(r => r.stock >= 2 && r.item.weight == 1).OrderBy(r => r.currentBuyPrice).First();
            var inventory = GameSaveService.Find<PlayerInventory>();
            int stock = inventory.GetItemStock(row.item);
            PlayerCommands.Buy(trade, row, 1);
            Require(PlayerCommands.PendingCount == 1, "После подтверждения хозяин отправляет команду.");
            PlayerCommand first = null;
            void Remember(PlayerCommand command) => first = command;
            PlayerCommands.Executed += Remember;
            try { PlayerCommands.Pump(); }
            finally { PlayerCommands.Executed -= Remember; }
            Require(first != null && first.sequence == 1, "Хозяин присвоил первой покупке номер 1.");
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(first));

            // Тот же процесс теперь представляет гостя, без соединения и авторизации в Unity.
            var client = OnlineMatch.Begin(false);
            Deliver(client, "OnCommand", NetworkManager.ServerClientId, bytes);
            Deliver(client, "OnStart", NetworkManager.ServerClientId, snapshot);
            Require(client.StartSnapshot != null && PlayerCommands.PendingCount == 1 && PlayerCommands.LastSequence == 0,
                "Стартовый снимок не стирает команду № 1, полученную раньше него.");
            game.RestoreSave(client.StartSnapshot, catalog);
            Set(client, "_localSeat", 1);
            client.ClientStarted(game);
            Invoke(client, "Update");
            Require(!client.ReadyToPlay && PlayerCommands.PendingCount == 1, "Клиент ждёт разрешения хозяина.");
            Deliver(client, "OnPlay", NetworkManager.ServerClientId, Array.Empty<byte>());
            Deliver(client, "OnCommand", NetworkManager.ServerClientId, bytes);
            Invoke(client, "Update");
            Require(client.ReadyToPlay && inventory.GetItemStock(row.item) == stock + 1 && PlayerCommands.PendingCount == 0 &&
                    PlayerCommands.LastSequence == 1, "Первая команда исполняется ровно один раз.");
            game.RestoreSave(client.StartSnapshot, catalog);
            Debug.Log("ONLINE_START_CHECKS_PASSED");
        }
        finally { OnlineMatch.End(); }
    }

    private static void Deliver(OnlineMatch receiver, string handler, ulong sender, byte[] payload)
    {
        using var writer = new FastBufferWriter(payload.Length + 16, Allocator.Temp);
        writer.WriteValueSafe(payload);
        using var reader = new FastBufferReader(writer, Allocator.Temp);
        typeof(OnlineMatch).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(receiver, new object[] { sender, reader });
    }

    private static void DisconnectOnline(ApplicationFlow flow, bool bankruptcy)
    {
        Require(GameSaveService.OverridePath == CheckPath && !OnlineRoom.IsInRoom && !OnlineRoom.IsInMatch,
            "Имитация отключения разрешена только в изолированном тестовом профиле.");
        _fileBeforeDisconnect = File.ReadAllBytes(CheckPath);
        var game = GameManager.Instance;
        var online = typeof(OnlineRoom).GetProperty(nameof(OnlineRoom.IsInMatch));
        try
        {
            online.SetValue(null, true);
            game.RestoreSave(_replayStart, flow.Catalog);
            // Проверяем защиту и в устойчивой фазе, где обычное сохранение разрешено.
            online.SetValue(null, false);
            GameSaveService.TryAutosave();
            Require(game.CanSave && File.ReadAllBytes(CheckPath).SequenceEqual(_fileBeforeDisconnect),
                "Запись запрещена и после потери связи в городе.");
            online.SetValue(null, true);
            if (bankruptcy)
            {
                GameSaveService.Find<PlayerInventory>().PayMandatory(int.MaxValue);
                Require(game.IsGameOver, "Обрыв в кадре банкротства до автосохранения в LateUpdate.");
            }
            else
            {
                SelectRoute(SeatRoute());
                DrawAny();
                ClickPhase(); ClickPhase(); ClickPhase();
                Require(game.State == GameState.WaitingForAI && game.ActiveSeat == 0, "Потеря комнаты на границе мест.");
            }
        }
        finally { online.SetValue(null, false); }
        Require(GameManager.IsOnlineSession && !GameSaveService.TrySave(out string message) &&
                message.Contains("Сетевая"), "Даже после отключения именно сетевой режим запрещает запись.");
        typeof(ApplicationFlow).GetMethod("OnOnlineRoomClosed", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(flow, new object[] { "Проверка обрыва связи." });
    }

    private static void CheckLocalFileAfterDisconnect()
    {
        Require(!GameManager.IsOnlineSession && File.ReadAllBytes(CheckPath).SequenceEqual(_fileBeforeDisconnect),
            "До выгрузки сетевой сцены локальное сохранение должно оставаться побайтово неизменным.");
        _fileBeforeDisconnect = null;
    }
}
