using UnityEngine;

public enum RemembranceAcquireMethod
{
    Default,
    MainStory
}

public enum RemembranceRecallEffectType
{
    None,
    FireChunks,
    Parry
}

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
    public string remembranceId = "NM_Normal";
    public string displayName = "被賦予的意義";
    public RemembranceSlotType slotType = RemembranceSlotType.NM_Normal;
    public RemembranceAcquireMethod acquireMethod = RemembranceAcquireMethod.Default;
    [TextArea(2, 4)]
    public string description;

    [Header("收回效果與時間設定")]
    public RemembranceRecallEffectType recallEffect = RemembranceRecallEffectType.None;
    [Tooltip("依效果而定，例如屠夫追憶每顆屍塊傷害（預設 60）")]
    public float recallEffectParam = 0f;
    [Tooltip("收回效果內部冷卻（秒），0 為無冷卻")]
    public float recallEffectCooldown = 0f;
    [Tooltip("收回無敵時間（秒），0 為沒有")]
    public float recallInvincibleTime = 0.2f;
    [Tooltip("屠夫追憶收回時發射的屍塊數量（預設 5）")]
    public int chunkCount = 5;
    [Tooltip("反叛者追憶收回後可格擋的判定時間（秒，預設 0.3）")]
    public float parryWindow = 0.3f;

    [Header("諾拉戰鬥數值設定")]
    [Tooltip("諾拉普攻傷害下限")]
    public int noraAttackMin = 76;
    [Tooltip("諾拉普攻傷害上限")]
    public int noraAttackMax = 84;
    [Tooltip("諾拉追擊傷害下限")]
    public int pursuitMin = 147;
    [Tooltip("諾拉追擊傷害上限")]
    public int pursuitMax = 163;
    [Tooltip("普攻間隔倍率（時間倍率，1 = 1.3 秒）")]
    public float attackIntervalMultiplier = 1f;

    [Header("相容既有數值（逐步遷移用）")]
    public float damageBonusMultiplier = 1f;
    public float poiseBonusMultiplier = 1f;
    public float counterAttackDamage = 25f;
}