using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Не зависит от Button.onClick: RemoveAllListeners не удаляет озвучивание.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class UIButtonSound : MonoBehaviour, IPointerClickHandler, IPointerUpHandler,
    ISubmitHandler, IUpdateSelectedHandler, ISelectHandler, IPointerEnterHandler
{
    [SerializeField, InspectorName("Звук нажатия")] private UIAudioCue _click = UIAudioCue.Click;
    [SerializeField, InspectorName("Озвучивать наведение")] private bool _hover;
    private Button _button;
    private int _pointerFrame = -1, _submitFrame = -1;
    private bool _pointerAllowed, _submitAllowed;

    private void Awake() => _button = GetComponent<Button>();

    public static UIButtonSound Attach(Button button)
    {
        if (button == null) return null;
        return button.TryGetComponent<UIButtonSound>(out var sound)
            ? sound : button.gameObject.AddComponent<UIButtonSound>();
    }

    public static void AttachHierarchy(GameObject root)
    {
        if (root == null) return;
        foreach (var button in root.GetComponentsInChildren<Button>(true)) Attach(button);
    }

    public static void Silence(Button button)
    {
        var sound = Attach(button);
        if (sound != null) { sound._click = UIAudioCue.None; sound._hover = false; }
    }

    private bool CanPlay()
    {
        if (_button == null) _button = GetComponent<Button>();
        // EventSystem проверил активность до вызова обработчиков; сама кнопка могла уже закрыть окно.
        return enabled && _button != null && _button.enabled && _button.IsInteractable();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        bool allowed = _pointerFrame == Time.frameCount ? _pointerAllowed : CanPlay();
        _pointerFrame = -1;
        if (eventData.button == PointerEventData.InputButton.Left && allowed) UIAudioService.Play(_click);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        // Запоминаем доступность до onClick: принятое действие может тут же выключить кнопку.
        _pointerFrame = Time.frameCount;
        _pointerAllowed = eventData.button == PointerEventData.InputButton.Left && CanPlay();
    }

    public void OnSubmit(BaseEventData eventData)
    {
        bool allowed = _submitFrame == Time.frameCount ? _submitAllowed : CanPlay();
        _submitFrame = -1;
        if (allowed) UIAudioService.Play(_click);
    }

    // EventSystem обновляет выбранный элемент до Submit; Select покрывает смену фокуса в том же кадре.
    public void OnUpdateSelected(BaseEventData eventData) => RememberSelection();
    public void OnSelect(BaseEventData eventData) => RememberSelection();
    private void RememberSelection() { _submitFrame = Time.frameCount; _submitAllowed = CanPlay(); }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_hover && CanPlay()) UIAudioService.Play(UIAudioCue.Hover);
    }
}
