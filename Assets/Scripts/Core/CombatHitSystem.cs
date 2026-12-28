using System;
using UnityEngine;

public enum DamageSourceType
{
    PlayerMelee,
    PlayerBullet,
    PartnerAttack,
    StatusEffect,
    EnemyAttack,
    Environment
}

public struct CombatHitInfo
{
    public string AttackId;
    public float Damage;
    public float PoiseDamage;        // 削韌值
    public float HitStunDuration;    // 預設受擊硬直時間（01 預設 0.2s）
    public DamageSourceType SourceType;
    public GameObject Attacker;
    public Vector2 HitDirection;
    public Vector2 HitPosition;
    public bool CanBeParried;

    public CombatHitInfo(
        float damage,
        float poiseDamage = 0f,
        float hitStunDuration = 0.2f,
        DamageSourceType sourceType = DamageSourceType.EnemyAttack,
        GameObject attacker = null,
        Vector2 hitDirection = default,
        bool canBeParried = true,
        string attackId = null,
        Vector2 hitPosition = default)
    {
        AttackId = string.IsNullOrWhiteSpace(attackId)
            ? $"ATK_{sourceType}_{Guid.NewGuid().ToString("N").Substring(0, 8)}"
            : attackId;
        Damage = damage;
        PoiseDamage = poiseDamage;
        HitStunDuration = hitStunDuration;
        SourceType = sourceType;
        Attacker = attacker;
        HitDirection = hitDirection;
        HitPosition = hitPosition;
        CanBeParried = canBeParried;
    }

    public CombatHitInfo WithHitPositionAndAttackId(Vector2 hitPosition, string attackId = null)
    {
        CombatHitInfo copy = this;
        copy.HitPosition = hitPosition;
        if (!string.IsNullOrWhiteSpace(attackId))
        {
            copy.AttackId = attackId;
        }
        return copy;
    }
}

public interface IDamageable
{
    bool IsAlive { get; }
    void ApplyHit(CombatHitInfo hitInfo);
}

public static class CombatHitUtility
{
    /// <summary>真的扣到血時觸發（被格擋、無敵、沒有血量的物件都不算）。給命中特效用，不影響傷害。</summary>
    public static event Action<GameObject, CombatHitInfo> DamageLanded;

    private static float? HealthOf(GameObject target)
    {
        PartnerController partner = target.GetComponentInParent<PartnerController>();
        // 諾拉與佩妮洛普共用血條
        PlayerController player = partner != null
            ? UnityEngine.Object.FindAnyObjectByType<PlayerController>()
            : target.GetComponentInParent<PlayerController>();
        if (player != null) return player.CurrentHealth;

        Tether.Boss.BossController boss = target.GetComponentInParent<Tether.Boss.BossController>();
        if (boss != null) return boss.CurrentHealth;

        Tether.Boss.MinionController minion = target.GetComponentInParent<Tether.Boss.MinionController>();
        return minion != null ? minion.CurrentHealth : (float?)null;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // 開發版 GM 開關（預設關閉，正式版不會編譯此段）
    public static bool ShowDamageNumbersInDev { get; set; } = false;
#else
    public static bool ShowDamageNumbersInDev => false;
#endif

    public static void GM_SetShowDamageNumbers(bool enabled)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ShowDamageNumbersInDev = enabled;
        Debug.Log($"<color=cyan>[1.2_CombatHit] GM 傷害數字顯示開關：{(enabled ? "開啟" : "關閉")}</color>");
#else
        Debug.Log("[1.2_CombatHit] 正式版不支援顯示傷害數字。");
#endif
    }

    private static bool ShouldShowDamageNumber(CombatHitInfo hitInfo)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!ShowDamageNumbersInDev) return false;
        if (hitInfo.SourceType == DamageSourceType.StatusEffect) return false;
        return GameUIManager.Instance != null;
#else
        return false;
#endif
    }

    private static void LogHitSent(GameObject target, CombatHitInfo hitInfo, string resultTag)
    {
        string targetName = target != null ? target.name : "None";
        string attackerName = hitInfo.Attacker != null ? hitInfo.Attacker.name : "None";
        string detail =
            $"AttackId={hitInfo.AttackId},Result={resultTag},Source={hitInfo.SourceType}," +
            $"Attacker={attackerName},Target={targetName},Damage={hitInfo.Damage:F1}," +
            $"Poise={hitInfo.PoiseDamage:F1},HitPos=({hitInfo.HitPosition.x:F2},{hitInfo.HitPosition.y:F2})";

        DevToolsGMAndCsvLogger.Instance?.LogEvent("1.2_CombatHit", "HitSent", detail);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"<color=orange>[CombatHit][{resultTag}] {detail}</color>");
#endif
    }

    private static void LogDealDamage(GameObject target, CombatHitInfo hitInfo, string receiverMode)
    {
        if (hitInfo.Damage <= 0f) return;

        string targetName = target != null ? target.name : "None";
        string attackerName = hitInfo.Attacker != null ? hitInfo.Attacker.name : "None";
        string detail =
            $"AttackId={hitInfo.AttackId},Source={hitInfo.SourceType},Receiver={receiverMode}," +
            $"Attacker={attackerName},Target={targetName},Damage={hitInfo.Damage:F1}," +
            $"HitPos=({hitInfo.HitPosition.x:F2},{hitInfo.HitPosition.y:F2})";

        DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "DealDamage", detail);

        if (ShouldShowDamageNumber(hitInfo))
        {
            GameUIManager.Instance.RecordDamageAndShowNumber(
                hitInfo.Damage,
                hitInfo.SourceType.ToString(),
                hitInfo.HitPosition,
                isStatusEffect: false
            );
        }
    }

    public static bool SendHit(GameObject target, CombatHitInfo hitInfo)
    {
        if (target == null) return false;

        if (hitInfo.HitPosition == default)
        {
            hitInfo.HitPosition = target.transform.position;
        }
        if (string.IsNullOrWhiteSpace(hitInfo.AttackId))
        {
            hitInfo.AttackId = $"ATK_{hitInfo.SourceType}_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
        }

        IDamageable damageable = target.GetComponent<IDamageable>();
        if (damageable == null) damageable = target.GetComponentInParent<IDamageable>();

        if (damageable != null)
        {
            if (!damageable.IsAlive)
            {
                LogHitSent(target, hitInfo, "TargetNotAlive");
                return false;
            }
            float? healthBefore = DamageLanded != null ? HealthOf(target) : null;
            damageable.ApplyHit(hitInfo);
            if (healthBefore.HasValue && HealthOf(target) < healthBefore) DamageLanded?.Invoke(target, hitInfo);
            LogHitSent(target, hitInfo, "IDamageable");
            LogDealDamage(target, hitInfo, "IDamageable");
            return true;
        }

        PlayerController player = target.GetComponentInParent<PlayerController>();
        if (player != null)
        {
            player.TakeDamageFromEnemy(hitInfo.Damage, hitInfo.HitStunDuration, hitInfo.HitDirection);
            LogHitSent(target, hitInfo, "LegacyPlayer");
            LogDealDamage(target, hitInfo, "LegacyPlayer");
            return true;
        }

        Tether.Boss.BossController boss = target.GetComponentInParent<Tether.Boss.BossController>();
        if (boss != null)
        {
            boss.TakeDamage(hitInfo.Damage);
            LogHitSent(target, hitInfo, "LegacyBoss");
            LogDealDamage(target, hitInfo, "LegacyBoss");
            return true;
        }

        LogHitSent(target, hitInfo, "NoReceiver");
        return false;
    }
}