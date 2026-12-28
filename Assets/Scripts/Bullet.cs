using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Tether.Boss;
using Tether.Core;
using Tether.Player;
using UnityEngine;

public interface IBulletBlockingObstacle
{
    bool BlocksBullet { get; }
}

public class Bullet : MonoBehaviour
{
    [Header("基礎設定")]
    [SerializeField] private float speed = 15f;
    [SerializeField] private float lifeTime = 3f;
    [SerializeField] private Vector2 bulletSize = new Vector2(1f, 1f);
    [SerializeField] private float baseHitRadius = 0.2f; // 3.2 規格：基準半徑 0.2
    [SerializeField] private bool bulletSizeAffectsHitRadius = true; // 是否讓 bulletSize 等比縮放判定半徑

    [Header("雙圓判定倍率 (03 規格)")]
    [SerializeField] private float enemyHitRadiusMultiplier = 1.5f;   // 敵人判定 1.5x
    [SerializeField] private float terrainHitRadiusMultiplier = 0.5f; // 地形判定 0.5x
    [SerializeField] private LayerMask enemyLayerMask;
    [SerializeField] private LayerMask terrainLayerMask;

    [Header("追蹤彈設定 (最高 360°/s)")]
    [SerializeField] private bool isHoming = false;
    [SerializeField] private float maxTurnSpeedDegPerSec = 360f;
    [SerializeField] private float homingDetectRadius = 12f;

    [Header("3.4 功能彈數值設定")]
    [SerializeField] private float suppressionPoiseAmount = 170f;
    [SerializeField] private float markDurationSeconds = 10f;
    [SerializeField] private float homingBuffDurationSeconds = 5f;

    [Header("彈藥類型與數值")]
    [SerializeField] private bool isFormationBullet = false; // 是否為陣勢彈子彈
    [SerializeField] private bool isFunctionalBullet = false; // 是否為 3.4 右鍵獨立功能彈
    [SerializeField] private float damage = 10f;
    [SerializeField] private float poiseDamage = 5f;

    [Header("特效設定")]
    [SerializeField] private GameObject hitEffectPrefab;
    [SerializeField] private float hitEffectDestroyTime = 1.0f;

    private GameObject formationPrefabToSpawn; // 撞擊時產生的陣勢 Prefab
    private Action<GameObject> onFormationCreated; // 回呼函式，用來傳回產生的陣勢實例
    private bool hasDeployedFormation = false;

    private FunctionalBulletType functionalType = FunctionalBulletType.None;
    private PartnerController partnerRef;
    private PlayerShooting ownerShooting;
    private bool triggerPursuitOnFinalHit = false;
    private bool hasTriggeredPursuit = false;
    private Action<GameObject, float> onTargetMarkedWithDuration;
    private Action<Transform, float> onHomingTargetAcquired;
    private string attackId;

    public float Speed { get => speed; set => speed = value; }
    public float Damage { get => damage; set => damage = value; }
    public float PoiseDamage { get => poiseDamage; set => poiseDamage = value; }
    public float BaseHitRadius { get => baseHitRadius; set => baseHitRadius = Mathf.Max(0.01f, value); }
    public Vector2 BulletSize { get => bulletSize; set => bulletSize = value; }
    public string AttackId => attackId;

