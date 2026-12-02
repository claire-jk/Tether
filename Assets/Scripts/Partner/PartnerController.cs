using System.Collections;
using System.Collections.Generic;
using Tether.Boss;
using Tether.Core;
using UnityEditor.Search;
using UnityEngine;

public enum PartnerAIState
{
    FollowPlayer,   // 保底：跟隨主角
    ChaseTarget,    // 追蹤敵人/Boss
    AttackTarget    // 攻擊目標
}

public class PartnerController : MonoBehaviour, IDamageable
{
    [Header("核心引用")]
    [SerializeField] private Transform playerTransform; // 主角位置
    [SerializeField] private PlayerController playerController;
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private Transform bossTransform;    // 指定 Boss 位置

    [Header("06 當前套用追憶配置")]
    [SerializeField] private RemembranceConfig activeRemembrance;

    [Header("AI 索敵與仇恨設定 (04 規格)")]
    [SerializeField] private LayerMask enemyLayer;                // 敵人/Boss Layer
    [SerializeField] private LayerMask obstacleLayer;             // 牆壁/障礙物 Layer (檢測線段阻擋)
    [SerializeField] private float detectionRadius = 8f;         // 搜尋半徑 8 unit
    [SerializeField] private float attackRange = 1.5f;            // 攻擊距離 1.5 unit
    [SerializeField] private float aiMoveSpeed = 5f;             // 追速 5 unit/s
    [SerializeField] private float baseAttackInterval = 1.3f;     // 獨立普攻基準間隔 1.3s（1=1.3s）
    [SerializeField] private float attackInterval = 1.3f;         // 實際普攻間隔（基準 * 倍率）
    [SerializeField] private float attackDamage = 15f;           // 普攻傷害值（或由追憶區間計算）
    [SerializeField] private float attackPoiseDamage = 10f;      // 普攻削韌值
    [SerializeField] private float maxUnreachableTime = 3f;      // 無法到達 3s 暫時排除
    [SerializeField] private float unreachableExcludeDuration = 3f;// 排除 3s 後恢復

    [Header("追擊衝刺設定 (04 規格：25 unit/s / 0.12s / 必中)")]
    [SerializeField] private float pursuitDashSpeed = 25f;        // 追擊衝刺速度 25 unit/s
    [SerializeField] private float pursuitDashDuration = 0.12f;   // 追擊衝刺時長 0.12s
    [SerializeField] private float pursuitDamageMultiplier = 0.75f;
    [SerializeField] private float pursuitPoiseMultiplier = 0.75f;

    [Header("防禦模式移動設定 (04 規格：12 unit/s / 空中各限 1 次跳躍)")]
    [SerializeField] private float defenseMoveSpeed = 12f;        // 防禦模式移動速度 12 unit/s
    [SerializeField] private float defenseJumpVelocity = 12f;       // 防禦模式一段跳初速
    [SerializeField] private float defenseDoubleJumpVelocity = 10.5f;// 防禦模式二段跳初速
    [SerializeField] private Transform groundCheck;
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private float groundCheckRadius = 0.2f;

    [Header("放出夥伴球與地形判定設定 (2.1 模式切換 / 05 機制破壞)")]
    [SerializeField] private float defaultBallFlySpeed = 25f;
    [SerializeField] private float defaultBallFlyDuration = 0.5f;
    [SerializeField] private float defaultExpandDelay = 0.5f;
    [Tooltip("地形判定半徑相對於本體的倍率（2.1 / 3.2 規格：0.5 倍）")]
    [SerializeField] private float terrainCheckRadiusMultiplier = 0.5f;

    [Header("06 屠夫：5 顆追蹤屍塊（各 60 傷 / 冷卻 10s）")]
    [SerializeField] private KeyCode butcherTriggerKey = KeyCode.None; // 改由收回事件驅動；需要手動測試時可改回 KeyCode.G
    [SerializeField] private int butcherChunkCount = 5;           // 5 顆追蹤屍塊
    [SerializeField] private float butcherChunkDamage = 60f;      // 每顆 60 傷
    [SerializeField] private float butcherChunkPoiseDamage = 15f;
    [SerializeField] private float butcherCooldown = 10f;         // 內部冷卻 10s
    [SerializeField] private float butcherSpawnInterval = 0.12f;
    [SerializeField] private GameObject butcherChunkPrefab;       // 若指定 Prefab 會掛載 HomingCorpseChunk

    [Header("06 反叛者：格擋視窗（0.3s）與反擊追擊")]
    [SerializeField] private float rebelCounterDamage = 35f;
    [SerializeField] private float rebelCounterPoiseDamage = 20f;
    [SerializeField] private float rebelCounterDashSpeed = 26f;
    [SerializeField] private float rebelCounterDashDuration = 0.15f;

    private const string ButcherCooldownKey = "Partner_ButcherChunks";

    // 追憶動態數值區間
    private bool useRemembranceDamageRange = false;
    private int noraAttackMin = 76;
    private int noraAttackMax = 84;
    private int pursuitMin = 147;
    private int pursuitMax = 163;
    private float nextButcherReadyTime = -999f;
    private bool pursuitTriggeredInCurrentRecall = false;

    // AI 內部狀態控制
    private PartnerAIState currentState = PartnerAIState.FollowPlayer;
    private Transform currentTarget;
    private float targetUnreachableTimer = 0f;
    private float nextAttackTime = 0f;
    private readonly Dictionary<Transform, float> excludedTargets = new Dictionary<Transform, float>();

    // 追擊衝刺與排隊狀態
    private bool isPursuitDashing = false;
    private float pursuitDashTimer = 0f;
    private Vector2 pursuitDashDir = Vector2.right;
    private Transform pursuitDashTarget;
    private int queuedPursuitCount = 0;
    private Coroutine pursuitCoroutine;
    private Coroutine butcherCoroutine;

    // 防禦模式跳躍次數限制（空中各限 1 次，落地重置）
    private bool isDefenseGrounded = false;
    private int airSingleJumpUsedCount = 0;
    private int airDoubleJumpUsedCount = 0;

    // 放出球飛行與展開狀態
    private bool isBallFlying = false;
    private bool isExpandingDeploy = false;
    private bool isControllingPartner = false;
    private Vector2 ballFlyDirection = Vector2.right;
    private float currentBallSpeed = 25f;
    private float ballFlyTimer = 0f;
    private Coroutine punchCoroutine;

    [Header("追隨與懸浮設定")]
    [SerializeField] private Vector3 followOffset = new Vector3(-1.5f, 1f, 0f); // 懸浮偏移量
    [SerializeField] private float followSpeed = 8f;      // 平滑追隨速度

