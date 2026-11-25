using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Игроки за одним компьютером: экран передачи хода и плашка «Ходит: …». Строится кодом при первом ходе
/// партии на нескольких игроков. Пока экран открыт, игровые действия заблокированы (GameManager.IsGameplayBlocked);
/// шаг по дороге и прибытие в город к этому моменту уже выполнены.
/// </summary>
public sealed class SeatHandoverUI : MonoBehaviour
{
    public static SeatHandoverUI Instance { get; private set; }
    public static bool IsShowing => Instance != null && Instance._overlay != null && Instance._overlay.activeSelf;

    private GameManager _game;
    private GameObject _overlay, _banner, _blocker;
    private TMP_Text _name, _details, _bannerText;
    private Button _start;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    /// <summary>Создаёт интерфейс в игровой сцене (один раз) и подписывает его на события мест.</summary>
    public static void Attach(GameManager game)
    {
        if (Instance == null)
        {
            var root = new GameObject("SeatHandoverUI");
            Instance = root.AddComponent<SeatHandoverUI>();
            Instance.Build();
        }
        Instance.Bind(game);
    }

    private void OnDestroy()
    {
        Bind(null);
        if (Instance == this) Instance = null;
    }

    private void Bind(GameManager game)
    {
        if (_game != null)
        {
            _game.SeatTurnStarted -= OnSeatTurnStarted;
            _game.SeatChanged -= RefreshBanner;
        }
        _game = game;
        if (_game == null) return;
        _game.SeatTurnStarted += OnSeatTurnStarted;
        _game.SeatChanged += RefreshBanner;
        RefreshBanner();
    }

    /// <summary>Кнопка «Начать ход»: следующий игрок сел за компьютер.</summary>
    public void StartTurn()
    {
        _overlay.SetActive(false);
        EventSystem.current?.SetSelectedGameObject(null);
    }

    // Сетевая партия: передавать мышь не нужно; чужой ход только наблюдается — кнопки закрыты прозрачным слоем.
    private void Update()
    {
        bool block = OnlineRoom.IsInMatch && OnlineMatch.IsActive && !OnlineMatch.IsLocalTurn && _game != null && !_game.IsGameOver;
        if (_blocker != null && _blocker.activeSelf != block) _blocker.SetActive(block);
    }

    private void OnSeatTurnStarted(int seat)
    {
        RefreshBanner();
        if (_game == null || !_game.IsMultiSeat || _game.IsGameOver) return;
        if (OnlineRoom.IsInMatch)
        {
            if (seat == OnlineMatch.LocalSeat) UIAudioService.Play(UIAudioCue.Open);
            return;
        }
        _name.text = _game.SeatName(seat);
        _details.text = $"Круг {_game.TurnNumber} · {_game.SeatMoney(seat)} монет";
        _overlay.SetActive(true);
        _overlay.transform.SetAsLastSibling();
        EventSystem.current?.SetSelectedGameObject(_start.gameObject);
        UIAudioService.Play(UIAudioCue.Open);
    }

    private void RefreshBanner()
    {
        if (_banner == null) return;
        bool show = _game != null && _game.IsMultiSeat;
        _banner.SetActive(show);
        if (!show) return;
        bool mine = OnlineRoom.IsInMatch && _game.ActiveSeat == OnlineMatch.LocalSeat;
        _bannerText.text = mine ? $"Ваш ход · круг {_game.TurnNumber}" : $"Ходит: {_game.ActiveSeatName} · круг {_game.TurnNumber}";
    }

    private void Build()
    {
        var pause = PauseMenuController.Instance;
        var ui = new MenuUIBuilder(pause != null ? pause.UiFont : null, pause != null ? pause.UiButtonSprite : null);
        var canvasObject = new GameObject("SeatCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        // Под меню паузы (2000): Esc открывает паузу поверх экрана передачи хода.
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 1900;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = .5f;

        // Чужой ход сетевой партии: прозрачный слой перехватывает нажатия на игровой интерфейс (пауза — по Esc).
        var blocker = MenuUIBuilder.Rect("TurnBlocker", canvasObject.transform, Vector2.zero, Vector2.zero);
        MenuUIBuilder.Stretch(blocker);
        blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0);
        _blocker = blocker.gameObject;
        _blocker.SetActive(false);

        // Плашка под верхней панелью: кто ходит сейчас.
        var banner = ui.Panel("SeatBanner", canvasObject.transform, Vector2.zero, new Vector2(460, 46));
        banner.anchorMin = banner.anchorMax = banner.pivot = new Vector2(.5f, 1);
        banner.anchoredPosition = new Vector2(0, -96);
        foreach (var image in banner.GetComponentsInChildren<Image>()) image.raycastTarget = false;
        _banner = banner.gameObject;
        _bannerText = ui.Label(banner, "", Vector2.zero, new Vector2(440, 46), 22);
        _bannerText.name = "SeatBannerText"; _bannerText.richText = false;

        // Экран передачи хода закрывает доску, пока следующий игрок не сядет за компьютер.
        var overlay = MenuUIBuilder.Rect("SeatOverlay", canvasObject.transform, Vector2.zero, Vector2.zero);
        MenuUIBuilder.Stretch(overlay);
        overlay.gameObject.AddComponent<Image>().color = new Color(.03f, .02f, .01f, .86f);
        _overlay = overlay.gameObject;
        var panel = ui.Panel("SeatPanel", overlay, Vector2.zero, new Vector2(640, 400));
        ui.Label(panel, "Передайте ход", new Vector2(0, 135), new Vector2(580, 50), 26, gold: true).name = "SeatTitle";
        _name = ui.Label(panel, "", new Vector2(0, 60), new Vector2(580, 80), 50);
        _name.name = "SeatName"; _name.richText = false;
        _details = ui.Label(panel, "", new Vector2(0, -15), new Vector2(580, 44), 24, gold: true);
        _details.name = "SeatDetails";
        _start = ui.Button(panel, "Начать ход", new Vector2(0, -115), new Vector2(390, 64), StartTurn);
        _start.name = "StartTurnButton";
        _start.GetComponentInChildren<TMP_Text>().name = "StartTurnLabel";
        foreach (Transform child in GetComponentsInChildren<Transform>(true))
            if (child.name.Length > 0 && child.name[0] > 127) child.name = "SeatElement";
        _overlay.SetActive(false);
        _banner.SetActive(false);
    }
}
