using UnityEngine;
using Tether.Boss;
using Tether.Player;
using System;

public class Bullet : MonoBehaviour
{
    [Header("基礎設定")]
    [SerializeField] private float speed = 15f;
    [SerializeField] private float lifeTime = 3f;
    [SerializeField] private Vector2 bulletSize = new Vector2(1f, 1f);
    [SerializeField] private float baseHitRadius = 0.25f;

    [Header("雙圓判定倍率 (03 規格)")]
    [SerializeField] private float enemyHitRadiusMultiplier = 1.5f;   // 敵人判定 1.5x
    [SerializeField] private float terrainHitRadiusMultiplier = 0.5f; // 地形判定 0.5x
    [SerializeField] private LayerMask enemyLayerMask;
    [SerializeField] private LayerMask terrainLayerMask;

    [Header("追蹤彈設定 (最高 360°/s)")]
    [SerializeField] private bool isHoming = false;
    [SerializeField] private float maxTurnSpeedDegPerSec = 360f;
    [SerializeField] private float homingDetectRadius = 12f;

    [Header("防卡地保護設定")]
    [SerializeField] private float spawnProtectionTime = 0.15f;

    [Header("彈藥類型與數值")]
    [SerializeField] private bool isFormationBullet = false; // 是否為陣勢彈子彈
    [SerializeField] private float damage = 10f;
    [SerializeField] private float poiseDamage = 5f;

    [Header("特效設定")]
    [SerializeField] private GameObject hitEffectPrefab;
    [SerializeField] private float hitEffectDestroyTime = 1.0f;

    private GameObject formationPrefabToSpawn; // 撞擊時產生的陣勢 Prefab
    private Action<GameObject> onFormationCreated; // 回呼函式，用來傳回產生的陣勢實例

    private FunctionalBulletType functionalType = FunctionalBulletType.None;
    private float explosiveRadius = 2.5f;
    private float explosiveDamageMultiplier = 1.4f;
    private PartnerController partnerRef;
    private PlayerShooting ownerShooting;
    private bool triggerPursuitOnFinalHit = false;
    private bool hasTriggeredPursuit = false;
    private Action<GameObject> onTargetMarked;
    private string attackId;

    public float Speed { get => speed; set => speed = value; }
    public float Damage { get => damage; set => damage = value; }
    public float PoiseDamage { get => poiseDamage; set => poiseDamage = value; }
    public string AttackId => attackId;

