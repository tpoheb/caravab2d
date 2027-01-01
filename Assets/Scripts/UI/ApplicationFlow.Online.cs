using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// Сетевая партия в главном меню: панель комнаты, загрузка сцены по команде хозяина и выход без сохранения.
/// Сцену у всех участников загружает сетевой менеджер сцен; меню только показывает загрузку и запускает партию.
/// </summary>
public sealed partial class ApplicationFlow
{
    private OnlineMenu _online;
    /// <summary>Сообщение под меню, не связанное с сохранением (например, причина обрыва сетевой партии).</summary>
    private string _notice;

    public void OpenOnline()
    {
        if (IsBusy || _dialog.activeSelf) return;
        _notice = null;
        _main.SetActive(false);
        UIAudioService.Play(UIAudioCue.Open);
        _online.Open();
    }

    private void SubscribeOnline()
    {
        OnlineRoom.MatchLoadStarted += OnOnlineMatchLoadStarted;
        OnlineRoom.Closed += OnOnlineRoomClosed;
        OnlineMatch.Ended += OnOnlineMatchEnded;
    }

    private void UnsubscribeOnline()
    {
        OnlineRoom.MatchLoadStarted -= OnOnlineMatchLoadStarted;
        OnlineRoom.Closed -= OnOnlineRoomClosed;
        OnlineMatch.Ended -= OnOnlineMatchEnded;
        _online?.Dispose();
    }

    private void OnOnlineMatchLoadStarted(AsyncOperation operation)
    {
        if (IsLoadingSession) return;
        StartCoroutine(LoadOnlineMatch(operation));
    }

