using UnityEngine;
using Tether.Player;

public enum CorpseToolSlotType
{
    NB_Normal,    // NB_ 屍鍛工具欄位
    AB_Ability,   // AB_ 屍鍛工具欄位
    FB_Function   // FB_ 屍鍛工具欄位
}

public enum CorpseToolAcquireMethod
{
    Default,             // 預設（初始持有）
    Shop,                // 商店
    MainStory,           // 主線（通用／舊版相容）
    MidLayerMainStory,   // 中層主線
    UpperLayerMainStory  // 上層主線
}

[CreateAssetMenu(fileName = "NewWeaponConfig", menuName = "Tether/06 Config/Weapon Config (屍鍛工具)")]
public class WeaponConfig : ScriptableObject
{
    [Header("屍鍛工具基本資訊")]
    public string weaponId = "NB_Default";
    public string displayName = "屍鍛工具";
    public CorpseToolSlotType slotType = CorpseToolSlotType.NB_Normal;
    public CorpseToolAcquireMethod acquireMethodType = CorpseToolAcquireMethod.Default;
    [TextArea(2, 4)]
    public string description;
    [Tooltip("取得方式說明（例如：初始持有、商店兌換、中層主線、上層主線解鎖等）")]
    public string acquisitionMethod = "預設";

    public bool IsMainStory =>
        acquireMethodType == CorpseToolAcquireMethod.MainStory ||
        acquireMethodType == CorpseToolAcquireMethod.MidLayerMainStory ||
        acquireMethodType == CorpseToolAcquireMethod.UpperLayerMainStory;

    [Header("3.4 功能彈 (AB_) 配置")]
    [Tooltip("功能彈效果類型（取代字串比對；AB_Tranq 等也可明確指定）")]
    public FunctionalBulletType functionalBulletType = FunctionalBulletType.None;
    [Tooltip("功能彈冷卻時間（秒，從右鍵射出時開始計算）")]
    public float functionalCooldown = 15f;
    [Tooltip("功能彈效果參數（例如：抑制削韌 170、追蹤持續 5s 等；設 <= 0 時使用預設值；Mark 改用下方 Mark Duration 與 Mark Damage Bonus）")]
    public float functionalParam = 0f;
    [Tooltip("標記彈持續時間（秒，預設 10s；設 <= 0 時使用預設值）")]
    public float markDuration = 10f;
    [Tooltip("標記彈固定加傷值（預設 +5；設 <= 0 時使用預設值）")]
    public float markDamageBonus = 5f;
    [Tooltip("功能彈作用目標說明或標籤（例如：Enemy / Boss / DestructibleProp）")]
    public string functionalTarget = "Enemy / Boss";

    [Header("3.5 陣勢彈 (FB_) 配置")]
    public FormationEffectType formationEffectType = FormationEffectType.FB_Normal;
    [Tooltip("陣勢彈冷卻時間（秒，射出時開始計算：FB_Normal=10, FB_Haste=30, FB_Heal=60）")]
    public float formationCooldown = 10f;
    [Tooltip("陣地影響半徑（FB_Normal=5, FB_Haste=2.5, FB_Heal=2.5）")]
    public float formationRadius = 5f;
    [Tooltip("陣地持續時間（秒，預設 10）")]
    public float formationDuration = 10f;
    [Tooltip("降解陣每秒傷害（FB_Normal 預設 15）")]
    public float formationDamagePerSec = 15f;
    [Tooltip("醫療陣每秒回血比例（FB_Heal 預設 0.02 = 2% 最大血量）")]
    public float formationHealPercentPerSec = 0.02f;
    [Tooltip("增幅陣射擊間隔與連段冷卻除數（FB_Haste 預設 1.2）")]
    public float formationHasteMultiplier = 1.2f;

    [Header("彈藥與射擊設定")]
    public GameObject bulletPrefab;
    [Tooltip("相容舊欄位（若未設定傷害區間時可作參考；實際射擊間隔以 0.3s 基準搭配 fireRateMultiplier）")]
    public float fireRate = 0.2f;
    public float damageMultiplier = 1f;
    public float poiseMultiplier = 1f;

    [Header("3.3 普攻彈連段與傷害區間設定")]
    [Tooltip("單發傷害下限（含）")]
    public int minDamage = 25;
    [Tooltip("單發傷害上限（含）")]
    public int maxDamage = 35;
    [Tooltip("射速倍率（作用於 0.3s 基準射擊間隔；例如 2 表示射速 ×2、間隔減半）")]
    public float fireRateMultiplier = 1f;
    [Tooltip("連段發數（例如 3、1、8）")]
    public int comboHits = 3;
    [Tooltip("連段冷卻倍率（作用於 0.7s 基準連段冷卻；例如 1.5 表示冷卻 ×1.5）")]
    public float comboCooldownMultiplier = 1f;
}