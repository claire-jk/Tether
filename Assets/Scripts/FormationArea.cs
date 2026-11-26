using UnityEngine;
using Tether.Boss; // 引入 Boss 命名空間

public enum FormationEffectType
{
    PulseDamageAndHeal, // 效果 1：脈衝傷害 + 友方治療
    SuppressionField,   // 效果 2：抑制力場（敵方額外削韌/減益 + 友方穩固）
    OverdriveSupport    // 效果 3：超載支援（強化治療與加速夥伴回復）
}

public class FormationArea : MonoBehaviour
{
    [Header("陣地效果類型 (3 種陣地效果)")]
    [SerializeField] private FormationEffectType effectType = FormationEffectType.PulseDamageAndHeal;

    [Header("基礎時序設定")]
    [SerializeField] private float duration = 8f;      // 陣式存在時間
    [SerializeField] private float pulseInterval = 1f; // 脈衝觸發頻率（秒）
    private float pulseTimer;

    [Header("陣式區域數值 (需在 Inspector 調整)")]
    [SerializeField] private float radius = 3f;           // 陣式影響半徑
    [SerializeField] private float damage = 15f;          // 每脈衝一次對敵人造成的傷害
    [SerializeField] private float poiseDamage = 8f;      // 每脈衝一次對敵人造成的削韌
    [SerializeField] private float healAmount = 10f;      // 每脈衝一次對 Partner/玩家的治療量

    [Header("陣地特效設定 (企劃第 12 項)")]
    [SerializeField] private GameObject spawnVfxPrefab;   // 登場/落地方案特效
    [SerializeField] private GameObject pulseVfxPrefab;   // 每次脈衝發動特效
    [SerializeField] private GameObject destroyVfxPrefab; // 回收/消散特效
    [SerializeField] private float vfxDestroyTime = 1.0f;  // 特效自動銷毀時間

    [Header("目標圖層檢測 (可選)")]
    [SerializeField] private LayerMask targetLayers;   // 可在 Inspector 指定要影響的 Layer

    private bool hasRecalled = false;

    // 提供外部腳本存取或動態修改的屬性
    public FormationEffectType EffectType { get => effectType; set => effectType = value; }
    public float Radius { get => radius; set => radius = value; }
    public float Damage { get => damage; set => damage = value; }
    public float PoiseDamage { get => poiseDamage; set => poiseDamage = value; }
    public float HealAmount { get => healAmount; set => healAmount = value; }

    private void Start()
    {
        // 1. 動態將陣式的視覺/物理範圍調整為指定的 radius 大小 (直徑 = 半徑 * 2)
        transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);

        // 2. 觸發登場著陸特效
        SpawnVFX(spawnVfxPrefab);

        // 3. 指定時間後自動銷毀
        Destroy(gameObject, duration);
        Debug.Log($"<color=purple>[Formation] 陣式已部署！類型: {effectType}，半徑: {radius}，傷害: {damage}，治療: {healAmount}</color>");
    }

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        pulseTimer += Time.deltaTime;
        if (pulseTimer >= pulseInterval)
        {
            pulseTimer = 0f;
            TriggerFormationPulse();
        }
    }

    private void TriggerFormationPulse()
    {
        Debug.Log($"<color=purple>[Formation] 陣式發動脈衝（{effectType}）！</color>");

        // 觸發脈衝波動特效
        SpawnVFX(pulseVfxPrefab);

        float effectiveDamage = damage;
        float effectivePoise = poiseDamage;
        float effectiveHeal = healAmount;

        switch (effectType)
        {
            case FormationEffectType.SuppressionField:
                effectiveDamage *= 0.85f;
                effectivePoise *= 1.6f;
                break;
            case FormationEffectType.OverdriveSupport:
                effectiveHeal *= 1.5f;
                effectiveDamage *= 1.1f;
                break;
            case FormationEffectType.PulseDamageAndHeal:
            default:
                break;
        }

        // 透過圓形範圍檢測找到區域內的所有碰撞體
        Collider2D[] hitColliders = targetLayers.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, radius, targetLayers)
            : Physics2D.OverlapCircleAll(transform.position, radius);

        foreach (var col in hitColliders)
        {
            if (col == null) continue;

            // 情況 A：命中敵人或 Boss -> 統一走 CombatHitUtility 造成傷害與削韌
            if (col.CompareTag("Enemy") || col.CompareTag("Boss") || col.GetComponentInParent<BossController>() != null)
            {
                Vector2 hitDir = (col.transform.position - transform.position).normalized;
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: effectiveDamage,
                    poiseDamage: effectivePoise,
                    hitStunDuration: 0f,
                    sourceType: DamageSourceType.PlayerBullet,
                    attacker: gameObject,
                    hitDirection: hitDir,
                    canBeParried: false
                );

                CombatHitUtility.SendHit(col.gameObject, hitInfo);
                Debug.Log($"<color=red>[Formation] 脈衝對 {col.name} 造成 {effectiveDamage} 傷害 / {effectivePoise} 削韌！</color>");
            }

            // 情況 B：命中 Partner -> 進行治療
            PartnerController partner = col.GetComponentInParent<PartnerController>();
            if (partner != null || col.CompareTag("Partner"))
            {
                if (partner != null)
                {
                    float partnerHeal = effectType == FormationEffectType.OverdriveSupport
                        ? effectiveHeal * 1.25f
                        : effectiveHeal;
                    partner.RepairHealth(partnerHeal);
                    Debug.Log($"<color=green>[Formation] 脈衝對 Partner {col.name} 進行治療 +{partnerHeal}！</color>");
                }
            }

            // 情況 C：命中玩家本體 -> 若有 HealthSystem 且非滿血，補上陣地治療
        }
    }

    // 由玩家主動回收陣式時呼叫
    public void RecallFormation()
    {
        if (hasRecalled) return;
        hasRecalled = true;

        Debug.Log("<color=purple>[Formation] 陣式被玩家主動收回！</color>");
        SpawnVFX(destroyVfxPrefab);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        // 自然時間結束銷毀時補上退場特效
        if (!hasRecalled && gameObject.scene.isLoaded)
        {
            SpawnVFX(destroyVfxPrefab);
        }
    }

    /// <summary>
    /// 生成粒子特效的方法
    /// </summary>
    private void SpawnVFX(GameObject vfxPrefab)
    {
        if (vfxPrefab == null) return;
        GameObject vfx = Instantiate(vfxPrefab, transform.position, Quaternion.identity);
        Destroy(vfx, vfxDestroyTime);
    }

    // 在 Scene 畫面畫出半徑紅圈，方便在 Editor 編輯時預覽範圍
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}