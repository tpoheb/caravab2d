using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Прозрачная область выбора города на миникарте. Не управляет движением.</summary>
public class CityMapMarker : MonoBehaviour, IPointerClickHandler
{
    [SerializeField] private City city;
    public City City => city;
    private Action<City> _onSelected;

    public void Initialize(City value, Image hitArea, Action<City> onSelected)
    {
        city = value;
        _onSelected = onSelected;
        // Область невидима и только принимает клики; выделение рисует MapCartographyGraphic.
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        UIAudioService.Play(UIAudioCue.Click);
        _onSelected?.Invoke(city);
    }
}
