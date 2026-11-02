using UnityEngine;

public enum UnitSpecialty
{
    Warrior,    // воин
    Merchant,   // меняла
    Caravan     // караванщик
}

[CreateAssetMenu(fileName = "New Unit", menuName = "Team/Unit Data")]
public class UnitData : ScriptableObject
{
    public string unitName;
    public Sprite icon;
    
    [Header("Specialty")]
    public UnitSpecialty specialty;
    
    [Header("Bonuses")]
    public int attackBonus;
    public int bargainBonus;
    public int capacityBonus;

    [Header("Уникальный перк")]
    [Tooltip("Описание будущего перка. Пока не используется игровой логикой.")]
    [TextArea(2, 4)]
    public string perkDescription = "";
    
    [Header("Costs")]
    public int hireCost;
    public int salaryPerTurn;
}
