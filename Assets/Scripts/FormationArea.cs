using System.Reflection;
using UnityEngine;
using Tether.Boss;
using Tether.Player;

public enum FormationEffectType
{
    FB_Normal, // 降解陣：半徑 5、每秒 15 傷（削韌 8）、持續 10s、冷卻 10s
    FB_Haste,  // 增幅陣：半徑 2.5、射擊間隔與連段冷卻 ÷1.2、持續 10s、冷卻 30s
    FB_Heal    // 醫療陣：半徑 2.5、每秒回 2% 最大血量、持續 10s、冷卻 60s
}

public class FormationArea : MonoBehaviour
{
    [Header("陣地效果類型 (3.5 三種陣地效果)")]
    [SerializeField] private FormationEffectType effectType = FormationEffectType.FB_Normal;

    [Header("基礎時序設定")]
    [SerializeField] private float duration = 10f;      // 陣式存在時間（3.5 預設 10s）
    [SerializeField] private float pulseInterval = 1f; // 脈衝觸發頻率（秒）
    private float pulseTimer;

    [Header("陣式區域數值")]
    [SerializeField] private float radius = 5f;           // 陣式影響半徑
    [SerializeField] private float damage = 15f;          // 每秒傷害（FB_Normal = 15）
    [SerializeField] private float poiseDamage = PoiseRatioSettings.CalculatePoise(15f);
    [SerializeField] private float healPercentPerSec = 0.02f; // 每秒回血比例（FB_Heal = 2% 最大血量）
    [SerializeField] private float hasteDivisor = 1.2f;   // 增幅陣射擊間隔與連段冷卻除數（÷1.2）

    [Header("陣地特效設定")]
    [SerializeField] private GameObject spawnVfxPrefab;
    [SerializeField] private GameObject pulseVfxPrefab;
    [SerializeField] private GameObject destroyVfxPrefab;
    [SerializeField] private float vfxDestroyTime = 1.0f;

    [Header("目標圖層與操控角色引用")]
    [SerializeField] private LayerMask targetLayers;
    [SerializeField] private Transform controlledPlayerTransform;

    private bool hasRecalled = false;
    private PlayerShooting ownerShooting;
    private Tether.Visual.FormationFx rangeFx;

    public FormationEffectType EffectType
    {
        get => effectType;
        set
        {
            effectType = value;
            ApplyPresetForEffectType(effectType);
        }
    }

    public float Radius { get => radius; set => radius = value; }
    public float Damage { get => damage; set => damage = value; }
    public float PoiseDamage { get => poiseDamage; set => poiseDamage = value; }
    public float HealPercentPerSec { get => healPercentPerSec; set => healPercentPerSec = value; }
    public float HasteDivisor { get => hasteDivisor; set => hasteDivisor = Mathf.Max(0.01f, value); }

    public void ConfigureFromWeaponConfig(WeaponConfig config, PlayerShooting shooting = null)
    {
        if (shooting != null)
        {
            ownerShooting = shooting;
            if (controlledPlayerTransform == null)
            {
                controlledPlayerTransform = shooting.transform;
            }
        }

        if (config != null)
        {
            effectType = config.formationEffectType;
            ApplyPresetForEffectType(effectType);

            if (config.formationDuration > 0f) duration = config.formationDuration;
            if (config.formationRadius > 0f) radius = config.formationRadius;
            if (config.formationDamagePerSec >= 0f && effectType == FormationEffectType.FB_Normal)
            {
                damage = config.formationDamagePerSec;
                poiseDamage = PoiseRatioSettings.CalculatePoise(damage);
            }
            if (config.formationHealPercentPerSec > 0f && effectType == FormationEffectType.FB_Heal)
            {
                healPercentPerSec = config.formationHealPercentPerSec;
            }
            if (config.formationHasteMultiplier > 0f && effectType == FormationEffectType.FB_Haste)
            {
                hasteDivisor = config.formationHasteMultiplier;
            }
        }
        else
        {
            ApplyPresetForEffectType(effectType);
        }

        ApplyVisualScale();
    }

