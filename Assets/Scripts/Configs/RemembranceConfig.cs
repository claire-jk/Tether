using UnityEngine;

public enum RemembranceSlotType
{
    NM_Normal,    // NM_Normal 常態追憶
    NM_Attack,    // NM_Attack 攻擊追憶
    NM_Parry      // NM_Parry 格擋追憶
}

[CreateAssetMenu(fileName = "NewRemembranceConfig", menuName = "Tether/06 Config/Remembrance Config (追憶)")]
public class RemembranceConfig : ScriptableObject
{
    [Header("追憶基本資訊")]
    public string remembranceId = "NM_Normal_Default";
    public string displayName = "追憶";
    public RemembranceSlotType slotType = RemembranceSlotType.NM_Normal;
    [TextArea(2, 4)]
    public string description;

    [Header("追憶數值加成")]
    public float damageBonusMultiplier = 1f;
    public float poiseBonusMultiplier = 1f;
    public float counterAttackDamage = 25f;
}