    [Header("夥伴機體移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerMechGroundMove = new MovementData(12f, 70f, 90f, 140f);
    [SerializeField] private MovementData partnerMechAirMove = new MovementData(12f, 35f, 15f, 70f);

    [Header("夥伴 NPC 移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerNPCGroundMove = new MovementData(8f, 40f, 60f, 80f);
    [SerializeField] private MovementData partnerNPCAirMove = new MovementData(8f, 20f, 10f, 40f);

    [Header("登場與收回衝刺設定")]
    [SerializeField] private float rushSpeed = 25f;
    [SerializeField] private float rushDuration = 0.5f;
    [SerializeField] private float recallSpeed = 30f;

    private float rushTimer = 0f;
    private bool isRushing = false;
    private bool isRecalling = false;
    private bool isMarkedRecalled = false;

    [Header("Parry 招架機制 (0.3s 視窗)")]
    [SerializeField] private float parryWindowDuration = 0.3f;
    private float parryTimer = 0f;
    private bool isParrying = false;

    private bool isInvincible = false;

    private SpriteRenderer spriteRenderer;
    private Collider2D partnerCollider;
    private Rigidbody2D rb;
    private bool isFacingRight = true;
    private bool isAttacking = false;

    public bool IsDisabled => false;
    public bool IsAlive => playerController == null || playerController.IsAlive;
    public float CurrentHealth => playerController != null ? playerController.CurrentHealth : 100f;
    public float MaxHealth => playerController != null ? playerController.MaxHealth : 100f;
    public bool IsParrying => isParrying;
    public bool IsBallFlying => isBallFlying;
    public bool IsExpandingDeploy => isExpandingDeploy;
    public bool IsControllingPartner => isControllingPartner;
    public bool IsPursuitDashing => isPursuitDashing;
    public bool IsRecalledOrRecalling => isMarkedRecalled || isRecalling || (switchManager != null && switchManager.currentState == GameControlState.Recalled);
    public RemembranceConfig ActiveRemembrance => activeRemembrance;

    public bool IsButcherOnCooldown
    {
        get
        {
            if (Time.time < nextButcherReadyTime) return true;
            return CooldownManager.Instance != null && CooldownManager.Instance.IsOnCooldown(ButcherCooldownKey);
        }
    }

    private GameControlState lastControlState;
    private readonly List<Transform> expiredExcludeKeys = new List<Transform>();

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        partnerCollider = GetComponent<Collider2D>();
        rb = GetComponent<Rigidbody2D>();

        if (playerTransform == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            if (p != null)
            {
                playerTransform = p.transform;
                if (playerController == null) playerController = p.GetComponent<PlayerController>();
            }
        }
        else if (playerController == null)
        {
            playerController = playerTransform.GetComponent<PlayerController>();
        }

        if (activeRemembrance == null && playerController?.ActiveLoadout != null)
        {
            ApplyRemembranceConfig(playerController.ActiveLoadout.GetEquippedRemembrance());
        }
    }

    private void OnEnable()
    {
        if (switchManager != null)
        {
            switchManager.OnPartnerRecalled += HandlePartnerRecalledEvent;
        }

        if (switchManager == null || switchManager.currentState == GameControlState.Deployed)
        {
            isMarkedRecalled = false;
            SetPartnerActive(true);
            SetIndependentHitboxesEnabled(true);
            TriggerRushToBoss();
        }
    }

    private void OnDisable()
    {
        if (switchManager != null)
        {
            switchManager.OnPartnerRecalled -= HandlePartnerRecalledEvent;
        }
    }

    /// <summary>
    /// 套用裝備中的追憶配置，同步諾拉普攻／追擊數值區間、攻速倍率與收回效果參數
    /// </summary>
    public void ApplyRemembranceConfig(RemembranceConfig config)
    {
        activeRemembrance = config;
        if (config == null)
        {
            useRemembranceDamageRange = false;
            attackInterval = baseAttackInterval;
            return;
        }

        useRemembranceDamageRange = true;
        noraAttackMin = Mathf.Max(0, Mathf.Min(config.noraAttackMin, config.noraAttackMax));
        noraAttackMax = Mathf.Max(noraAttackMin, Mathf.Max(config.noraAttackMin, config.noraAttackMax));
        pursuitMin = Mathf.Max(0, Mathf.Min(config.pursuitMin, config.pursuitMax));
        pursuitMax = Mathf.Max(pursuitMin, Mathf.Max(config.pursuitMin, config.pursuitMax));

        float intervalMult = config.attackIntervalMultiplier > 0f ? config.attackIntervalMultiplier : 1f;
        attackInterval = baseAttackInterval * intervalMult;

        if (config.chunkCount > 0)
        {
            butcherChunkCount = config.chunkCount;
        }
        if (config.parryWindow > 0f)
        {
            parryWindowDuration = config.parryWindow;
        }
        if (config.recallEffect == RemembranceRecallEffectType.FireChunks)
        {
            if (config.recallEffectParam > 0f) butcherChunkDamage = config.recallEffectParam;
            if (config.recallEffectCooldown >= 0f) butcherCooldown = config.recallEffectCooldown;
        }
    }

    /// <summary>
    /// 供 GM 指令使用：立即結束追憶收回效果內部冷卻
    /// </summary>
    public void ResetRecallEffectCooldown()
    {
        nextButcherReadyTime = -999f;
        CooldownManager.Instance?.StartCooldown(ButcherCooldownKey, 0f);
    }

    private float RollNoraAttackDamage()
    {
        if (!useRemembranceDamageRange) return attackDamage;
        return UnityEngine.Random.Range(noraAttackMin, noraAttackMax + 1);
    }

    private float RollPursuitDamage()
    {
        if (!useRemembranceDamageRange) return attackDamage * pursuitDamageMultiplier;
        return UnityEngine.Random.Range(pursuitMin, pursuitMax + 1);
    }

    /// <summary>
    /// 訂閱 SwitchManager.OnPartnerRecalled：收回發生時驅動追憶收回效果並記錄 Log
    /// </summary>
    private void HandlePartnerRecalledEvent()
    {
        pursuitTriggeredInCurrentRecall = false;
        Transform recallTarget = currentTarget;

        RemembranceConfig rem = activeRemembrance != null
            ? activeRemembrance
            : playerController?.ActiveLoadout?.GetEquippedRemembrance();

        if (rem == null)
        {
            Debug.LogWarning("[RecallEffect] 觸發收回，但目前沒有可用的 RemembranceConfig！");
            return;
        }

        bool effectTriggered = false;
        bool wasOnCooldown = false;

        switch (rem.recallEffect)
        {
            case RemembranceRecallEffectType.FireChunks:
                wasOnCooldown = IsButcherOnCooldown;
                effectTriggered = TryTriggerButcherChunksOnRecall(recallTarget, rem);
                break;

            case RemembranceRecallEffectType.Parry:
                isParrying = true;
                parryTimer = rem.parryWindow > 0f ? rem.parryWindow : parryWindowDuration;
                effectTriggered = true;
                break;

            case RemembranceRecallEffectType.None:
            default:
                break;
        }

        string remId = !string.IsNullOrWhiteSpace(rem.remembranceId) ? rem.remembranceId : rem.name;
        string detail = $"RemembranceId={remId},Effect={rem.recallEffect},Triggered={effectTriggered},OnCooldown={wasOnCooldown}";

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Remembrance",
            "RecallEffectTriggered",
            detail
        );

        Debug.Log($"<color=cyan>[06_Remembrance][RecallEffectTriggered] {detail}</color>");
    }

    #region 06 屠夫：5 顆追蹤屍塊（各 60 傷 / 冷卻 10s / 冷卻中不影響收回）

    public bool TryTriggerButcherChunks()
    {
        return TryTriggerButcherChunksOnRecall(currentTarget, activeRemembrance);
    }

    private bool TryTriggerButcherChunksOnRecall(Transform targetBeforeRecall, RemembranceConfig remConfig)
    {
        int count = remConfig != null && remConfig.chunkCount > 0 ? remConfig.chunkCount : butcherChunkCount;
        float dmg = remConfig != null && remConfig.recallEffect == RemembranceRecallEffectType.FireChunks && remConfig.recallEffectParam > 0f
            ? remConfig.recallEffectParam
            : butcherChunkDamage;
        float cd = remConfig != null && remConfig.recallEffectCooldown >= 0f
            ? remConfig.recallEffectCooldown
            : butcherCooldown;

        if (IsButcherOnCooldown)
        {
            float rem = Mathf.Max(0f, nextButcherReadyTime - Time.time);
            Debug.Log($"<color=yellow>[Butcher] 追蹤屍塊內部冷卻中（剩餘 {rem:F1}s），收回照常執行但不發射屍塊</color>");
            return false;
        }

        if (cd > 0f)
        {
            nextButcherReadyTime = Time.time + cd;
            CooldownManager.Instance?.StartCooldown(ButcherCooldownKey, cd);
        }

        if (butcherCoroutine != null)
        {
            StopCoroutine(butcherCoroutine);
        }
        butcherCoroutine = StartCoroutine(SpawnButcherChunksRoutine(targetBeforeRecall, count, dmg));

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ButcherChunks",
            $"Count={count},DamageEach={dmg},Cooldown={cd}"
        );

        return true;
    }

    private Transform ResolveChunkTarget(Transform targetBeforeRecall)
    {
        if (targetBeforeRecall != null && targetBeforeRecall.gameObject.activeInHierarchy)
        {
            return targetBeforeRecall;
        }

        Transform nearest = null;
        float minDist = Mathf.Infinity;
        Collider2D[] hits = enemyLayer.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, detectionRadius * 2f, enemyLayer)
            : FindObjectsByType<Collider2D>();

        foreach (var col in hits)
        {
            if (col == null || !IsEnemyOrBossCandidate(col.gameObject)) continue;
            float d = Vector2.Distance(transform.position, col.transform.position);
            if (d < minDist)
            {
                minDist = d;
                nearest = col.transform;
            }
        }

        return nearest != null ? nearest : bossTransform;
    }