    private Vector2 moveDirection;
    private Rigidbody2D rb;
    private float spawnTime;
    private GameObject ownerObject;
    private Transform homingTarget;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
    }

    private void Start()
    {
        spawnTime = Time.time;
        Vector3 currentScale = transform.localScale;
        transform.localScale = new Vector3(currentScale.x * bulletSize.x, currentScale.y * bulletSize.y, currentScale.z);
        Destroy(gameObject, lifeTime);
    }

    public void SetAttackContext(string newAttackId)
    {
        attackId = newAttackId;
    }

    // 普通子彈初始化
    public void Initialize(Vector2 direction, Collider2D ownerCollider)
    {
        SetupBulletDirectionAndCollision(direction, ownerCollider);
    }

    // ★ 陣勢彈專用初始化
    public void InitializeAsFormationBullet(Vector2 direction, Collider2D ownerCollider, GameObject formationPrefab, Action<GameObject> onCreated)
    {
        this.isFormationBullet = true;
        this.formationPrefabToSpawn = formationPrefab;
        this.onFormationCreated = onCreated;

        SetupBulletDirectionAndCollision(direction, ownerCollider);

        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null) sr.color = Color.yellow; // 可選擇變色識別陣勢彈
    }

    /// <summary>
    /// 配置 6 種功能彈參數（抑制／標記／追擊／追蹤／報喪／炸藥）
    /// </summary>
    public void ConfigureFunctionalBullet(
        FunctionalBulletType type,
        float baseDmg,
        float basePoise,
        PartnerController partner,
        Action<GameObject> markCallback = null,
        float expRadius = 2.5f,
        float expDmgMult = 1.4f,
        bool triggerPursuitOnFinalHit = false,
        PlayerShooting shootingRef = null)
    {
        functionalType = type;
        damage = baseDmg;
        poiseDamage = basePoise;
        partnerRef = partner;
        onTargetMarked = markCallback;
        explosiveRadius = expRadius;
        explosiveDamageMultiplier = expDmgMult;
        this.triggerPursuitOnFinalHit = triggerPursuitOnFinalHit;
        ownerShooting = shootingRef;

        if (ownerShooting == null && ownerObject != null)
        {
            ownerShooting = ownerObject.GetComponent<PlayerShooting>();
        }
        if (partnerRef == null && ownerShooting != null)
        {
            partnerRef = ownerShooting.GetComponent<PartnerController>();
        }

        switch (type)
        {
            case FunctionalBulletType.Suppression:
                poiseDamage *= 1.8f;
                damage *= 0.9f;
                break;
            case FunctionalBulletType.Mark:
                damage *= 1.1f;
                break;
            case FunctionalBulletType.Pursuit:
                damage *= 1.15f;
                break;
            case FunctionalBulletType.Homing:
                damage *= 1.05f;
                EnableHoming(maxTurnSpeedDegPerSec, enemyLayerMask);
                break;
        }
    }

    /// <summary>
    /// 啟用追蹤模式，轉向角速度上限 360°/s
    /// </summary>
    public void EnableHoming(float turnSpeedDegPerSec, LayerMask targetMask, float detectRadius = -1f)
    {
        isHoming = true;
        maxTurnSpeedDegPerSec = Mathf.Clamp(turnSpeedDegPerSec > 0f ? turnSpeedDegPerSec : 360f, 0f, 360f);
        if (targetMask.value != 0)
        {
            enemyLayerMask = targetMask;
        }
        if (detectRadius > 0f)
        {
            homingDetectRadius = detectRadius;
        }
        homingTarget = FindNearestHomingTarget();
    }

    private Transform FindNearestHomingTarget()
    {
        Collider2D[] candidates = enemyLayerMask.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, homingDetectRadius, enemyLayerMask)
            : Physics2D.OverlapCircleAll(transform.position, homingDetectRadius);

        Transform best = null;
        float minDist = Mathf.Infinity;

        foreach (var col in candidates)
        {
            if (col == null) continue;
            if (col.CompareTag("Enemy") || col.CompareTag("Boss") || col.GetComponentInParent<BossController>() != null)
            {
                float d = Vector2.Distance(transform.position, col.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    best = col.transform;
                }
            }
        }
        return best;
    }

    private void SetupBulletDirectionAndCollision(Vector2 direction, Collider2D ownerCollider)
    {
        moveDirection = direction.normalized;
        float angle = Mathf.Atan2(moveDirection.y, moveDirection.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0, 0, angle);

        Collider2D bulletCollider = GetComponent<Collider2D>();
        GameObject playerObj = GameObject.FindWithTag("Player");

        if (ownerCollider != null)
        {
            ownerObject = ownerCollider.attachedRigidbody != null
                ? ownerCollider.attachedRigidbody.gameObject
                : ownerCollider.gameObject;
        }
        else if (playerObj != null)
        {
            ownerObject = playerObj;
        }

        if (ownerShooting == null && ownerObject != null)
        {
            ownerShooting = ownerObject.GetComponent<PlayerShooting>();
        }

        if (playerObj != null && bulletCollider != null)
        {
            Collider2D[] playerColliders = playerObj.GetComponentsInChildren<Collider2D>();
            foreach (var col in playerColliders)
            {
                Physics2D.IgnoreCollision(bulletCollider, col);
            }
        }
        else if (bulletCollider != null && ownerCollider != null)
        {
            Physics2D.IgnoreCollision(bulletCollider, ownerCollider);
        }
    }

    private void FixedUpdate()
    {
        if (isHoming)
        {
            if (homingTarget == null || !homingTarget.gameObject.activeInHierarchy)
            {
                homingTarget = FindNearestHomingTarget();
            }

            if (homingTarget != null)
            {
                Vector2 desiredDir = ((Vector2)homingTarget.position - (Vector2)transform.position).normalized;
                float currentAngle = Mathf.Atan2(moveDirection.y, moveDirection.x) * Mathf.Rad2Deg;
                float targetAngle = Mathf.Atan2(desiredDir.y, desiredDir.x) * Mathf.Rad2Deg;

                float clampedTurnSpeed = Mathf.Min(maxTurnSpeedDegPerSec, 360f);
                float nextAngle = Mathf.MoveTowardsAngle(currentAngle, targetAngle, clampedTurnSpeed * Time.fixedDeltaTime);
                float rad = nextAngle * Mathf.Deg2Rad;
                moveDirection = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)).normalized;
                transform.rotation = Quaternion.Euler(0, 0, nextAngle);
            }
        }

        if (rb != null)
        {
            rb.linearVelocity = moveDirection * speed;
        }
        else
        {
            transform.position += (Vector3)(moveDirection * speed * Time.fixedDeltaTime);
        }

        EvaluateDualCircleHits();
    }

    /// <summary>
    /// 雙圓判定：敵人 1.5x 判定圈、地形 0.5x 判定圈；穿過投射物與陣地
    /// </summary>
    private void EvaluateDualCircleHits()
    {
        float effectiveRadius = Mathf.Max(0.02f, baseHitRadius * Mathf.Max(bulletSize.x, bulletSize.y));
        float enemyRadius = effectiveRadius * enemyHitRadiusMultiplier;
        float terrainRadius = effectiveRadius * terrainHitRadiusMultiplier;

        // 1. 敵人 1.5x 判定圓
        Collider2D[] enemyHits = Physics2D.OverlapCircleAll(transform.position, enemyRadius);
        foreach (var col in enemyHits)
        {
            if (col == null) continue;
            if (col.GetComponent<Bullet>() != null || col.GetComponent<FormationArea>() != null) continue;
            if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;

            bool isEnemyLayer = enemyLayerMask.value != 0 && ((enemyLayerMask.value & (1 << col.gameObject.layer)) != 0);
            if (isEnemyLayer || col.CompareTag("Enemy") || col.CompareTag("Boss") || col.GetComponentInParent<BossController>() != null)
            {
                HandleEnemyOrFormationHit(col);
                return;
            }
        }

        // 防卡地保護
        if (Time.time - spawnTime < spawnProtectionTime) return;

        // 2. 地形 0.5x 判定圓
        Collider2D[] terrainHits = Physics2D.OverlapCircleAll(transform.position, terrainRadius);
        foreach (var col in terrainHits)
        {
            if (col == null) continue;
            if (col.GetComponent<Bullet>() != null || col.GetComponent<FormationArea>() != null) continue;
            if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;

            bool isTerrainLayer = terrainLayerMask.value != 0 && ((terrainLayerMask.value & (1 << col.gameObject.layer)) != 0);
            if (isTerrainLayer || col.CompareTag("Ground"))
            {
                HandleTerrainHit(col);
                return;
            }
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        // 穿過投射物、陣地、主角與夥伴
        if (collision.GetComponent<Bullet>() != null) return;
        if (collision.CompareTag("Player")) return;
        if (collision.GetComponent<FormationArea>() != null) return;

        if (collision.GetComponentInParent<PartnerController>() != null || collision.CompareTag("Partner"))
        {
            return;
        }

        // 2. 陣勢彈或敵人命中
        if (isFormationBullet || collision.CompareTag("Enemy") || collision.CompareTag("Boss") || collision.GetComponentInParent<BossController>() != null)
        {
            HandleEnemyOrFormationHit(collision);
            return;
        }

        // 防卡地保護
        if (Time.time - spawnTime < spawnProtectionTime) return;

        // 3. 擊中地形障礙物
        HandleTerrainHit(collision);
    }

    private void TriggerPursuitIfEligibleOnHit(GameObject target)
    {
        if (hasTriggeredPursuit || target == null) return;

        bool isEnemyOrBoss = target.CompareTag("Enemy")
            || target.CompareTag("Boss")
            || target.GetComponentInParent<BossController>() != null;
        if (!isEnemyOrBoss) return;

        if (ownerShooting != null)
        {
            hasTriggeredPursuit = true;
            ownerShooting.TryTriggerPursuitOnTargetHit(target, functionalType, triggerPursuitOnFinalHit);
            return;
        }

        if (partnerRef != null && (triggerPursuitOnFinalHit || functionalType == FunctionalBulletType.Pursuit))
        {
            hasTriggeredPursuit = true;
            partnerRef.TriggerCoopAttack();
        }
    }

    private void HandleEnemyOrFormationHit(Collider2D collision)
    {
        if (isFormationBullet)
        {
            Vector2 hitPoint = collision.ClosestPoint(transform.position);

            if (formationPrefabToSpawn != null)
            {
                GameObject spawnedFormation = Instantiate(formationPrefabToSpawn, hitPoint, Quaternion.identity);
                onFormationCreated?.Invoke(spawnedFormation);
                Debug.Log($"<color=yellow>[FormationBullet] 陣勢彈成功擊中 {collision.name}！於 {hitPoint} 展開陣勢！</color>");
            }

            SpawnHitEffect(hitPoint, -moveDirection);
            Destroy(gameObject);
            return;
        }

        GameObject hitTarget = collision.gameObject;
        Vector2 hitPos = collision.ClosestPoint(transform.position);
        string effectiveAttackId = string.IsNullOrWhiteSpace(attackId)
            ? $"ATK_BULLET_{Guid.NewGuid().ToString("N").Substring(0, 8)}"
            : attackId;

        if (functionalType == FunctionalBulletType.Mark)
        {
            onTargetMarked?.Invoke(hitTarget);
        }
        else if (functionalType == FunctionalBulletType.Mourning)
        {
            StatusEffectSystem statusSys = hitTarget.GetComponent<StatusEffectSystem>()
                ?? hitTarget.GetComponentInParent<StatusEffectSystem>();
            statusSys?.ApplyMourningMark("MourningBullet");
        }
        else if (functionalType == FunctionalBulletType.Explosive)
        {
            Collider2D[] splashHits = Physics2D.OverlapCircleAll(hitPos, explosiveRadius);
            foreach (var col in splashHits)
            {
                if (col == null || col.CompareTag("Player") || col.CompareTag("Partner")) continue;
                if (col.CompareTag("Enemy") || col.CompareTag("Boss") || col.GetComponentInParent<BossController>() != null)
                {
                    CombatHitInfo splashInfo = new CombatHitInfo(
                        damage: damage * explosiveDamageMultiplier,
                        poiseDamage: poiseDamage * 1.5f,
                        hitStunDuration: 0.2f,
                        sourceType: DamageSourceType.PlayerBullet,
                        attacker: ownerObject,
                        hitDirection: moveDirection,
                        canBeParried: false,
                        attackId: $"{effectiveAttackId}_SPLASH",
                        hitPosition: col.ClosestPoint(hitPos)
                    );
                    CombatHitUtility.SendHit(col.gameObject, splashInfo);
                }
            }
            TriggerPursuitIfEligibleOnHit(hitTarget);
            SpawnHitEffect(hitPos, -moveDirection);
            Destroy(gameObject);
            return;
        }

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: damage,
            poiseDamage: poiseDamage,
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PlayerBullet,
            attacker: ownerObject,
            hitDirection: moveDirection,
            canBeParried: false,
            attackId: effectiveAttackId,
            hitPosition: hitPos
        );

        CombatHitUtility.SendHit(hitTarget, hitInfo);
        TriggerPursuitIfEligibleOnHit(hitTarget);

        SpawnHitEffect(hitPos, -moveDirection);
        Destroy(gameObject);
    }

    private void HandleTerrainHit(Collider2D collision)
    {
        SpawnHitEffect(collision.ClosestPoint(transform.position), -moveDirection);
        Destroy(gameObject);
    }

    private void SpawnHitEffect(Vector3 spawnPosition, Vector2 hitNormal)
    {
        if (hitEffectPrefab == null) return;
        float angle = Mathf.Atan2(hitNormal.y, hitNormal.x) * Mathf.Rad2Deg;
        Quaternion rotation = Quaternion.AngleAxis(angle, Vector3.forward);
        GameObject effect = Instantiate(hitEffectPrefab, spawnPosition, rotation);
        Destroy(effect, hitEffectDestroyTime);
    }

    private void OnDrawGizmosSelected()
    {
        float effectiveRadius = Mathf.Max(0.02f, baseHitRadius * Mathf.Max(bulletSize.x, bulletSize.y));
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, effectiveRadius * enemyHitRadiusMultiplier);

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, effectiveRadius * terrainHitRadiusMultiplier);
    }
}