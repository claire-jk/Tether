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
    public float Damage;
    public float PoiseDamage;        // 削韌值
    public float HitStunDuration;    // 預設受擊硬直時間（01 預設 0.2s）
    public DamageSourceType SourceType;
    public GameObject Attacker;
    public Vector2 HitDirection;
    public bool CanBeParried;

    public CombatHitInfo(
        float damage,
        float poiseDamage = 0f,
        float hitStunDuration = 0.2f,
        DamageSourceType sourceType = DamageSourceType.EnemyAttack,
        GameObject attacker = null,
        Vector2 hitDirection = default,
        bool canBeParried = true)
    {
        Damage = damage;
        PoiseDamage = poiseDamage;
        HitStunDuration = hitStunDuration;
        SourceType = sourceType;
        Attacker = attacker;
        HitDirection = hitDirection;
        CanBeParried = canBeParried;
    }
}

public interface IDamageable
{
    bool IsAlive { get; }
    void ApplyHit(CombatHitInfo hitInfo);
}

public static class CombatHitUtility
{
    /// <summary>
    /// 統一命中發送入口：優先尋找 IDamageable，若尚未實作則安全退回舊版受擊方法
    /// </summary>
    public static bool SendHit(GameObject target, CombatHitInfo hitInfo)
    {
        if (target == null) return false;

        IDamageable damageable = target.GetComponent<IDamageable>();
        if (damageable == null) damageable = target.GetComponentInParent<IDamageable>();

        if (damageable != null)
        {
            if (!damageable.IsAlive) return false;
            damageable.ApplyHit(hitInfo);
            return true;
        }

        // 相容尚未改寫 IDamageable 的目標
        PlayerController player = target.GetComponentInParent<PlayerController>();
        if (player != null)
        {
            player.TakeDamageFromEnemy(hitInfo.Damage);
            return true;
        }

        Tether.Boss.BossController boss = target.GetComponentInParent<Tether.Boss.BossController>();
        if (boss != null)
        {
            boss.TakeDamage(hitInfo.Damage);
            return true;
        }

        return false;
    }
}