    private IEnumerator SpawnButcherChunksRoutine(Transform targetBeforeRecall, int count, float dmg)
    {
        int total = Mathf.Max(1, count);

        for (int i = 0; i < total; i++)
        {
            Transform activeTarget = ResolveChunkTarget(targetBeforeRecall);
            Vector2 spreadDir = Quaternion.Euler(0f, 0f, (i - (total - 1) * 0.5f) * 18f) * (isFacingRight ? Vector2.right : Vector2.left);
            Vector3 spawnPos = transform.position + (Vector3)(spreadDir * 0.6f);

            if (butcherChunkPrefab != null)
            {
                GameObject chunkObj = Instantiate(butcherChunkPrefab, spawnPos, Quaternion.identity);
                HomingCorpseChunk chunk = chunkObj.GetComponent<HomingCorpseChunk>();
                if (chunk == null)
                {
                    chunk = chunkObj.AddComponent<HomingCorpseChunk>();
                }
                chunk.Initialize(activeTarget, spreadDir, dmg, butcherChunkPoiseDamage, gameObject, enemyLayer);
            }
            else if (activeTarget != null)
            {
                Vector2 hitDir = ((Vector2)activeTarget.position - (Vector2)spawnPos).normalized;
                CombatHitInfo chunkHit = new CombatHitInfo(
                    damage: dmg,
                    poiseDamage: butcherChunkPoiseDamage,
                    hitStunDuration: 0.15f,
                    sourceType: DamageSourceType.PartnerAttack,
                    attacker: gameObject,
                    hitDirection: hitDir,
                    canBeParried: false
                );
                CombatHitUtility.SendHit(activeTarget.gameObject, chunkHit);
            }

            if (butcherSpawnInterval > 0f && i < total - 1)
            {
                yield return new WaitForSeconds(butcherSpawnInterval);
            }
        }

        butcherCoroutine = null;
    }

    #endregion