    public void ApplyPresetForEffectType(FormationEffectType type)
    {
        duration = 10f;
        pulseInterval = 1f;

        switch (type)
        {
            case FormationEffectType.FB_Haste:
                radius = 2.5f;
                damage = 0f;
                poiseDamage = 0f;
                healPercentPerSec = 0f;
                hasteDivisor = 1.2f;
                break;

            case FormationEffectType.FB_Heal:
                radius = 2.5f;
                damage = 0f;
                poiseDamage = 0f;
                healPercentPerSec = 0.02f;
                hasteDivisor = 1f;
                break;

            case FormationEffectType.FB_Normal:
            default:
                radius = 5f;
                damage = 15f;
                poiseDamage = PoiseRatioSettings.CalculatePoise(damage);
                healPercentPerSec = 0f;
                hasteDivisor = 1f;
                break;
        }

        ApplyVisualScale();
    }

    private void ApplyVisualScale()
    {
        transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);
    }

    private Transform ResolveControlledPlayerTransform()
    {
        if (controlledPlayerTransform != null && controlledPlayerTransform.gameObject.activeInHierarchy)
        {
            return controlledPlayerTransform;
        }

        if (ownerShooting != null && ownerShooting.gameObject.activeInHierarchy)
        {
            controlledPlayerTransform = ownerShooting.transform;
            return controlledPlayerTransform;
        }

        PlayerController pc = FindAnyObjectByType<PlayerController>();
        if (pc != null && pc.gameObject.activeInHierarchy)
        {
            controlledPlayerTransform = pc.transform;
            return controlledPlayerTransform;
        }

        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj != null && playerObj.activeInHierarchy)
        {
            controlledPlayerTransform = playerObj.transform;
            return controlledPlayerTransform;
        }

        return transform;
    }

    public Vector2 GetEvaluationCenter()
    {
        return (Vector2)transform.position;
    }

    public bool IsPlayerInRange(Transform playerTr)
    {
        if (playerTr == null) return false;
        Vector2 center = GetEvaluationCenter();
        return Vector2.Distance(center, playerTr.position) <= radius;
    }

    public float GetActiveHasteDivisorForPlayer(Transform playerTr)
    {
        if (hasRecalled || effectType != FormationEffectType.FB_Haste) return 1f;
        return IsPlayerInRange(playerTr) ? Mathf.Max(0.01f, hasteDivisor) : 1f;
    }

    private void Awake()
    {
        ApplyPresetForEffectType(effectType);
    }

    private void Start()
    {
        ApplyVisualScale();
        SpawnVFX(spawnVfxPrefab);
        rangeFx = Tether.Visual.FormationFx.Play(effectType, transform.position, radius);
        // 有粒子時不顯示原本的純色圓形；沒有設定粒子才拿它當備用
        if (rangeFx != null && TryGetComponent(out SpriteRenderer disc)) disc.enabled = false;
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.P_Field, transform.position);
        Destroy(gameObject, duration);
        Debug.Log($"<color=purple>[Formation] 陣式已部署！類型: {effectType}，半徑: {radius}，持續: {duration}s</color>");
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
            pulseTimer -= pulseInterval;
            TriggerFormationPulse();
        }
    }

    private void TriggerFormationPulse()
    {
        SpawnVFX(pulseVfxPrefab);

        Vector2 evalCenter = GetEvaluationCenter();
        Collider2D[] hitColliders = targetLayers.value != 0
            ? Physics2D.OverlapCircleAll(evalCenter, radius, targetLayers)
            : Physics2D.OverlapCircleAll(evalCenter, radius);

        bool healedPlayerThisPulse = false;

        foreach (var col in hitColliders)
        {
            if (col == null) continue;
            // 角色站地用的碰撞框不算身體，否則同一個敵人會被算兩次
            if (col.gameObject.layer == Tether.Visual.CharacterHurtbox.IgnoreRaycastLayer) continue;

            // 1. 敵人／Boss／小怪分支：FB_Normal 造成每秒 15 傷與削韌
            if (effectType == FormationEffectType.FB_Normal &&
                (col.CompareTag("Enemy") || col.CompareTag("Boss")
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<MinionController>() != null))
            {
                Vector2 hitDir = ((Vector2)col.transform.position - evalCenter).normalized;
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: damage,
                    poiseDamage: poiseDamage,
                    hitStunDuration: 0f,
                    sourceType: DamageSourceType.PlayerBullet,
                    attacker: gameObject,
                    hitDirection: hitDir,
                    canBeParried: false
                );

                CombatHitUtility.SendHit(col.gameObject, hitInfo);
                Debug.Log($"<color=red>[Formation] 降解陣對 {col.name} 造成 {damage} 點持續傷害與 {poiseDamage:F1} 削韌！</color>");
            }

            // 2. 操控角色分支：FB_Heal 每秒回復 2% 最大血量
            if (effectType == FormationEffectType.FB_Heal && !healedPlayerThisPulse && IsControlledPlayerCollider(col))
            {
                if (TryHealPlayerByMaxHealthPercent(col.transform.root.gameObject, healPercentPerSec))
                {
                    healedPlayerThisPulse = true;
                }
            }
        }
    }

    private bool IsControlledPlayerCollider(Collider2D col)
    {
        if (col == null) return false;
        Transform playerTr = ResolveControlledPlayerTransform();
        if (playerTr != null && (col.transform == playerTr || col.transform.IsChildOf(playerTr)))
        {
            return true;
        }
        return col.CompareTag("Player");
    }

    private bool TryHealPlayerByMaxHealthPercent(GameObject playerRoot, float percent)
    {
        if (playerRoot == null || percent <= 0f) return false;

        IHealReceiver healReceiver = playerRoot.GetComponentInChildren<IHealReceiver>(true);
        if (healReceiver != null)
        {
            if (!healReceiver.CanReceiveHeal) return false;

            float maxHp = TryGetMaxHealth(playerRoot);
            float healAmount = maxHp > 0f ? maxHp * percent : 0f;
            HealRequest request = new HealRequest(
                amount: healAmount,
                source: "Formation_FB_Heal",
                requestedBy: gameObject
            );
            HealResult result = healReceiver.RequestHeal(request);
            if (result.Accepted)
            {
                Debug.Log($"<color=green>[Formation] 醫療陣透過 IHealReceiver.RequestHeal 回復 {result.ActualHealed:F1} HP（{percent * 100f:F1}% 最大血量）</color>");
                return true;
            }
        }

        return false;
    }

    private float TryGetMaxHealth(GameObject targetRoot)
    {
        if (targetRoot == null) return 0f;
        MonoBehaviour[] behaviours = targetRoot.GetComponentsInChildren<MonoBehaviour>(true);
        foreach (var mb in behaviours)
        {
            if (mb == null) continue;
            float hp = ExtractMaxHealthFromComponent(mb);
            if (hp > 0f) return hp;
        }
        return 0f;
    }

    private float ExtractMaxHealthFromComponent(MonoBehaviour mb)
    {
        var type = mb.GetType();
        PropertyInfo maxHpProp = type.GetProperty("MaxHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? type.GetProperty("maxHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        FieldInfo maxHpField = type.GetField("maxHealth", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (maxHpProp != null && maxHpProp.PropertyType == typeof(float)) return (float)maxHpProp.GetValue(mb);
        if (maxHpProp != null && maxHpProp.PropertyType == typeof(int)) return (int)maxHpProp.GetValue(mb);
        if (maxHpField != null && maxHpField.FieldType == typeof(float)) return (float)maxHpField.GetValue(mb);
        if (maxHpField != null && maxHpField.FieldType == typeof(int)) return (int)maxHpField.GetValue(mb);
        return 0f;
    }

    public void RecallFormation()
    {
        if (hasRecalled) return;
        hasRecalled = true;
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.N_Recall, transform.position, 0f, 1.2f);
        SpawnVFX(destroyVfxPrefab);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (rangeFx != null) rangeFx.End();
        if (!hasRecalled && gameObject.scene.isLoaded)
        {
            SpawnVFX(destroyVfxPrefab);
        }
    }

    private void SpawnVFX(GameObject vfxPrefab)
    {
        if (vfxPrefab == null) return;
        GameObject vfx = Instantiate(vfxPrefab, transform.position, Quaternion.identity);
        Destroy(vfx, vfxDestroyTime);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(GetEvaluationCenter(), radius);
    }
}