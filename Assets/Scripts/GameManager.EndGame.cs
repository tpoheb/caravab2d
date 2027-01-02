using UnityEngine;

public partial class GameManager
{
    public bool IsGameOver => State == GameState.GameOver;
    public static bool IsGameOverActive => Instance != null && Instance.IsGameOver;
    public static bool IsGameplayBlocked => PauseMenuController.IsPaused || IsGameOverActive || SeatHandoverUI.IsShowing;

    private bool _gameStarted;
    private bool _gameOverPresented;
    public int BankruptSeat { get; private set; } = -1;

    private void CheckBankruptcy()
    {
        // Во время смены места кошелёк содержит промежуточное состояние.
        if (!_gameStarted || _switchingSeat || IsGameOver || playerInventory == null || playerInventory.Money > 0) return;
        if (ApplicationFlow.Instance != null && ApplicationFlow.Instance.IsRestoring) return;
        EndForBankruptcy(_activeSeat);
    }

    // На дороге разориться может и другой игрок, чей кошелёк сейчас хранится в SeatSave.
    private void EndForBankruptcy(int seat)
    {
        if (IsGameOver) return;
        BankruptSeat = seat;
        // Фиксируем поражение сразу; текущая операция завершает свои расчёты в этом кадре.
        SetState(GameState.GameOver);
        StopAllCoroutines();
        AITurnManager.Instance?.StopProcessing();
        GameLog.Info($"[GameManager] Игра окончена. У игрока {SeatName(seat)} закончились деньги.");
    }

    private void LateUpdate()
    {
        if (_leavingOnlineSession) return;
        CheckBankruptcy();
        if (!IsGameOver || _gameOverPresented) return;
        _gameOverPresented = true;

        // Сохраняем после завершения покупки, найма или расчёта эффекта, вызвавшего поражение.
        GameSaveService.TryAutosave();
        var menu = PauseMenuController.Instance;
        if (menu == null)
            menu = new GameObject("GameOverMenu").AddComponent<PauseMenuController>();
        menu.ShowGameOver();
    }
}