    public void BeginDeployedBallFlight(float flySpeed = -1f, float flyDuration = -1f)
    {
        isMarkedRecalled = false;
        isControllingPartner = false;
        isRecalling = false;

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        SetPartnerActive(true);
        SetIndependentHitboxesEnabled(true);

        if (playerTransform != null)
        {
            transform.position = playerTransform.position + new Vector3(isFacingRight ? 0.6f : -0.6f, 0.5f, 0f);
        }

        // 2.1 規格：無有效目標時不飛出、不受滑鼠影響，直接在佩妮洛普身邊展開
        if (!TryGetDeployAimTarget(out Vector3 aimTarget))
        {
            StartDeployExpansionAtPosition(transform.position);
            return;
        }

        isExpandingDeploy = false;
        Vector2 dir = aimTarget - transform.position;
        if (dir.sqrMagnitude <= 0.0001f)
        {
            StartDeployExpansionAtPosition(transform.position);
            return;
        }

        ballFlyDirection = dir.normalized;
        currentBallSpeed = flySpeed > 0f ? flySpeed : defaultBallFlySpeed;
        ballFlyTimer = flyDuration > 0f ? flyDuration : defaultBallFlyDuration;
        isBallFlying = true;

        if (rb != null)
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = ballFlyDirection * currentBallSpeed;
        }
    }

    private void StartDeployExpansionAtPosition(Vector3 stopPosition)
    {
        isBallFlying = false;
        isExpandingDeploy = true;
        ballFlyDirection = Vector2.zero;
        transform.position = stopPosition;

        if (rb != null)
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = Vector2.zero;
        }
    }

    public void CompleteDeployExpansion()
    {
        isBallFlying = false;
        isExpandingDeploy = false;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        SetIndependentHitboxesEnabled(true);
        ConsumeQueuedPursuitIfReady();
    }

    /// <summary>
    /// 2.1 / 4.1 邊界：僅在索敵範圍內且有視線的目標才視為可飛向的放出目標；無目標時不退回滑鼠座標
    /// </summary>
    private bool TryGetDeployAimTarget(out Vector3 targetPos)
    {
        targetPos = transform.position;

        if (IsTargetValidForDetection(currentTarget))
        {
            targetPos = currentTarget.position;
            return true;
        }

        Transform best = FindBestTargetInRangeAndLineOfSight();
        if (best != null)
        {
            SetCurrentTarget(best);
            targetPos = best.position;
            return true;
        }

        return false;
    }

    private bool IsTargetValidForDetection(Transform candidate)
    {
        if (candidate == null || !candidate.gameObject.activeInHierarchy) return false;
        if (IsTargetExcluded(candidate)) return false;

        float dist = Vector2.Distance(transform.position, candidate.position);
        if (dist > detectionRadius) return false;

        bool blocked = Physics2D.Linecast(transform.position, candidate.position, obstacleLayer);
        return !blocked;
    }

    private Transform FindBestTargetInRangeAndLineOfSight()
    {
        Transform bestTarget = null;
        float closestDistance = Mathf.Infinity;

        Collider2D[] candidates = enemyLayer.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, detectionRadius, enemyLayer)
            : Physics2D.OverlapCircleAll(transform.position, detectionRadius);

        foreach (var col in candidates)
        {
            if (col == null) continue;
            if (!IsEnemyOrBossCandidate(col.gameObject)) continue;
            if (!IsTargetValidForDetection(col.transform)) continue;

            float dist = Vector2.Distance(transform.position, col.transform.position);
            if (dist < closestDistance)
            {
                closestDistance = dist;
                bestTarget = col.transform;
            }
        }

        if (bestTarget == null && IsTargetValidForDetection(bossTransform))
        {
            bestTarget = bossTransform;
        }

        return bestTarget;
    }

    public void EnterRecalledState(bool immediate = false)
    {
        // 2.2 規格：收回時瞬間回到佩妮洛普身邊，不經由飛行速度慢慢拉回
        isMarkedRecalled = true;
        isBallFlying = false;
        isExpandingDeploy = false;
        isRushing = false;
        isRecalling = false;
        isControllingPartner = true;

        airSingleJumpUsedCount = 0;
        airDoubleJumpUsedCount = 0;

        SettlePursuitQueueAndActiveActions();

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }
        SetPartnerActive(true);
        SetIndependentHitboxesEnabled(false);

        if (playerTransform != null)
        {
            transform.position = playerTransform.position;
        }

        if (rb != null)
        {
            rb.gravityScale = 1f;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }
    }

    private void SettlePursuitQueueAndActiveActions()
    {
        if (pursuitCoroutine != null)
        {
            StopCoroutine(pursuitCoroutine);
            pursuitCoroutine = null;
        }

        if (isPursuitDashing || queuedPursuitCount > 0)
        {
            Transform settleTarget = pursuitDashTarget != null ? pursuitDashTarget : currentTarget;
            if (settleTarget != null)
            {
                ApplyPursuitGuaranteedHit(settleTarget);
            }
        }

        isPursuitDashing = false;
        pursuitDashTimer = 0f;
        pursuitDashTarget = null;
        queuedPursuitCount = 0;

        isAttacking = false;
        targetUnreachableTimer = 0f;
        currentTarget = null;
        currentState = PartnerAIState.FollowPlayer;

        if (punchCoroutine != null)
        {
            StopCoroutine(punchCoroutine);
            punchCoroutine = null;
        }
    }

    public void TriggerRushToBoss()
    {
        if (IsTargetValidForDetection(bossTransform))
        {
            isRushing = true;
            isRecalling = false;
            rushTimer = rushDuration;
            return;
        }
        isRushing = false;
    }

    public void StartRecalling()
    {
        EnterRecalledState(immediate: true);
    }

    public MovementData GetCurrentMovementData(bool isMechMode, bool isGrounded)
    {
        if (isMechMode)
        {
            return isGrounded ? partnerMechGroundMove : partnerMechAirMove;
        }
        else
        {
            return isGrounded ? partnerNPCGroundMove : partnerNPCAirMove;
        }
    }

    #region Parry 招架機制與 06 反叛者反擊追擊（0.3s 視窗 / 單次收回最多 1 次追擊）

    public void TriggerParry()
    {
        isParrying = true;
        parryTimer = parryWindowDuration;

        if (CameraShakeAndTilt.Instance != null)
        {
            CameraShakeAndTilt.Instance.TriggerParryTilt(5f, 0.15f);
        }

        StartCoroutine(ParryHitboxFrameRoutine());
    }

    private IEnumerator ParryHitboxFrameRoutine()
    {
        SetIndependentHitboxesEnabled(false);
        yield return new WaitForEndOfFrame();

        if (switchManager == null || switchManager.currentState == GameControlState.Deployed)
        {
            SetIndependentHitboxesEnabled(true);
        }
    }

    public bool CheckParrySuccess(GameObject attacker, float incomingDamage)
    {
        bool isParryRemembrance = activeRemembrance != null && activeRemembrance.recallEffect == RemembranceRecallEffectType.Parry;
        bool activeWindow = isParrying || (isParryRemembrance && switchManager != null && switchManager.currentState == GameControlState.Recalled && parryTimer > 0f);

        if (activeWindow)
        {
            OnParrySuccess(attacker);
            return true;
        }
        return false;
    }

    private void OnParrySuccess(GameObject attacker)
    {
        if (pursuitTriggeredInCurrentRecall)
        {
            return;
        }

        pursuitTriggeredInCurrentRecall = true;

        string attackerName = attacker != null ? attacker.name : "None";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ParryAndRebelCounter",
            $"Window={parryWindowDuration:F2}s,Attacker={attackerName}"
        );

        TriggerRebelCounterPursuit(attacker);
    }

    public void TriggerRebelCounterPursuit(GameObject attacker = null)
    {
        Transform target = attacker != null
            ? attacker.transform
            : (currentTarget != null ? currentTarget : bossTransform);

        StartCoroutine(RebelCounterPursuitRoutine(target));
    }

    private IEnumerator RebelCounterPursuitRoutine(Transform target)
    {
        Vector2 dir = target != null
            ? ((Vector2)target.position - (Vector2)transform.position).normalized
            : (isFacingRight ? Vector2.right : Vector2.left);

        if (dir.sqrMagnitude < 0.0001f)
        {
            dir = isFacingRight ? Vector2.right : Vector2.left;
        }

        float timer = rebelCounterDashDuration;
        while (timer > 0f)
        {
            if (target != null)
            {
                Vector2 toTarget = (Vector2)target.position - (Vector2)transform.position;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    dir = toTarget.normalized;
                }
            }

            if (rb != null)
            {
                rb.linearVelocity = dir * rebelCounterDashSpeed;
            }
            else
            {
                transform.position += (Vector3)(dir * rebelCounterDashSpeed * Time.deltaTime);
            }

            timer -= Time.deltaTime;
            yield return null;
        }

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        if (target != null)
        {
            float dmg = useRemembranceDamageRange ? RollPursuitDamage() : rebelCounterDamage;
            CombatHitInfo counterHit = new CombatHitInfo(
                damage: dmg,
                poiseDamage: rebelCounterPoiseDamage,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.PartnerAttack,
                attacker: gameObject,
                hitDirection: dir,
                canBeParried: false
            );
            CombatHitUtility.SendHit(target.gameObject, counterHit);
        }
    }

    #endregion

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (butcherTriggerKey != KeyCode.None && Input.GetKeyDown(butcherTriggerKey))
        {
            TryTriggerButcherChunks();
        }

        if (isParrying)
        {
            parryTimer -= Time.deltaTime;
            if (parryTimer <= 0f)
            {
                isParrying = false;
            }
        }

        UpdateExcludedTargets();

        if (switchManager == null || playerTransform == null) return;

        HandleFacing();

        if (switchManager.currentState == GameControlState.Deployed)
        {
            isMarkedRecalled = false;
            isRecalling = false;
            isControllingPartner = false;
            SetPartnerActive(true);

            if (isBallFlying)
            {
                HandleBallFlightUpdate();
                lastControlState = switchManager.currentState;
                return;
            }

            if (isExpandingDeploy)
            {
                if (rb != null) rb.linearVelocity = Vector2.zero;
                lastControlState = switchManager.currentState;
                return;
            }

            if (isPursuitDashing)
            {
                lastControlState = switchManager.currentState;
                return;
            }

            SearchAndSelectTarget();

            if (!isAttacking)
            {
                switch (currentState)
                {
                    case PartnerAIState.FollowPlayer:
                        FollowPlayer();
                        break;
                    case PartnerAIState.ChaseTarget:
                        HandleChaseTargetAI();
                        break;
                    case PartnerAIState.AttackTarget:
                        HandleAttackTargetAI();
                        break;
                }
            }
        }
        else
        {
            if (lastControlState == GameControlState.Deployed)
            {
                StartRecalling();
            }

            isRushing = false;

            if (isRecalling)
            {
                HandleRecallMovement();
            }
            else
            {
                HandleDefenseGroundCheckAndJumpInput();
            }
        }

        lastControlState = switchManager.currentState;
    }

    private void FixedUpdate()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (switchManager != null && switchManager.currentState == GameControlState.Recalled && !isRecalling)
        {
            HandleDefenseMovementFixed();
        }
    }

    #region 防禦模式移動（跟隨主角同步，並維護一段/二段跳計數與落地重置）

    private void HandleDefenseGroundCheckAndJumpInput()
    {
        if (playerTransform == null) return;

        bool wasGrounded = isDefenseGrounded;

        if (groundCheck != null)
        {
            isDefenseGrounded = Physics2D.OverlapCircle(groundCheck.position, groundCheckRadius, groundLayer);
        }
        else if (rb != null)
        {
            isDefenseGrounded = Mathf.Abs(rb.linearVelocity.y) < 0.01f;
        }

        if (isDefenseGrounded)
        {
            airSingleJumpUsedCount = 0;
            airDoubleJumpUsedCount = 0;
        }
        else if (wasGrounded && !isDefenseGrounded && playerController != null && playerController.IsHitStunned == false)
        {
            Rigidbody2D playerRb = playerTransform.GetComponent<Rigidbody2D>();
            if (playerRb != null && playerRb.linearVelocity.y > 0.1f)
            {
                if (airSingleJumpUsedCount < 1)
                {
                    airSingleJumpUsedCount = 1;
                }
                else if (airDoubleJumpUsedCount < 1)
                {
                    airDoubleJumpUsedCount = 1;
                }
            }
        }
    }

    private void HandleDefenseMovementFixed()
    {
        if (playerTransform == null) return;

        Vector3 targetPos = playerTransform.position;
        Rigidbody2D playerRb = playerTransform.GetComponent<Rigidbody2D>();

        if (rb != null)
        {
            rb.gravityScale = 0f;
            Vector2 toPlayer = (Vector2)(targetPos - transform.position);
            float maxStepSpeed = Mathf.Max(defenseMoveSpeed, playerRb != null ? playerRb.linearVelocity.magnitude + 15f : defenseMoveSpeed);
            Vector2 desiredVel = toPlayer / Mathf.Max(Time.fixedDeltaTime, 0.0001f);

            if (desiredVel.magnitude > maxStepSpeed)
            {
                desiredVel = desiredVel.normalized * maxStepSpeed;
            }

            rb.linearVelocity = desiredVel;
        }
        else
        {
            transform.position = Vector3.MoveTowards(transform.position, targetPos, defenseMoveSpeed * Time.fixedDeltaTime);
        }
    }

    #endregion

    private void UpdateExcludedTargets()
    {
        if (excludedTargets.Count == 0) return;

        expiredExcludeKeys.Clear();
        foreach (var pair in excludedTargets)
        {
            if (pair.Key == null || Time.time >= pair.Value)
            {
                expiredExcludeKeys.Add(pair.Key);
            }
        }

        for (int i = 0; i < expiredExcludeKeys.Count; i++)
        {
            excludedTargets.Remove(expiredExcludeKeys[i]);
        }
    }

    private bool IsTargetExcluded(Transform target)
    {
        if (target == null) return true;
        if (excludedTargets.TryGetValue(target, out float expireTime))
        {
            return Time.time < expireTime;
        }
        return false;
    }

    private void ExcludeTargetTemporarily(Transform target)
    {
        if (target == null) return;
        excludedTargets[target] = Time.time + unreachableExcludeDuration;
    }

    private float GetTerrainCheckRadius()
    {
        float baseRadius = 0.25f;
        if (partnerCollider != null)
        {
            Vector2 ext = partnerCollider.bounds.extents;
            float maxExtent = Mathf.Max(ext.x, ext.y);
            if (maxExtent > 0.001f)
            {
                baseRadius = maxExtent;
            }
        }
        return Mathf.Max(0.02f, baseRadius * Mathf.Max(0.05f, terrainCheckRadiusMultiplier));
    }

    private bool CheckReducedTerrainContact(Vector2 contactPoint, GameObject hitObj)
    {
        if (!IsTerrainObject(hitObj)) return false;

        float checkRadius = GetTerrainCheckRadius();
        LayerMask terrainMask = groundLayer | obstacleLayer;
        if (terrainMask.value != 0)
        {
            return Physics2D.OverlapCircle(contactPoint, checkRadius, terrainMask) != null;
        }

        return Vector2.Distance(transform.position, contactPoint) <= checkRadius;
    }

    private void HandleBallFlightUpdate()
    {
        ballFlyTimer -= Time.deltaTime;

        if (rb != null)
        {
            rb.linearVelocity = ballFlyDirection * currentBallSpeed;
        }
        else
        {
            transform.position += (Vector3)(ballFlyDirection * currentBallSpeed * Time.deltaTime);
        }

        if (ballFlyTimer <= 0f)
        {
            StartDeployExpansionAtPosition(transform.position);
        }
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (!isBallFlying) return;

        Vector2 contactPoint = collision.contactCount > 0
            ? collision.GetContact(0).point
            : (Vector2)transform.position;

        if (CheckReducedTerrainContact(contactPoint, collision.gameObject))
        {
            StartDeployExpansionAtPosition(contactPoint);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!isBallFlying) return;

        Vector2 hitPoint = other.ClosestPoint(transform.position);
        TryBreakDestructibleOnBallFlight(other.gameObject, hitPoint);

        if (IsWeakPointObject(other.gameObject))
        {
            switchManager?.NotifyWeakPointBroken(other.gameObject, hitPoint);
        }

        if (CheckReducedTerrainContact(hitPoint, other.gameObject))
        {
            StartDeployExpansionAtPosition(hitPoint);
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (!isBallFlying) return;

        Vector2 hitPoint = collision.contactCount > 0
            ? collision.GetContact(0).point
            : (Vector2)transform.position;

        TryBreakDestructibleOnBallFlight(collision.gameObject, hitPoint);

        if (IsWeakPointObject(collision.gameObject))
        {
            switchManager?.NotifyWeakPointBroken(collision.gameObject, hitPoint);
        }

        if (CheckReducedTerrainContact(hitPoint, collision.gameObject))
        {
            StartDeployExpansionAtPosition(hitPoint);
        }
    }

    private void TryBreakDestructibleOnBallFlight(GameObject hitObj, Vector2 hitPoint)
    {
        if (hitObj == null) return;
        IDestructible destructible = hitObj.GetComponent<IDestructible>() ?? hitObj.GetComponentInParent<IDestructible>();
        destructible?.TryBreak(DestructionSourceFlags.PartnerBallFlight, gameObject, hitPoint);
    }

    private bool IsTerrainObject(GameObject obj)
    {
        if (obj == null) return false;
        if (obj.CompareTag("Ground")) return true;
        int combinedTerrainMask = groundLayer.value | obstacleLayer.value;
        return combinedTerrainMask != 0 && ((combinedTerrainMask & (1 << obj.layer)) != 0);
    }

    private bool IsWeakPointObject(GameObject obj)
    {
        if (obj == null) return false;
        if (obj.name.Contains("WeakPoint")) return true;

        try
        {
            return obj.CompareTag("WeakPoint");
        }
        catch (UnityException)
        {
            return false;
        }
    }

    #region AI 索敵與不可達排除

    private void SearchAndSelectTarget()
    {
        Transform bestTarget = FindBestTargetInRangeAndLineOfSight();

        if (bestTarget != null)
        {
            SetCurrentTarget(bestTarget);
        }
        else
        {
            currentTarget = null;
            currentState = PartnerAIState.FollowPlayer;
        }
    }

    private bool IsEnemyOrBossCandidate(GameObject obj)
    {
        if (obj == null) return false;
        if (obj.CompareTag("Enemy") || obj.CompareTag("Boss")) return true;
        return obj.GetComponentInParent<BossController>() != null;
    }

    private void SetCurrentTarget(Transform target)
    {
        if (currentTarget != target)
        {
            currentTarget = target;
            targetUnreachableTimer = 0f;
        }

        float dist = Vector2.Distance(transform.position, currentTarget.position);
        currentState = (dist <= attackRange) ? PartnerAIState.AttackTarget : PartnerAIState.ChaseTarget;
    }

    #endregion

    #region AI 追速、獨立普攻與追擊衝刺

    private void HandleChaseTargetAI()
    {
        if (isAttacking || currentTarget == null) return;

        if (isRushing)
        {
            rushTimer -= Time.deltaTime;
            float rushDirX = Mathf.Sign(currentTarget.position.x - transform.position.x);

            if (rb != null) rb.linearVelocity = new Vector2(rushDirX * rushSpeed, rb.linearVelocity.y);
            else transform.position = Vector3.MoveTowards(transform.position, new Vector3(currentTarget.position.x, transform.position.y, transform.position.z), rushSpeed * Time.deltaTime);

            if (Vector2.Distance(transform.position, currentTarget.position) <= attackRange || rushTimer <= 0f)
            {
                isRushing = false;
            }
            return;
        }

        float directionX = Mathf.Sign(currentTarget.position.x - transform.position.x);
        if (rb != null)
        {
            rb.linearVelocity = new Vector2(directionX * aiMoveSpeed, rb.linearVelocity.y);
        }
        else
        {
            transform.position = Vector3.MoveTowards(transform.position, new Vector3(currentTarget.position.x, transform.position.y, transform.position.z), aiMoveSpeed * Time.deltaTime);
        }

        targetUnreachableTimer += Time.deltaTime;
        if (targetUnreachableTimer >= maxUnreachableTime)
        {
            ExcludeTargetTemporarily(currentTarget);
            currentTarget = null;
            targetUnreachableTimer = 0f;
            currentState = PartnerAIState.FollowPlayer;
        }
    }

    private void HandleAttackTargetAI()
    {
        if (rb != null) rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (currentTarget == null || Vector2.Distance(transform.position, currentTarget.position) > attackRange)
        {
            currentState = PartnerAIState.ChaseTarget;
            return;
        }

        if (Time.time >= nextAttackTime)
        {
            ExecuteDirectDamageAttack();
            nextAttackTime = Time.time + attackInterval;
        }
    }

    private void ExecuteDirectDamageAttack()
    {
        if (currentTarget == null) return;

        Vector3 attackDir = (currentTarget.position - transform.position).normalized;
        StartPunchAnimation(attackDir * 0.6f, 0.15f);

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: RollNoraAttackDamage(),
            poiseDamage: attackPoiseDamage,
            hitStunDuration: 0.2f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: attackDir,
            canBeParried: false
        );

        CombatHitUtility.SendHit(currentTarget.gameObject, hitInfo);
    }

    public void TriggerCoopAttack(GameObject hitTarget = null)
    {
        if (IsRecalledOrRecalling)
            return;

        if (hitTarget != null && hitTarget.activeInHierarchy)
        {
            pursuitDashTarget = hitTarget.transform;
        }

        if (isBallFlying || isExpandingDeploy || isPursuitDashing)
        {
            queuedPursuitCount++;
            return;
        }

        StartPursuitDash();
    }

    private void ConsumeQueuedPursuitIfReady()
    {
        if (queuedPursuitCount > 0 && !isPursuitDashing && !isBallFlying && !isExpandingDeploy)
        {
            if (!IsRecalledOrRecalling && (switchManager == null || switchManager.currentState == GameControlState.Deployed))
            {
                queuedPursuitCount = Mathf.Max(0, queuedPursuitCount - 1);
                StartPursuitDash();
            }
        }
    }

    private void StartPursuitDash()
    {
        if (IsRecalledOrRecalling) return;

        Transform target = (pursuitDashTarget != null && pursuitDashTarget.gameObject.activeInHierarchy)
            ? pursuitDashTarget
            : (currentTarget != null ? currentTarget : bossTransform);
        pursuitDashTarget = target;

        Vector2 dir = target != null
            ? ((Vector2)target.position - (Vector2)transform.position).normalized
            : (isFacingRight ? Vector2.right : Vector2.left);

        if (dir.sqrMagnitude < 0.0001f)
        {
            dir = isFacingRight ? Vector2.right : Vector2.left;
        }

        pursuitDashDir = dir.normalized;
        isPursuitDashing = true;
        pursuitDashTimer = pursuitDashDuration;

        if (pursuitCoroutine != null)
        {
            StopCoroutine(pursuitCoroutine);
        }
        pursuitCoroutine = StartCoroutine(PursuitDashRoutine());
    }

    private IEnumerator PursuitDashRoutine()
    {
        while (pursuitDashTimer > 0f)
        {
            if (IsRecalledOrRecalling || (switchManager != null && switchManager.currentState == GameControlState.Recalled))
            {
                yield break;
            }

            if (pursuitDashTarget != null)
            {
                Vector2 toTarget = (Vector2)pursuitDashTarget.position - (Vector2)transform.position;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    pursuitDashDir = toTarget.normalized;
                }
            }

            if (rb != null)
            {
                rb.linearVelocity = pursuitDashDir * pursuitDashSpeed;
            }
            else
            {
                transform.position += (Vector3)(pursuitDashDir * pursuitDashSpeed * Time.deltaTime);
            }

            pursuitDashTimer -= Time.deltaTime;
            yield return null;
        }

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        if (!IsRecalledOrRecalling && pursuitDashTarget != null)
        {
            ApplyPursuitGuaranteedHit(pursuitDashTarget);
        }

        isPursuitDashing = false;
        pursuitDashTarget = null;
        pursuitCoroutine = null;

        ConsumeQueuedPursuitIfReady();
    }

    private void ApplyPursuitGuaranteedHit(Transform target)
    {
        if (target == null) return;

        Vector2 hitDir = ((Vector2)target.position - (Vector2)transform.position).normalized;
        if (hitDir.sqrMagnitude < 0.0001f) hitDir = pursuitDashDir;

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: RollPursuitDamage(),
            poiseDamage: attackPoiseDamage * pursuitPoiseMultiplier,
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: hitDir,
            canBeParried: false
        );

        CombatHitUtility.SendHit(target.gameObject, hitInfo);
    }

    private void StartPunchAnimation(Vector3 offset, float duration)
    {
        if (punchCoroutine != null)
        {
            StopCoroutine(punchCoroutine);
        }
        punchCoroutine = StartCoroutine(AttackPunchAnimation(offset, duration));
    }

    private IEnumerator AttackPunchAnimation(Vector3 offset, float duration)
    {
        isAttacking = true;

        if (rb != null) rb.linearVelocity = Vector2.zero;

        Vector3 startPos = transform.position;
        Vector3 targetPos = startPos + offset + new Vector3(0, 0.3f, 0);

        float elapsed = 0f;
        float forwardTime = duration * 0.4f;
        while (elapsed < forwardTime)
        {
            transform.position = Vector3.Lerp(startPos, targetPos, elapsed / forwardTime);
            elapsed += Time.deltaTime;
            yield return null;
        }

        float returnTime = duration * 0.6f;
        elapsed = 0f;
        while (elapsed < returnTime)
        {
            transform.position = Vector3.Lerp(targetPos, startPos, elapsed / returnTime);
            elapsed += Time.deltaTime;
            yield return null;
        }

        transform.position = startPos;
        isAttacking = false;
        punchCoroutine = null;
    }

    #endregion

    #region 收回與召回移動

    private void HandleRecallMovement()
    {
        isRecalling = false;
        if (playerTransform == null) return;

        transform.position = playerTransform.position;
        if (rb != null)
        {
            rb.gravityScale = 1f;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }
    }

    private void FollowPlayer()
    {
        if (isAttacking) return;

        Vector3 targetOffset = followOffset;
        if (playerTransform.localScale.x < 0)
        {
            targetOffset.x = -followOffset.x;
        }

        Vector3 targetPosition = playerTransform.position + targetOffset;
        transform.position = Vector3.Lerp(transform.position, targetPosition, Time.deltaTime * followSpeed);
    }

    #endregion

    #region 單一血條受擊與招架處理

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (!IsAlive) return;

        // 攻擊模式（放出狀態）完全不受傷，也不轉嫁傷害給主角
        if (switchManager != null && switchManager.currentState == GameControlState.Deployed)
        {
            return;
        }

        if (switchManager != null && switchManager.currentState == GameControlState.Recalled)
        {
            return;
        }

        if (partnerCollider != null && !partnerCollider.enabled)
        {
            return;
        }

        if (hitInfo.CanBeParried && CheckParrySuccess(hitInfo.Attacker, hitInfo.Damage))
        {
            return;
        }

        TakeDamage(hitInfo.Damage, hitInfo.HitStunDuration);
    }

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, -1f);
    }

    private void TakeDamage(float amount, float customStunDuration)
    {
        if (!IsAlive || isInvincible) return;

        // 攻擊模式（放出狀態）完全不受傷，也不轉嫁傷害給主角
        if (switchManager != null && switchManager.currentState == GameControlState.Deployed)
        {
            return;
        }

        if (switchManager != null && switchManager.currentState == GameControlState.Recalled)
        {
            return;
        }

        if (partnerCollider != null && !partnerCollider.enabled)
        {
            return;
        }

        if (CheckParrySuccess(null, amount))
        {
            return;
        }

        if (playerController != null)
        {
            playerController.TakeDamageFromEnemy(amount, customStunDuration);
        }
        else
        {
            GameObject p = GameObject.FindWithTag("Player");
            PlayerController foundPlayer = p != null ? p.GetComponent<PlayerController>() : null;
            if (foundPlayer != null)
            {
                playerController = foundPlayer;
                foundPlayer.TakeDamageFromEnemy(amount, customStunDuration);
            }
        }

        StartCoroutine(TriggerInvincibilityFrame());
    }

    private IEnumerator TriggerInvincibilityFrame()
    {
        isInvincible = true;
        yield return new WaitForEndOfFrame();
        isInvincible = false;
    }

    #endregion

    #region 通用面向與顯示

    private void HandleFacing()
    {
        bool isRecalledMode = switchManager != null && switchManager.currentState == GameControlState.Recalled;
        if (isRecalledMode)
        {
            if (playerController != null)
            {
                SetFacingRight(playerController.LastMoveDirection >= 0);
            }
            else if (playerTransform != null)
            {
                SetFacingRight(playerTransform.localScale.x >= 0f);
            }
            return;
        }

        if (Camera.main == null) return;
        Vector3 mousePosition = Camera.main.ScreenToWorldPoint(Input.mousePosition);

        if (mousePosition.x > transform.position.x && !isFacingRight) SetFacingRight(true);
        else if (mousePosition.x < transform.position.x && isFacingRight) SetFacingRight(false);
    }

    private void SetFacingRight(bool faceRight)
    {
        if (isFacingRight == faceRight) return;
        isFacingRight = faceRight;
        Vector3 scale = transform.localScale;
        scale.x = Mathf.Abs(scale.x) * (isFacingRight ? 1f : -1f);
        transform.localScale = scale;
    }

    private void SetIndependentHitboxesEnabled(bool enabled)
    {
        if (partnerCollider != null && partnerCollider.enabled != enabled)
        {
            partnerCollider.enabled = enabled;
        }

        Collider2D[] childCols = GetComponentsInChildren<Collider2D>();
        foreach (var col in childCols)
        {
            if (col != partnerCollider && col.enabled != enabled)
            {
                col.enabled = enabled;
            }
        }
    }

    private void SetPartnerActive(bool active)
    {
        if (spriteRenderer != null && spriteRenderer.enabled != active)
        {
            spriteRenderer.enabled = active;
        }

        SpriteRenderer[] childSprites = GetComponentsInChildren<SpriteRenderer>();
        foreach (var sr in childSprites)
        {
            if (sr != spriteRenderer && sr.enabled != active)
            {
                sr.enabled = active;
            }
        }
    }

    #endregion

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, detectionRadius);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);

        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.8f);
        Gizmos.DrawWireSphere(transform.position, GetTerrainCheckRadius());

        if (groundCheck != null)
        {
            Gizmos.color = isDefenseGrounded ? Color.green : Color.blue;
            Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
        }
    }

    [ContextMenu("測試：用 CombatHitUtility 命中夥伴 (20傷/10削韌)")]
    private void TestSendHitToPartner()
    {
        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: 20f,
            poiseDamage: 10f,
            hitStunDuration: 0.2f,
            sourceType: DamageSourceType.EnemyAttack,
            attacker: null,
            hitDirection: Vector2.left,
            canBeParried: true
        );

        bool sent = CombatHitUtility.SendHit(gameObject, hitInfo);
        Debug.Log($"<color=yellow>[Test] SendHit 命中夥伴結果：{sent}，目前主角共用血量：{playerController?.CurrentHealth}</color>");
    }

    [ContextMenu("測試：觸發屠夫 5 顆追蹤屍塊（各 60 傷 / 冷卻 10s）")]
    private void TestTriggerButcherChunks()
    {
        bool ok = TryTriggerButcherChunks();
        Debug.Log($"<color=yellow>[Test] 觸發屠夫追蹤屍塊結果：{ok}，冷卻中：{IsButcherOnCooldown}</color>");
    }
}

