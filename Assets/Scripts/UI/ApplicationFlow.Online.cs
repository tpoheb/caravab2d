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
    }

    private void UnsubscribeOnline()
    {
        OnlineRoom.MatchLoadStarted -= OnOnlineMatchLoadStarted;
        OnlineRoom.Closed -= OnOnlineRoomClosed;
        _online?.Dispose();
    }

    private void OnOnlineMatchLoadStarted(AsyncOperation operation)
    {
        if (IsLoadingSession) return;
        StartCoroutine(LoadOnlineMatch(operation));
    }

    /// <summary>Стадия 1: каждый участник начинает в загруженной сцене свою локальную партию с ботами хозяина.</summary>
    private IEnumerator LoadOnlineMatch(AsyncOperation operation)
    {
        var settings = OnlineRoom.Settings;
        RequestedBotCount = settings.Bots;
        RequestedDifficulty = settings.Difficulty;
        RequestedProfiles = null;
        // До первой строки ожидания: GameSceneBootstrap.Start должен увидеть, что партию запускает меню.
        IsRestoring = true; IsLoadingSession = true;
        BeginLoading("Караваны собираются в путь…");
        _events.SetActive(false);

        float deadline = Time.realtimeSinceStartup + 60;
        while (OnlineRoom.IsInMatch && Time.realtimeSinceStartup < deadline &&
               (SceneManager.GetActiveScene().name != GameSceneName || !IsGameSceneReady()))
        {
            if (operation != null) _progress.fillAmount = Mathf.Min(.9f, operation.progress);
            yield return null;
        }

        string error = null;
        try
        {
            if (!OnlineRoom.IsInMatch) throw new InvalidOperationException("Связь с комнатой потеряна.");
            var bootstrap = GameSceneBootstrap.Instance;
            if (bootstrap == null) throw new InvalidOperationException("Сцена игры не готова.");
            if (bootstrap.InitializationError != null) throw new InvalidOperationException(bootstrap.InitializationError);
            if (!bootstrap.IsInitialized) throw new InvalidOperationException("Сцена игры не готова.");
            if (AITurnManager.Instance == null || !AITurnManager.Instance.IsReady ||
                AITurnManager.Instance.AiTraders.Count != RequestedBotCount)
                throw new InvalidOperationException("Не удалось создать выбранное количество ботов.");
            bootstrap.BeginNewGame();
        }
        catch (Exception exception)
        {
            error = "Не удалось начать сетевую партию: " + exception.Message;
            Debug.LogWarning(error);
        }
        IsLoadingSession = false;
        if (error != null) { yield return ReturnFromOnline(error); yield break; }

        IsRestoring = false;
        _progress.fillAmount = 1; _loadingText.text = "Караван готов";
        yield return null;
        IsBusy = false; _canvasRoot.SetActive(false);
    }

    private void OnOnlineRoomClosed(string reason)
    {
        // Загрузку прерывает LoadOnlineMatch, выход игрока уже идёт, а в меню причину покажет панель комнаты.
        if (IsBusy || IsLoadingSession || SceneManager.GetActiveScene().name != GameSceneName) return;
        StartCoroutine(ReturnFromOnline("Сетевая партия прервана. " + reason));
    }

    private IEnumerator LeaveOnlineMatch(bool quit)
    {
        BeginLoading("Покидаем сетевую партию…");
        PauseMenuController.Instance?.Resume();
        EventSystem.current?.SetSelectedGameObject(null);
        yield return LeaveOnlineRoom();
        if (quit) { QuitApplication(); yield break; }
        yield return LoadScene("MainMenu");
        ShowMainMenu();
    }

    private IEnumerator ReturnFromOnline(string message)
    {
        BeginLoading("Возвращаемся в главное меню…");
        PauseMenuController.Instance?.Resume();
        EventSystem.current?.SetSelectedGameObject(null);
        yield return LeaveOnlineRoom();
        if (SceneManager.GetActiveScene().name != "MainMenu") yield return LoadScene("MainMenu");
        _notice = message;
        ShowMainMenu();
    }

    private static IEnumerator LeaveOnlineRoom()
    {
        var leaving = OnlineRoom.LeaveAsync();
        float deadline = Time.realtimeSinceStartup + 10;
        while (!leaving.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
    }
}