    /// <summary>
    /// Стадия 3: хозяин начинает партию с местами по составу комнаты и рассылает её снимок; клиенты загружают
    /// снимок как сохранение. Дальше все компьютеры ведут одну партию по командам хозяина (OnlineMatch).
    /// </summary>
    private IEnumerator LoadOnlineMatch(AsyncOperation operation)
    {
        var settings = OnlineRoom.Settings;
        RequestedBotCount = settings.Bots;
        RequestedDifficulty = settings.Difficulty;
        RequestedProfiles = null;
        RequestedSeatNames = null;
        // До первой строки ожидания: GameSceneBootstrap.Start должен увидеть, что партию запускает меню.
        IsRestoring = true; IsLoadingSession = true;
        BeginLoading("Караваны собираются в путь…");
        _events.SetActive(false);
        // Сетевые пакеты тоже пользуются UnityEngine.Random: игровая случайность ведётся отдельно.
        GameRandom.SetIsolated(true);
        bool host = OnlineRoom.IsHost;
        var match = OnlineMatch.Begin(host);

        float deadline = Time.realtimeSinceStartup + 60;
        while (OnlineRoom.IsInMatch && match != null && !match.IsEnding && Time.realtimeSinceStartup < deadline &&
               (SceneManager.GetActiveScene().name != GameSceneName || !IsGameSceneReady()))
        {
            if (operation != null) _progress.fillAmount = Mathf.Min(.9f, operation.progress);
            yield return null;
        }

        string error = null;
        try
        {
            if (match == null || match.IsEnding) throw new InvalidOperationException("Участник покинул комнату.");
            var bootstrap = RequireOnlineScene();
            if (host)
            {
                bootstrap.BeginNewGame(match.PrepareHostSeats(OnlineRoom.Members()));
                match.HostStarted(GameManager.Instance, GameManager.Instance.CaptureSave(_catalog));
            }
            else match.SendReady();
        }
        catch (Exception exception) { error = "Не удалось начать сетевую партию: " + exception.Message; }

        if (error == null && !host)
        {
            _loadingText.text = "Получаем партию от хозяина…";
            deadline = Time.realtimeSinceStartup + 30;
            while (OnlineRoom.IsInMatch && match != null && !match.IsEnding && match.StartSnapshot == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            try
            {
                if (!OnlineRoom.IsInMatch || match == null || match.IsEnding) throw new InvalidOperationException("Связь с комнатой потеряна.");
                if (match.StartSnapshot == null) throw new InvalidOperationException("Хозяин не прислал партию.");
                RequireOnlineScene().Restore(match.StartSnapshot, _catalog);
                match.ClientStarted(GameManager.Instance);
            }
            catch (Exception exception) { error = "Не удалось загрузить сетевую партию: " + exception.Message; }
        }

        if (error == null)
        {
            _loadingText.text = "Ждём остальных игроков…";
            deadline = Time.realtimeSinceStartup + 60;
            while (OnlineRoom.IsInMatch && match != null && !match.IsEnding && !match.ReadyToPlay &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            if (!OnlineRoom.IsInMatch || match == null || match.IsEnding) error = "Связь с участником потеряна.";
            else if (!match.ReadyToPlay) error = "Не все игроки успели загрузить партию.";
        }

        IsLoadingSession = false;
        if (error != null) { Debug.LogWarning(error); yield return ReturnFromOnline(error); yield break; }

        IsRestoring = false;
        _progress.fillAmount = 1; _loadingText.text = "Караван готов";
        IsBusy = false; _canvasRoot.SetActive(false);
    }

    private GameSceneBootstrap RequireOnlineScene()
    {
        if (!OnlineRoom.IsInMatch) throw new InvalidOperationException("Связь с комнатой потеряна.");
        var bootstrap = GameSceneBootstrap.Instance;
        if (bootstrap == null) throw new InvalidOperationException("Сцена игры не готова.");
        if (bootstrap.InitializationError != null) throw new InvalidOperationException(bootstrap.InitializationError);
        if (!bootstrap.IsInitialized) throw new InvalidOperationException("Сцена игры не готова.");
        if (AITurnManager.Instance == null || !AITurnManager.Instance.IsReady ||
            AITurnManager.Instance.AiTraders.Count != RequestedBotCount)
            throw new InvalidOperationException("Не удалось создать выбранное количество ботов.");
        return bootstrap;
    }

    private void OnOnlineRoomClosed(string reason)
    {
        // Загрузку прерывает LoadOnlineMatch, выход игрока уже идёт, а в меню причину покажет панель комнаты.
        if (IsBusy || IsLoadingSession || SceneManager.GetActiveScene().name != GameSceneName) return;
        StartCoroutine(ReturnFromOnline("Сетевая партия прервана. " + reason));
    }

    /// <summary>Хозяин закончил партию для всех (отключение игрока или выход хозяина).</summary>
    private void OnOnlineMatchEnded(string reason)
    {
        if (IsBusy || IsLoadingSession) return;
        StartCoroutine(ReturnFromOnline("Сетевая партия прервана. " + reason));
    }

    private void BeginOnlineExit(string message)
    {
        GameManager.Instance?.StopOnlineSession();
        BeginLoading(message);
        PauseMenuController.Instance?.Resume();
        EventSystem.current?.SetSelectedGameObject(null);
    }

    private IEnumerator LeaveOnlineMatch(bool quit)
    {
        BeginOnlineExit("Покидаем сетевую партию…");
        yield return LeaveOnlineRoom();
        if (quit) { QuitApplication(); yield break; }
        yield return LoadScene("MainMenu");
        ShowMainMenu();
    }

    private IEnumerator ReturnFromOnline(string message)
    {
        BeginOnlineExit("Возвращаемся в главное меню…");
        yield return LeaveOnlineRoom();
        if (SceneManager.GetActiveScene().name != "MainMenu") yield return LoadScene("MainMenu");
        _notice = message;
        ShowMainMenu();
    }

    private static IEnumerator LeaveOnlineRoom()
    {
        // Хозяин успевает сообщить остальным причину до закрытия комнаты.
        OnlineMatch.Instance?.NotifyLeaving();
        var leaving = OnlineRoom.LeaveAsync();
        float deadline = Time.realtimeSinceStartup + 10;
        while (!leaving.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
        OnlineMatch.End();
        GameRandom.SetIsolated(false);
    }
}
