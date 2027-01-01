using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class HirePanelUI : MonoBehaviour
{
    [Header("UI — Панель")]
    [SerializeField] private TextMeshProUGUI cityNameText;
    [SerializeField] private TextMeshProUGUI moneyText;
    [SerializeField] private Button closeButton;

    [Header("UI — Контейнеры")]
    [SerializeField] private Transform availableUnitsContainer;
    [SerializeField] private Transform currentTeamContainer;

    [Header("Префаб карточки юнита")]
    [SerializeField] private GameObject unitCardPrefab; // должен иметь компонент UnitCardUI

    private TeamSystem teamSystem;
    private City _currentCity;

    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        if (closeButton != null)
            closeButton.onClick.AddListener(ClosePanel);
    }

    public void OpenPanel(City city, TeamSystem system)
    {
        teamSystem = system;
        _currentCity = city;

        if (teamSystem == null)
        {
            Debug.LogError("[HirePanelUI] TeamSystem не передан!", this);
            return;
        }

        UpdateCityName(city);
        RefreshContent();
        UIAudioService.SetPanelActive(gameObject, true);
    }

    /// <summary>
    /// Вызывается после найма / увольнения для обновления обоих списков.
    /// </summary>
    public void RefreshContent()
    {
        if (teamSystem == null) return;

        moneyText.text = $"{teamSystem.CurrentMoney}";

        ClearContainer(availableUnitsContainer);
        ClearContainer(currentTeamContainer);

        // Доступные юниты — клик = Нанять (список берётся из текущего города)
        List<UnitData> unitsToShow = _currentCity != null
            ? _currentCity.AvailableUnits
            : new List<UnitData>();

        foreach (UnitData unit in unitsToShow)
        {
            bool alreadyHired   = teamSystem.CurrentTeam.Exists(m => m.unitData == unit);
            if (alreadyHired) continue;

            bool specialtyTaken = teamSystem.IsSpecialtyTaken(unit.specialty);
            UnitData captured   = unit;

            SpawnCard(
                data:        unit,
                parent:      availableUnitsContainer,
                onAction:    () => OnHireClicked(captured),
                interactable: !specialtyTaken,
                showCost:    true
            );
        }

        // Текущая команда — клик = Уволить
        foreach (TeamMember member in teamSystem.CurrentTeam)
        {
            TeamMember captured = member;
            int excess = teamSystem.ExcessWeightAfterFiring(member);

            SpawnCard(
                data:        member.unitData,
                parent:      currentTeamContainer,
                onAction:    () => OnFireClicked(captured),
                interactable: excess == 0,
                showCost:    false,
                excessWeight: excess
            );
        }
    }

    // ─────────────────────────────────────────────────────────────────────

    // Наём и увольнение — команды игрока; панель обновляет PlayerCommands после выполнения.
    private void OnHireClicked(UnitData unit) => PlayerCommands.Hire(teamSystem, unit, RefreshContent);

    private void OnFireClicked(TeamMember member) => PlayerCommands.Fire(teamSystem, member, RefreshContent);

    private void SpawnCard(UnitData data, Transform parent,
                           System.Action onAction, bool interactable, bool showCost, int excessWeight = 0)
    {
        if (unitCardPrefab == null)
        {
            Debug.LogError("[HirePanelUI] unitCardPrefab не назначен!", this);
            return;
        }

        GameObject go   = Instantiate(unitCardPrefab, parent);
        UIButtonSound.AttachHierarchy(go);
        UnitCardUI card = go.GetComponent<UnitCardUI>();

        if (card == null)
        {
            Debug.LogError("[HirePanelUI] Префаб не содержит компонент UnitCardUI!", go);
            return;
        }

        card.Setup(data, onAction, interactable, showCost, excessWeight);
    }

    private void UpdateCityName(City city)
    {
        if (cityNameText != null)
            cityNameText.text = city?.CityName ?? "Неизвестный город";
    }

    private void ClearContainer(Transform container)
    {
        foreach (Transform child in container)
            Destroy(child.gameObject);
    }

    public void ClosePanel() => UIAudioService.SetPanelActive(gameObject, false);
}