    private Vector2 moveDirection;
    private Rigidbody2D rb;
    private GameObject ownerObject;
    private Transform homingTarget;
    private bool hasStarted = false;
    private readonly List<Collider2D> candidateEnemyHits = new List<Collider2D>();
    private static readonly HashSet<string> MissingTagWarnings = new HashSet<string>();

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
    }

    private void Start()
    {
        hasStarted = true;
        Vector3 currentScale = transform.localScale;
        transform.localScale = new Vector3(currentScale.x * bulletSize.x, currentScale.y * bulletSize.y, currentScale.z);
        Destroy(gameObject, lifeTime);

        // 有設定外觀時，不顯示 Prefab 原本的純色圓形
        if (Tether.Visual.BulletFx.Attach(transform, GetVisualStyleId(), speed) && TryGetComponent(out SpriteRenderer disc))
        {
            disc.enabled = false;
        }

        CheckSpawnInsideTerrain();
    }

    /// <summary>外觀清單（BulletFxSet）裡的 id。</summary>
    private string GetVisualStyleId()
    {
        if (isFormationBullet) return ownerShooting != null ? ownerShooting.SelectedFormationEffect.ToString() : nameof(FormationEffectType.FB_Normal);
        if (isFunctionalBullet) return "Functional";
        return ownerShooting != null ? ownerShooting.NormalBulletId : null;
    }

    public float GetEffectiveBaseRadius()
    {
        float safeBase = Mathf.Max(0.02f, baseHitRadius);
        if (!bulletSizeAffectsHitRadius)
        {
            return safeBase;
        }

        float sizeScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(bulletSize.x), Mathf.Abs(bulletSize.y)));
        return safeBase * sizeScale;
    }

    private float GetTerrainHitRadius()
    {
        return GetEffectiveBaseRadius() * terrainHitRadiusMultiplier;
    }

    private static bool SafeCompareTag(Component target, string tagName)
    {
        if (target == null || string.IsNullOrEmpty(tagName)) return false;
        try
        {
            return target.CompareTag(tagName);
        }
        catch (UnityException)
        {
            if (MissingTagWarnings.Add(tagName))
            {
                Debug.LogWarning($"[Bullet] 專案尚未定義 Tag '{tagName}'，建議至 Project Settings > Tags and Layers 新增。");
            }
            return false;
        }
    }

    private static bool IsUnattackableBoss(Component comp)
    {
        if (comp == null) return false;
        BossController boss = comp.GetComponent<BossController>() ?? comp.GetComponentInParent<BossController>();
        return boss != null && (!boss.IsAlive || boss.IsInvulnerable || !boss.IsAttackableByPlayerAndPartner);
    }

    private static bool IsValidProjectileTarget(GameObject obj)
    {
        if (obj == null) return false;
        if (IsUnattackableBoss(obj.transform)) return false;
        return PartnerController.CanProjectileHitTarget(obj);
    }

    private bool IsEnemyOrBossCollider(Collider2D col)
    {
        if (col == null) return false;
        if (col.GetComponent<Bullet>() != null || col.GetComponent<FormationArea>() != null) return false;
        if (SafeCompareTag(col, "Player") || SafeCompareTag(col, "Partner")) return false;
        if (!IsValidProjectileTarget(col.gameObject)) return false;

        bool isEnemyLayer = enemyLayerMask.value != 0 && ((enemyLayerMask.value & (1 << col.gameObject.layer)) != 0);
        return isEnemyLayer
            || SafeCompareTag(col, "Enemy")
            || SafeCompareTag(col, "Boss")
            || col.GetComponentInParent<BossController>() != null
            || col.GetComponentInParent<MinionController>() != null;
    }

    private bool IsBlockingTerrainCollider(Collider2D col)
    {
        if (col == null) return false;
        if (col.GetComponent<Bullet>() != null || col.GetComponent<FormationArea>() != null) return false;
        if (SafeCompareTag(col, "Player") || SafeCompareTag(col, "Partner")) return false;
        if (SafeCompareTag(col, "Enemy") || SafeCompareTag(col, "Boss")
            || col.GetComponentInParent<BossController>() != null
            || col.GetComponentInParent<MinionController>() != null) return false;

        IBulletBlockingObstacle obstacle = col.GetComponent<IBulletBlockingObstacle>()
            ?? col.GetComponentInParent<IBulletBlockingObstacle>();
        if (obstacle != null)
        {
            return obstacle.BlocksBullet;
        }

        bool isTerrainLayer = terrainLayerMask.value != 0 && ((terrainLayerMask.value & (1 << col.gameObject.layer)) != 0);
        if (isTerrainLayer) return true;

        return SafeCompareTag(col, "Ground") || SafeCompareTag(col, "Wall");
    }

    private bool ShouldBlockBulletOnDestructible(Collider2D col, IDestructible destructible, bool brokeNow)
    {
        if (brokeNow) return true;

        DestructibleProp prop = col.GetComponent<DestructibleProp>()
            ?? col.GetComponentInParent<DestructibleProp>()
            ?? (destructible as DestructibleProp);
        if (prop != null)
        {
            return prop.BlockNonDestructiveContact;
        }

        IBulletBlockingObstacle obstacle = col.GetComponent<IBulletBlockingObstacle>()
            ?? col.GetComponentInParent<IBulletBlockingObstacle>();
        if (obstacle != null)
        {
            return obstacle.BlocksBullet;
        }

        return true;
    }

    private bool TryHandleDestructibleHit(Collider2D col, Vector2 hitPos, out bool shouldDestroyBullet)
    {
        shouldDestroyBullet = false;
        if (col == null) return false;

        IDestructible destructible = col.GetComponent<IDestructible>() ?? col.GetComponentInParent<IDestructible>();
        if (destructible == null) return false;

        DestructionSourceFlags sourceFlag = (isFunctionalBullet && functionalType == FunctionalBulletType.Explosive)
            ? DestructionSourceFlags.ExplosiveBullet
            : DestructionSourceFlags.NormalBullet;

        GameObject attackerObj = ownerObject != null ? ownerObject : gameObject;
        bool brokeNow = destructible.TryBreak(sourceFlag, attackerObj, hitPos);
        shouldDestroyBullet = ShouldBlockBulletOnDestructible(col, destructible, brokeNow);
        return true;
    }

    private void CheckSpawnInsideTerrain()
    {
        if (this == null || gameObject == null || !gameObject.activeInHierarchy) return;

        float terrainRadius = GetTerrainHitRadius();
        Collider2D[] terrainHits = Physics2D.OverlapCircleAll(transform.position, terrainRadius);
        foreach (var col in terrainHits)
        {
            if (IsBlockingTerrainCollider(col))
            {
                if (isFormationBullet)
                {
                    DeployFormationAndDestroy(col.ClosestPoint(transform.position), col.name);
                }
                else
                {
                    HandleTerrainHit(col);
                }
                return;
            }
        }
    }

    public void SetAttackContext(string newAttackId)
    {
        attackId = newAttackId;
    }

    public void Initialize(Vector2 direction, Collider2D ownerCollider)
    {
        SetupBulletDirectionAndCollision(direction, ownerCollider);
    }

    public void InitializeAsFormationBullet(Vector2 direction, Collider2D ownerCollider, GameObject formationPrefab, Action<GameObject> onCreated)
    {
        this.isFormationBullet = true;
        this.formationPrefabToSpawn = formationPrefab;
        this.onFormationCreated = onCreated;
        this.hasDeployedFormation = false;

        SetupBulletDirectionAndCollision(direction, ownerCollider);

        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null) sr.color = Color.yellow;
    }

    public void ApplyDamageAndPoiseByRatio(float finalDamage, float customRatio = 0f)
    {
        damage = finalDamage;
        poiseDamage = PoiseRatioSettings.CalculatePoise(finalDamage, customRatio);
    }

    private void DeployFormationAndDestroy(Vector2 hitPoint, string hitName)
    {
        if (hasDeployedFormation) return;
        hasDeployedFormation = true;

        if (formationPrefabToSpawn != null)
        {
            GameObject spawnedFormation = Instantiate(formationPrefabToSpawn, hitPoint, Quaternion.identity);
            onFormationCreated?.Invoke(spawnedFormation);
            Debug.Log($"<color=yellow>[FormationBullet] 陣勢彈撞擊 {hitName}，於 {hitPoint} 部署陣勢！</color>");
        }

        SpawnHitEffect(hitPoint, -moveDirection);
        Destroy(gameObject);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!isFormationBullet || hasDeployedFormation || other == null) return;
        if (other.GetComponent<Bullet>() != null || other.GetComponent<FormationArea>() != null) return;
        if (SafeCompareTag(other, "Player") || SafeCompareTag(other, "Partner")) return;
        if (IsUnattackableBoss(other)) return;

        if (IsEnemyOrBossCollider(other) || IsBlockingTerrainCollider(other))
        {
            DeployFormationAndDestroy(other.ClosestPoint(transform.position), other.name);
        }
    }

    public void ConfigureFunctionalBullet(
        FunctionalBulletType type,
        float baseDmg,
        float basePoise,
        PartnerController partner,
        Action<GameObject, float> markWithDurationCallback = null,
        bool triggerPursuitOnFinalHit = false,
        PlayerShooting shootingRef = null,
        bool isFunctionalShot = false,
        float customParam = 0f,
        Action<Transform, float> homingAcquiredCallback = null)
    {
        functionalType = type;
        isFunctionalBullet = isFunctionalShot;
        damage = baseDmg;
        poiseDamage = basePoise;
        partnerRef = partner;
        onTargetMarkedWithDuration = markWithDurationCallback;
        onHomingTargetAcquired = homingAcquiredCallback;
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

        if (isFunctionalBullet && customParam > 0f)
        {
            switch (functionalType)
            {
                case FunctionalBulletType.Suppression:
                    suppressionPoiseAmount = customParam;
                    break;
                case FunctionalBulletType.Mark:
                    markDurationSeconds = customParam;
                    break;
                case FunctionalBulletType.Homing:
                    homingBuffDurationSeconds = customParam;
                    break;
            }
        }

        // 炸藥彈維持直線飛行，不啟用追蹤
        if (isFunctionalBullet && functionalType == FunctionalBulletType.Explosive)
        {
            isHoming = false;
            homingTarget = null;
        }
    }

    public void EnableHoming(float turnSpeedDegPerSec, LayerMask targetMask, float detectRadius = -1f, Transform forcedTarget = null)
    {
        if (isFunctionalBullet && functionalType == FunctionalBulletType.Explosive)
        {
            isHoming = false;
            homingTarget = null;
            return;
        }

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

        bool isForcedValid = forcedTarget != null
            && forcedTarget.gameObject.activeInHierarchy
            && IsValidProjectileTarget(forcedTarget.gameObject);

        homingTarget = isForcedValid ? forcedTarget : FindNearestHomingTarget();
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
            if (col == null || !IsValidProjectileTarget(col.gameObject)) continue;
            if (SafeCompareTag(col, "Enemy")
                || SafeCompareTag(col, "Boss")
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<MinionController>() != null)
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

        if (hasStarted)
        {
            CheckSpawnInsideTerrain();
        }
    }

    private void FixedUpdate()
    {
        if (isHoming)
        {
            if (homingTarget == null
                || !homingTarget.gameObject.activeInHierarchy
                || !IsValidProjectileTarget(homingTarget.gameObject))
            {
                homingTarget = FindNearestHomingTarget();
                if (homingTarget == null)
                {
                    isHoming = false;
                }
            }

            if (isHoming && homingTarget != null)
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

    private void EvaluateDualCircleHits()
    {
        if (hasDeployedFormation) return;

        float effectiveRadius = GetEffectiveBaseRadius();
        float enemyRadius = effectiveRadius * enemyHitRadiusMultiplier;
        float terrainRadius = effectiveRadius * terrainHitRadiusMultiplier;

        // 1. 敵人 1.5x 判定圓（同幀多個敵人時隨機選一個）
        candidateEnemyHits.Clear();
        Collider2D[] enemyHits = Physics2D.OverlapCircleAll(transform.position, enemyRadius);
        foreach (var col in enemyHits)
        {
            if (IsEnemyOrBossCollider(col))
            {
                candidateEnemyHits.Add(col);
            }
        }

        if (candidateEnemyHits.Count > 0)
        {
            int pickedIndex = UnityEngine.Random.Range(0, candidateEnemyHits.Count);
            HandleEnemyOrFormationHit(candidateEnemyHits[pickedIndex]);
            return;
        }

        // 2. 地形 / 阻隔 / 可破壞物 0.5x 判定圓
        Collider2D[] terrainHits = Physics2D.OverlapCircleAll(transform.position, terrainRadius);
        foreach (var col in terrainHits)
        {
            if (col == null) continue;
            if (col.GetComponent<Bullet>() != null || col.GetComponent<FormationArea>() != null) continue;
            if (SafeCompareTag(col, "Player") || SafeCompareTag(col, "Partner")) continue;

            Vector2 hitPos = col.ClosestPoint(transform.position);
            if (TryHandleDestructibleHit(col, hitPos, out bool shouldDestroyBullet))
            {
                if (!shouldDestroyBullet)
                {
                    continue;
                }

                if (isFormationBullet)
                {
                    DeployFormationAndDestroy(hitPos, col.name);
                    return;
                }

                SpawnHitEffect(hitPos, -moveDirection);
                PlayImpactFx(hitPos);
                Destroy(gameObject);
                return;
            }

            if (IsBlockingTerrainCollider(col))
            {
                if (isFormationBullet)
                {
                    DeployFormationAndDestroy(hitPos, col.name);
                }
                else
                {
                    HandleTerrainHit(col);
                }
                return;
            }
        }
    }

    private void TriggerPursuitIfEligibleOnHit(GameObject target)
    {
        if (hasTriggeredPursuit || target == null) return;
        if (IsUnattackableBoss(target.transform) || PartnerController.IsUntargetableCandidate(target)) return;
        BossController hitBoss = target.GetComponent<BossController>() ?? target.GetComponentInParent<BossController>();
        if (hitBoss != null && PartnerController.IsHalfAirBoss(hitBoss))
        {
            if (triggerPursuitOnFinalHit || (isFunctionalBullet && functionalType == FunctionalBulletType.Pursuit))
            {
                Debug.Log($"<color=yellow>[B1-06] 最後一發／追擊彈命中半空老卡爾（{hitBoss.name}），不觸發追擊</color>");
            }
            return;
        }
        if (partnerRef != null && partnerRef.IsRecalledOrRecalling) return;
        if (ownerShooting != null && !ownerShooting.gameObject.activeInHierarchy) return;

        bool isEnemyOrBoss = SafeCompareTag(target.transform, "Enemy")
            || SafeCompareTag(target.transform, "Boss")
            || target.GetComponentInParent<BossController>() != null
            || target.GetComponentInParent<MinionController>() != null;
        if (!isEnemyOrBoss) return;

        bool isPursuitFunctionalShot = isFunctionalBullet && functionalType == FunctionalBulletType.Pursuit;
        bool isFinalNormalComboHit = !isFunctionalBullet && triggerPursuitOnFinalHit;

        if (!isPursuitFunctionalShot && !isFinalNormalComboHit) return;

        PursuitTriggerSource source = isPursuitFunctionalShot
            ? PursuitTriggerSource.PursuitBullet
            : PursuitTriggerSource.FinalComboHit;

        if (ownerShooting != null)
        {
            hasTriggeredPursuit = true;
            ownerShooting.TryTriggerPursuitOnTargetHit(target, functionalType, isFinalNormalComboHit);
            return;
        }

        if (partnerRef != null && !partnerRef.IsRecalledOrRecalling)
        {
            hasTriggeredPursuit = true;
            partnerRef.TriggerCoopAttack(target, source);
        }
    }

    private void HandleEnemyOrFormationHit(Collider2D collision)
    {
        if (collision == null || !IsValidProjectileTarget(collision.gameObject)) return;

        if (isFormationBullet)
        {
            Vector2 hitPoint = collision.ClosestPoint(transform.position);
            DeployFormationAndDestroy(hitPoint, collision.name);
            return;
        }

        GameObject hitTarget = collision.gameObject;
        Vector2 hitPos = collision.ClosestPoint(transform.position);
        string effectiveAttackId = string.IsNullOrWhiteSpace(attackId)
            ? $"ATK_BULLET_{Guid.NewGuid().ToString("N").Substring(0, 8)}"
            : attackId;

        if (isFunctionalBullet)
        {
            ExecuteFunctionalBulletHit(hitTarget, hitPos, effectiveAttackId);
            PlayImpactFx(hitPos);
            Tether.Audio.CombatAudio.FunctionalHit(functionalType, hitPos);
            SpawnHitEffect(hitPos, -moveDirection);
            Destroy(gameObject);
            return;
        }

        float finalDamage = damage;
        if (ownerShooting != null)
        {
            finalDamage += ownerShooting.GetMarkDamageBonus(hitTarget, DamageSourceType.PlayerBullet, isContinuousDamage: false);
        }

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: finalDamage,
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

    private void ExecuteFunctionalBulletHit(GameObject hitTarget, Vector2 hitPos, string effectiveAttackId)
    {
        switch (functionalType)
        {
            case FunctionalBulletType.Suppression:
                BossController boss = hitTarget.GetComponent<BossController>() ?? hitTarget.GetComponentInParent<BossController>();
                if (boss != null)
                {
                    if (!boss.IsAlive || boss.IsInvulnerable || !boss.IsAttackableByPlayerAndPartner) return;
                    boss.ApplyPoiseDamage(suppressionPoiseAmount);
                }
                else
                {
                    CombatHitInfo poiseOnlyHit = new CombatHitInfo(
                        damage: 0f,
                        poiseDamage: suppressionPoiseAmount,
                        hitStunDuration: 0.1f,
                        sourceType: DamageSourceType.PlayerBullet,
                        attacker: ownerObject,
                        hitDirection: moveDirection,
                        canBeParried: false,
                        attackId: effectiveAttackId,
                        hitPosition: hitPos
                    );
                    CombatHitUtility.SendHit(hitTarget, poiseOnlyHit);
                }
                break;

            case FunctionalBulletType.Mark:
                onTargetMarkedWithDuration?.Invoke(hitTarget, markDurationSeconds);
                break;

            case FunctionalBulletType.Pursuit:
                TriggerPursuitIfEligibleOnHit(hitTarget);
                break;

            case FunctionalBulletType.Homing:
                onHomingTargetAcquired?.Invoke(hitTarget.transform, homingBuffDurationSeconds);
                break;

            case FunctionalBulletType.Mourning:
                StatusEffectSystem statusSys = hitTarget.GetComponent<StatusEffectSystem>()
                    ?? hitTarget.GetComponentInParent<StatusEffectSystem>();
                statusSys?.ApplyMourningMark("MourningBullet");
                break;

            case FunctionalBulletType.Explosive:
                TryHandleDestructibleHit(hitTarget.GetComponent<Collider2D>(), hitPos, out _);
                break;

            case FunctionalBulletType.None:
            default:
                break;
        }
    }

    private void HandleTerrainHit(Collider2D collision)
    {
        Vector2 hitPos = collision.ClosestPoint(transform.position);
        SpawnHitEffect(hitPos, -moveDirection);
        PlayImpactFx(hitPos);
        Destroy(gameObject);
    }

    /// <summary>沒有扣血時的命中外觀；有扣血的由 HitFxPlayer 自動播放。</summary>
    private void PlayImpactFx(Vector2 position)
    {
        Tether.Visual.HitFxPlayer.PlayBulletImpact(isFunctionalBullet ? "FUNC_" : "PLY_NORMAL", position, moveDirection);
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
        float effectiveRadius = GetEffectiveBaseRadius();
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, effectiveRadius * enemyHitRadiusMultiplier);

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, effectiveRadius * terrainHitRadiusMultiplier);
    }
}