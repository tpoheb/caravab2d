using UnityEngine;

public partial class GameManager
{
    public bool IsGameOver => State == GameState.GameOver;
    public static bool IsGameOverActive => Instance != null && Instance.IsGameOver;
    public static bool IsGameplayBlocked => PauseMenuController.IsPaused || IsGameOverActive;

    private bool _gameStarted;
    private bool _gameOverPresented;

    private void CheckBankruptcy()
    {
        if (!_gameStarted || IsGameOver || playerInventory == null || playerInventory.Money > 0) return;
        if (ApplicationFlow.Instance != null && ApplicationFlow.Instance.IsRestoring) return;

        // Фиксируем поражение сразу; текущая операция завершает свои расчёты в этом кадре.
        SetState(GameState.GameOver);
        StopAllCoroutines();
        AITurnManager.Instance?.StopForGameOver();
        if (diceChoicePanel != null) diceChoicePanel.SetActive(false);
        Debug.Log("[GameManager] Игра окончена: у игрока закончились деньги.");
    }

    private void LateUpdate()
    {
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