/// <summary>
/// 06 屠夫追蹤屍塊元件：追蹤目標並在命中時造成單顆 60 傷
/// </summary>
public class HomingCorpseChunk : MonoBehaviour
{
    private Transform target;
    private Vector2 velocityDir;
    private float speed = 18f;
    private float turnSpeed = 540f;
    private float damage = 60f;
    private float poiseDamage = 15f;
    private GameObject owner;
    private LayerMask enemyLayer;
    private float lifeTimer = 4f;
    private bool hasHit = false;

    public void Initialize(Transform targetTransform, Vector2 initialDir, float chunkDamage, float chunkPoise, GameObject ownerObj, LayerMask targetLayer)
    {
        target = targetTransform;
        velocityDir = initialDir.sqrMagnitude > 0.001f ? initialDir.normalized : Vector2.right;
        damage = chunkDamage;
        poiseDamage = chunkPoise;
        owner = ownerObj;
        enemyLayer = targetLayer;
    }

    private void Update()
    {
        if (hasHit) return;

        lifeTimer -= Time.deltaTime;
        if (lifeTimer <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        if (target != null)
        {
            Vector2 desired = ((Vector2)target.position - (Vector2)transform.position).normalized;
            if (desired.sqrMagnitude > 0.001f)
            {
                float maxStep = turnSpeed * Mathf.Deg2Rad * Time.deltaTime;
                velocityDir = Vector3.RotateTowards(velocityDir, desired, maxStep, 0f).normalized;
            }

            if (Vector2.Distance(transform.position, target.position) <= 0.6f)
            {
                HitTarget(target.gameObject);
                return;
            }
        }

        transform.position += (Vector3)(velocityDir * speed * Time.deltaTime);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (hasHit || other == null) return;
        if (owner != null && (other.gameObject == owner || other.transform.IsChildOf(owner.transform))) return;
        if (other.CompareTag("Player")) return;

        bool isEnemy = enemyLayer.value != 0 && ((enemyLayer.value & (1 << other.gameObject.layer)) != 0);
        if (isEnemy || other.CompareTag("Enemy") || other.CompareTag("Boss") || other.GetComponentInParent<BossController>() != null)
        {
            HitTarget(other.gameObject);
        }
    }

    private void HitTarget(GameObject hitObj)
    {
        if (hasHit) return;
        hasHit = true;

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: damage,
            poiseDamage: poiseDamage,
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: owner,
            hitDirection: velocityDir,
            canBeParried: false
        );
        CombatHitUtility.SendHit(hitObj, hitInfo);
        Destroy(gameObject);
    }
}