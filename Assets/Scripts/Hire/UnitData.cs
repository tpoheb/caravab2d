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
    [Tooltip("Бонус к инициативе на рынке, пока наёмник в команде.")]
    [Min(0)] public int initiativeBonus;

    [Header("Уникальный перк")]
    [Tooltip("Описание будущего перка. Пока не используется игровой логикой.")]
    [TextArea(2, 4)]
    public string perkDescription = "";
    
    [Header("Costs")]
    public int hireCost;
    public int salaryPerTurn;
}
