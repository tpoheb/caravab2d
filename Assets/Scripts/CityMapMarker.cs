using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Связь города и его информационного маркера. Не управляет движением.</summary>
public class CityMapMarker : MonoBehaviour, IPointerClickHandler
{
    [SerializeField] private City city;
    public City City => city;
    private Action<City> _onSelected;
    private Image _background;

    public void Initialize(City value, Image background, Action<City> onSelected)
    {
        city = value;
        _background = background;
        _onSelected = onSelected;
        background.raycastTarget = true;
    }

    public void ShowState(bool visited, bool selected)
    {
        if (_background == null) return;
        // Прозрачная область не закрывает рисунок; выделяется только выбранный город.
        _background.color = selected ? new Color(1f, .87f, .4f, .13f) : Color.clear;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        UIAudioService.Play(UIAudioCue.Click);
        _onSelected?.Invoke(city);
    }
}
