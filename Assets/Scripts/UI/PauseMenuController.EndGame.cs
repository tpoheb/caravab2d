using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public partial class PauseMenuController
{
    private GameObject _gameOverPanel;
    /// <summary>Шрифт и спрайт кнопок игровой сцены для интерфейса, построенного кодом (SeatHandoverUI).</summary>
    public TMPro.TMP_FontAsset UiFont => _font;
    public Sprite UiButtonSprite => _buttonSprite;

    public void ShowGameOver()
    {
        if (_gameOverPanel != null && _gameOverPanel.activeSelf) return;
        Pause();
        _overlay.SetActive(true);
        _menuPanel.SetActive(false);
        _quitPanel.SetActive(false);

        if (_gameOverPanel == null)
        {
            var ui = new MenuUIBuilder(_font, _buttonSprite);
            _gameOverPanel = CreatePanel("GameOverPanel", _overlay.transform);
            var panel = (RectTransform)_gameOverPanel.transform;
            panel.sizeDelta = new Vector2(620, 420);
            panel.GetChild(0).name = "PanelBackground";
            var title = ui.Label(panel, "Путешествие завершено", new Vector2(0, 130), new Vector2(570, 65), 36, gold: true);
            title.name = "GameOverTitle";
            var message = ui.Label(panel, "Деньги закончились.\nВаш караван больше не может продолжать путь.",
                new Vector2(0, 30), new Vector2(550, 130), 25);
            message.name = "GameOverReason";
            var button = ui.Button(panel, "Главное меню", new Vector2(0, -120), new Vector2(390, 64), ReturnFromGameOver);
            button.name = "MainMenuButton";
            button.GetComponentInChildren<TMPro.TMP_Text>().name = "MainMenuLabel";
            button.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        var backdrop = _overlay.GetComponent<Button>();
        backdrop.onClick.RemoveAllListeners();
        backdrop.onClick.AddListener(() => Select(_gameOverPanel.GetComponentInChildren<Button>().gameObject));
        ShowStandings();
        _gameOverPanel.SetActive(true);
        EventSystem.current?.SetSelectedGameObject(_gameOverPanel.GetComponentInChildren<UnityEngine.UI.Button>().gameObject);
    }

    /// <summary>Партия на нескольких игроков заканчивается для всех: разорившийся и места по деньгам.</summary>
    private void ShowStandings()
    {
        var game = GameManager.Instance;
        if (game == null) return;
        var panel = (RectTransform)_gameOverPanel.transform;
        var reason = panel.Find("GameOverReason").GetComponent<TMPro.TMP_Text>();
        if (game.RoadDefeatReason != null) reason.text = game.RoadDefeatReason;
        if (!game.IsMultiSeat) return;
        panel.sizeDelta = new Vector2(620, 540);
        var rect = reason.rectTransform;
        rect.anchoredPosition = new Vector2(0, 20); rect.sizeDelta = new Vector2(550, 280);
        reason.richText = false;
        var standings = game.Standings();
        string defeat = game.RoadDefeatReason ?? $"У каравана «{game.SeatName(game.BankruptSeat)}» закончились деньги.";
        reason.text = defeat + "\nИтоги:\n" + string.Join("\n",
            standings.Select((entry, index) => $"{index + 1}. {entry.name} — {entry.money} монет"));
        ((RectTransform)panel.Find("GameOverTitle")).anchoredPosition = new Vector2(0, 205);
        ((RectTransform)panel.Find("MainMenuButton")).anchoredPosition = new Vector2(0, -205);
    }

    private void ReturnFromGameOver()
    {
        if (ApplicationFlow.Instance != null)
            ApplicationFlow.Instance.LeaveGame(false);
        else
        {
            Resume();
            SceneManager.LoadScene("MainMenu");
        }
    }
}
