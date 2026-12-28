using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Tether.Boss;
using Tether.Core;
using Tether.Player;
using UnityEngine;

public enum PartnerAIState
{
    FollowPlayer,   // 保底：跟隨主角
    ChaseTarget,    // 追蹤敵人/Boss
    AttackTarget    // 攻擊目標
}

public enum PursuitTriggerSource
{
    FinalComboHit,  // 普攻最後一發
    PursuitBullet,  // 追擊彈
    ParryCounter    // 格擋反擊
}

public class PartnerController : MonoBehaviour, IDamageable
{
    private const float PoiseDamageDivisor = 1.875f;

    private struct QueuedPursuitRequest
    {
        public Transform target;
        public PursuitTriggerSource source;

        public QueuedPursuitRequest(Transform target, PursuitTriggerSource source)
        {
            this.target = target;
            this.source = source;
        }
    }

    [Header("核心引用")]
    [SerializeField] private Transform playerTransform; // 主角位置
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerShooting playerShooting;
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private Transform bossTransform;    // 指定 Boss 位置

    [Header("06 當前套用追憶配置")]
    [SerializeField] private RemembranceConfig activeRemembrance;

    [Header("AI 索敵與仇恨設定 (04 規格)")]
    [SerializeField] private LayerMask enemyLayer;                // 敵人/Boss Layer
    [SerializeField] private LayerMask obstacleLayer;             // 牆壁/障礙物 Layer (檢測線段阻擋)
    [SerializeField] private float detectionRadius = 8f;         // 搜尋半徑 8 unit
    [Tooltip("水平距離在這之內就出手；砸下前會再對準 Blade Reach")]
    [SerializeField] private float attackRange = 2.6f;
    [Tooltip("比這還近就先拉開距離，否則會用握柄打人")]
    [SerializeField] private float attackMinRange = 1.2f;
    [Tooltip("可以攻擊的高度差")]
    [SerializeField] private float attackVerticalRange = 1.5f;
    [Tooltip("刀片落在身前多遠（由 attack、pursuit 動作量出）；諾拉會站在離目標這麼遠的位置揮刀")]
    [SerializeField] private float bladeReach = 2.2f;
    [Tooltip("舉刀期間對準距離的移動速度")]
    [SerializeField] private float windupAlignSpeed = 4f;
    [SerializeField] private float aiMoveSpeed = 5f;             // 追速 5 unit/s
    [SerializeField] private float baseAttackInterval = 1.3f;     // 獨立普攻基準間隔 1.3s（1=1.3s）
    [SerializeField] private float attackInterval = 1.3f;         // 實際普攻間隔（基準 * 倍率）
    [SerializeField] private float attackDamage = 15f;           // 普攻傷害值（或由追憶區間計算）
    [SerializeField] private float attackPoiseDamage = 10f;      // 保留相容欄位（實際以 傷害 / 1.875 計算）
    [SerializeField] private float maxUnreachableTime = 3f;      // 無法到達 3s 暫時排除
    [SerializeField] private float unreachableExcludeDuration = 3f;// 排除保底時長（若重新可到達會立即恢復）
    [SerializeField] private float deployAttackStartDelay = 0.5f; // 展開後攻擊延遲 0.5s
    [Tooltip("普攻從起手到砸中的秒數（對齊諾拉的 attack 動作）；普攻間隔短於 1 秒時會等比縮短")]
    [SerializeField] private float attackImpactDelay = 0.4f;
    [Tooltip("砸中後多久可以移動或接下一個動作")]
    [SerializeField] private float attackCommitAfterImpact = 0.21f;

    [Header("過載與不可被指定設定 (23 規格)")]
    [SerializeField] private bool isOvercharged = false;
    [SerializeField] private float overchargeSearchRadius = 16f;
    [SerializeField] private float highAirBagHeightThreshold = 2.5f;

    [Header("追擊衝刺設定 (04 規格：25 unit/s / 0.12s / 必中)")]
    [SerializeField] private float pursuitDashSpeed = 25f;        // 追擊衝刺速度 25 unit/s
    [SerializeField] private float pursuitDashDuration = 0.12f;   // 追擊衝刺時長 0.12s
    [SerializeField] private float pursuitDamageMultiplier = 0.75f;
    [SerializeField] private float pursuitPoiseMultiplier = 0.75f; // 保留相容欄位（實際以 傷害 / 1.875 計算）

    [Header("防禦模式移動設定 (7 unit/s / 空中各限 1 次跳躍)")]
    [SerializeField] private float defenseMoveSpeed = 7f;         // 防禦模式移動速度 7 unit/s（約 5 m/s，1 unit＝72 cm）
    [SerializeField] private float defenseJumpVelocity = 12f;       // 防禦模式一段跳初速
    [SerializeField] private float defenseDoubleJumpVelocity = 10.5f;// 防禦模式二段跳初速
    [SerializeField] private Transform groundCheck;
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private float groundCheckRadius = 0.2f;

    [Header("放出夥伴球與地形判定設定 (2.1 模式切換 / 05 機制破壞)")]
    [SerializeField] private float defaultBallFlySpeed = 25f;
    [SerializeField] private float defaultBallFlyDuration = 0.5f;
    [SerializeField] private float defaultExpandDelay = 0f;       // 展開延遲已移除（改由 deployAttackStartDelay 0.5s 控管）
    [Tooltip("地形判定半徑相對於本體的倍率（2.1 / 3.2 規格：0.5 倍）")]
    [SerializeField] private float terrainCheckRadiusMultiplier = 0.5f;

    [Header("06 屠夫：5 顆追蹤屍塊（各 60 傷 / 冷卻 10s）")]
    [SerializeField] private int butcherChunkCount = 5;           // 5 顆追蹤屍塊
    [SerializeField] private float butcherChunkDamage = 60f;      // 每顆 60 傷
    [SerializeField] private float butcherChunkPoiseDamage = 15f;
    [SerializeField] private float butcherCooldown = 10f;         // 內部冷卻 10s
    [SerializeField] private float butcherSpawnInterval = 0.12f;
    [SerializeField] private GameObject butcherChunkPrefab;       // 若指定 Prefab 會掛載 HomingCorpseChunk

    [Header("06 反叛者：格擋視窗（0.3s）與反擊追擊")]
    [SerializeField] private float rebelCounterDamage = 35f;
    [SerializeField] private float rebelCounterPoiseDamage = 20f; // 保留相容欄位（實際以 傷害 / 1.875 計算）
    [SerializeField] private float rebelCounterDashSpeed = 26f;   // 保留相容欄位（防禦模式格擋追擊不位移）
    [SerializeField] private float rebelCounterDashDuration = 0.15f;// 保留相容欄位（防禦模式格擋追擊不位移）

    private const string ButcherCooldownKey = "Partner_ButcherChunks";

    // 追憶動態數值區間
    private bool useRemembranceDamageRange = false;
    private int noraAttackMin = 76;
    private int noraAttackMax = 84;
    private int pursuitMin = 147;
    private int pursuitMax = 163;
    private float nextButcherReadyTime = -999f;
    private bool pursuitTriggeredInCurrentRecall = false;
    private bool recallParrySucceeded = false;
    private int lastButcherHitCount = 0;
    private Transform pendingRecallTarget = null;

    // AI 內部狀態控制
    private PartnerAIState currentState = PartnerAIState.FollowPlayer;
    private Transform currentTarget;
    private float targetUnreachableTimer = 0f;
    private float bestDistanceToCurrentTarget = Mathf.Infinity;
    private float nextAttackTime = 0f;
    private bool isRepositioning = false;      // 太近或在牆邊，正在換到揮刀的位置
    private const float RepositionTolerance = 0.15f;
    private const float ArenaMargin = 0.5f;    // 與 ArenaBounds 夾回場內時的半寬相同
    private const float StandHeight = 0.5f;    // 站立時物件中心離地高度（與佩妮洛普相同）
    private const float SettleSpeed = 14f;
    private readonly Dictionary<Transform, float> excludedTargets = new Dictionary<Transform, float>();

    // 追擊衝刺與排隊狀態
    private bool isPursuitDashing = false;
    private float pursuitDashTimer = 0f;
    private Vector2 pursuitDashDir = Vector2.right;
    private float pursuitDashSide = -1f;       // 追擊時站在目標的哪一側
    private Transform pursuitDashTarget;
    private PursuitTriggerSource activePursuitSource = PursuitTriggerSource.FinalComboHit;
    private readonly Queue<QueuedPursuitRequest> queuedPursuits = new Queue<QueuedPursuitRequest>();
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
    private Vector2 ballStopPoint;
    private float currentBallSpeed = 25f;
    private float ballFlyTimer = 0f;
    private Coroutine punchCoroutine;

    [Header("追隨與懸浮設定")]
    [SerializeField] private Vector3 followOffset = new Vector3(-1.5f, 1f, 0f); // 懸浮偏移量
    [SerializeField] private float followSpeed = 8f;      // 平滑追隨速度

    [Header("夥伴機體移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerMechGroundMove = new MovementData(7f, 70f, 90f, 140f);
    [SerializeField] private MovementData partnerMechAirMove = new MovementData(7f, 35f, 15f, 70f);

    [Header("夥伴 NPC 移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerNPCGroundMove = new MovementData(8f, 40f, 60f, 80f);
    [SerializeField] private MovementData partnerNPCAirMove = new MovementData(8f, 20f, 10f, 40f);

    [Header("收回移動設定")]
    [SerializeField] private float recallSpeed = 30f;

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
    public bool HasEquippedParryRemembrance => GetEffectiveRemembrance()?.recallEffect == RemembranceRecallEffectType.Parry;
    public bool IsRecallParryWindowActive => isParrying && parryTimer > 0f;
    public bool IsBallFlying => isBallFlying;
    public bool IsExpandingDeploy => isExpandingDeploy;
    public bool IsControllingPartner => isControllingPartner;
    public bool IsPursuitDashing => isPursuitDashing;
    /// <summary>追擊揮刀的方向：1 往右、-1 往左。退後拉開距離時也一樣面向目標。</summary>
    public float PursuitFacing => -pursuitDashSide;
    public bool IsOvercharged => isOvercharged;
    public bool IsRecalledOrRecalling => isMarkedRecalled || isRecalling || (switchManager != null && switchManager.currentState == GameControlState.Recalled);

    /// <summary>普攻起手（參數為動作播放速度）／砸中／格擋反擊，供角色外觀使用。</summary>
    public event Action<float> OnAttackStarted;
    public event Action OnAttackImpact;
    public event Action OnParryCounter;
    /// <summary>普攻從舉刀到砸中的秒數（原速）。</summary>
    public float AttackImpactDelay => attackImpactDelay;
    public Vector2 Velocity => rb != null ? rb.linearVelocity : Vector2.zero;

    public bool IsAttackMode => !IsRecalledOrRecalling &&
        (isAttacking || isPursuitDashing || currentState == PartnerAIState.AttackTarget || currentState == PartnerAIState.ChaseTarget);

    public RemembranceConfig ActiveRemembrance => activeRemembrance;
    public PartnerAIState CurrentAIState => currentState;
    public Transform CurrentTarget => currentTarget;
    public string CurrentTargetName => currentTarget != null ? currentTarget.name : "None";
    public float TargetUnreachableTimer => targetUnreachableTimer;
    public float MaxUnreachableTime => maxUnreachableTime;
    public int ExcludedTargetCount => excludedTargets.Count;
    public string GetAISummary()
    {
        string targetLabel = currentTarget != null ? currentTarget.name : "None";
        string excludedLabel = excludedTargets.Count > 0 ? $" | 排除中:{excludedTargets.Count}" : string.Empty;
        return $"目標：{targetLabel} | 狀態：{currentState} | 無法到達計時：{targetUnreachableTimer:F2}s / {maxUnreachableTime:F2}s{excludedLabel}";
    }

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

    private PlayerShooting ResolvePlayerShooting()
    {
        if (playerShooting != null) return playerShooting;

        if (playerController != null)
        {
            playerShooting = playerController.GetComponent<PlayerShooting>();
            if (playerShooting != null) return playerShooting;
        }

        if (playerTransform != null)
        {
            playerShooting = playerTransform.GetComponent<PlayerShooting>();
            if (playerShooting != null) return playerShooting;
        }

        playerShooting = FindAnyObjectByType<PlayerShooting>();
        return playerShooting;
    }

    private float ApplyMarkBonusToDamage(GameObject target, float baseDamage)
    {
        if (target == null) return baseDamage;
        PlayerShooting shooting = ResolvePlayerShooting();
        if (shooting == null) return baseDamage;

        float bonus = shooting.GetMarkDamageBonus(target, DamageSourceType.PartnerAttack, isContinuousDamage: false);
        return baseDamage + bonus;
    }

    public void SetOvercharged(bool overcharged)
    {
        isOvercharged = overcharged;
        if (isOvercharged && !IsRecalledOrRecalling)
        {
            Transform nearest = FindNearestEnemyForOvercharge();
            if (nearest != null)
            {
                SetCurrentTarget(nearest);
                if (isBallFlying || isExpandingDeploy)
                {
                    StartOverchargeBallFlightToTarget(nearest);
                }
            }
        }
    }

    public bool IsHookBlockedByPartner(GameObject hookTarget = null)
    {
        if (hookTarget != null && hookTarget != gameObject && !hookTarget.transform.IsChildOf(transform))
        {
            return false;
        }
        return IsAttackMode;
    }

    public static bool IsHalfAirBoss(BossController boss)
    {
        if (boss == null) return false;

        if (boss.IsHalfAir)
        {
            return true;
        }

        DestructibleProp propComp = boss.GetComponent<DestructibleProp>() ?? boss.GetComponentInChildren<DestructibleProp>();
        if (propComp != null && propComp.PlacementMode == DestructibleProp.PropPlacementMode.HighAir)
        {
            return true;
        }

        return false;
    }

    public static bool IsHighAirBag(OC_Bag bag, float heightThreshold = 2.5f)
    {
        if (bag == null) return false;

        DestructibleProp propComp = bag.GetComponent<DestructibleProp>() ?? bag.GetComponentInParent<DestructibleProp>();
        if (propComp != null && propComp.PlacementMode == DestructibleProp.PropPlacementMode.HighAir)
        {
            return true;
        }

        return bag.transform.position.y >= heightThreshold;
    }

    /// <summary>
    /// 諾拉索敵、追擊與鎖定用：半空中的 Boss 或高空屍袋不可被諾拉鎖定／追擊
    /// </summary>
    public static bool IsUntargetableCandidate(GameObject obj, float highAirThreshold = 2.5f)
    {
        if (obj == null) return true;

        BossController boss = obj.GetComponent<BossController>() ?? obj.GetComponentInParent<BossController>();
        if (boss != null && (!boss.IsAlive || !boss.IsAttackableByPlayerAndPartner || IsHalfAirBoss(boss)))
        {
            return true;
        }

        OC_Bag bag = obj.GetComponent<OC_Bag>() ?? obj.GetComponentInParent<OC_Bag>();
        if (bag != null && IsHighAirBag(bag, highAirThreshold))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 佩妮洛普子彈等投射物命中判定：半空老卡爾仍可被子彈擊中（除非 Boss 已死亡、無敵或不可被攻擊）
    /// </summary>
    public static bool CanProjectileHitTarget(GameObject obj)
    {
        if (obj == null) return false;

        BossController boss = obj.GetComponent<BossController>() ?? obj.GetComponentInParent<BossController>();
        if (boss != null)
        {
            return boss.IsAlive && !boss.IsInvulnerable && boss.IsAttackableByPlayerAndPartner;
        }

        return true;
    }

    private Transform FindNearestEnemyForOvercharge()
    {
        float searchRadius = Mathf.Max(detectionRadius, overchargeSearchRadius);
        Collider2D[] hits = enemyLayer.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, searchRadius, enemyLayer)
            : FindObjectsByType<Collider2D>();

        Transform nearest = null;
        float minDist = Mathf.Infinity;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null) continue;
            if (!IsEnemyOrBossCandidate(col.gameObject)) continue;
            if (!IsValidPursuitTargetTransform(col.transform)) continue;

            float d = Vector2.Distance(transform.position, col.transform.position);
            if (d < minDist)
            {
                minDist = d;
                nearest = col.transform;
            }
        }

        if (nearest == null)
        {
            MinionController[] minions = FindObjectsByType<MinionController>();
            for (int i = 0; i < minions.Length; i++)
            {
                MinionController m = minions[i];
                if (m == null || !m.IsAlive || IsUntargetableCandidate(m.gameObject, highAirBagHeightThreshold)) continue;
                float d = Vector2.Distance(transform.position, m.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    nearest = m.transform;
                }
            }
        }

        if (nearest == null && IsValidPursuitTargetTransform(bossTransform))
        {
            nearest = bossTransform;
        }

        return nearest;
    }

    private void StartOverchargeBallFlightToTarget(Transform target)
    {
        if (target == null) return;
        Vector2 dir = (Vector2)target.position - (Vector2)transform.position;
        if (dir.sqrMagnitude <= 0.0001f) return;

        isExpandingDeploy = false;
        isBallFlying = true;
        ballStopPoint = target.position;
        ballFlyDirection = dir.normalized;
        currentBallSpeed = defaultBallFlySpeed;
        ballFlyTimer = Mathf.Max(defaultBallFlyDuration, dir.magnitude / Mathf.Max(1f, currentBallSpeed));

        if (rb != null)
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = ballFlyDirection * currentBallSpeed;
        }
    }

    private RemembranceConfig GetEffectiveRemembrance()
    {
        RemembranceConfig loadoutRem = playerController != null
            ? playerController.ActiveLoadout?.GetEquippedRemembrance()
            : null;

        if (loadoutRem != null)
        {
            return loadoutRem;
        }

        return activeRemembrance;
    }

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
                if (playerShooting == null) playerShooting = p.GetComponent<PlayerShooting>();
            }
        }
        else
        {
            if (playerController == null) playerController = playerTransform.GetComponent<PlayerController>();
            if (playerShooting == null) playerShooting = playerTransform.GetComponent<PlayerShooting>();
        }

        if (playerShooting == null)
        {
            playerShooting = FindAnyObjectByType<PlayerShooting>();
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
        }
    }

    private void OnDisable()
    {
        if (switchManager != null)
        {
            switchManager.OnPartnerRecalled -= HandlePartnerRecalledEvent;
        }
    }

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

    public void ResetRecallEffectCooldown()
    {
        nextButcherReadyTime = -999f;
        CooldownManager.Instance?.StartCooldown(ButcherCooldownKey, 0f);
    }

    private float CalculatePoiseFromDamage(float finalDamage)
    {
        return PoiseRatioSettings.CalculatePoise(finalDamage);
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

    public void PrepareRecallTarget(Transform target)
    {
        pendingRecallTarget = target;
    }

    private void HandlePartnerRecalledEvent()
    {
        pursuitTriggeredInCurrentRecall = false;
        recallParrySucceeded = false;
        lastButcherHitCount = 0;
        isParrying = false;
        parryTimer = 0f;

        Transform recallTarget = pendingRecallTarget != null ? pendingRecallTarget : currentTarget;
        pendingRecallTarget = null;

        RemembranceConfig rem = GetEffectiveRemembrance();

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
                float windowSec = rem.parryWindow > 0f ? rem.parryWindow : parryWindowDuration;
                if (windowSec <= 0f)
                {
                    windowSec = 0.3f;
                }
                isParrying = true;
                parryTimer = windowSec;
                effectTriggered = true;
                break;

            case RemembranceRecallEffectType.None:
            default:
                break;
        }

        string remId = !string.IsNullOrWhiteSpace(rem.remembranceId) ? rem.remembranceId : rem.name;
        string targetName = recallTarget != null ? recallTarget.name : "None";
        string detail = $"RemembranceId={remId},Effect={rem.recallEffect},Triggered={effectTriggered},OnCooldown={wasOnCooldown},ParryWindow={parryTimer:F2}s,ParrySuccess={recallParrySucceeded},ChunkHits={lastButcherHitCount},RecallTarget={targetName}";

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
        return TryTriggerButcherChunksOnRecall(currentTarget, GetEffectiveRemembrance());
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
            float rem = CooldownManager.Instance != null
                ? Mathf.Max(0f, CooldownManager.Instance.GetRemainingCooldown(ButcherCooldownKey))
                : 0f;
            Debug.Log($"<color=yellow>[Butcher] 追蹤屍塊冷卻中（剩餘 {rem:F1}s），收回照常執行但不發射屍塊</color>");
            return false;
        }

        if (cd > 0f)
        {
            CooldownManager.Instance?.StartCooldown(ButcherCooldownKey, cd);
        }

        if (butcherCoroutine != null)
        {
            StopCoroutine(butcherCoroutine);
        }
        butcherCoroutine = StartCoroutine(SpawnButcherChunksRoutine(targetBeforeRecall, count, dmg, cd));

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ButcherChunks",
            $"Count={count},DamageEach={dmg},PoiseEach={CalculatePoiseFromDamage(dmg):F2},Cooldown={cd}"
        );

        return true;
    }

    private Transform ResolveChunkTarget(Transform targetBeforeRecall)
    {
        if (targetBeforeRecall != null && IsValidPursuitTargetTransform(targetBeforeRecall))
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
            if (!IsValidPursuitTargetTransform(col.transform)) continue;

            float d = Vector2.Distance(transform.position, col.transform.position);
            if (d < minDist)
            {
                minDist = d;
                nearest = col.transform;
            }
        }

        return nearest != null && IsValidPursuitTargetTransform(nearest)
            ? nearest
            : (IsValidPursuitTargetTransform(bossTransform) ? bossTransform : null);
    }

    private IEnumerator SpawnButcherChunksRoutine(Transform targetBeforeRecall, int count, float dmg, float cd)
    {
        int total = Mathf.Max(1, count);
        float poiseDmg = CalculatePoiseFromDamage(dmg);
        int hitCount = 0;
        int spawnedCount = 0;
        lastButcherHitCount = 0;
        var activeChunks = new List<HomingCorpseChunk>(total);

        for (int i = 0; i < total; i++)
        {
            Transform activeTarget = ResolveChunkTarget(targetBeforeRecall);
            Vector2 spreadDir = Quaternion.Euler(0f, 0f, (i - (total - 1) * 0.5f) * 18f) * (isFacingRight ? Vector2.right : Vector2.left);
            Vector3 spawnPos = transform.position + (Vector3)(spreadDir * 0.6f);

            GameObject chunkObj;
            if (butcherChunkPrefab != null)
            {
                chunkObj = Instantiate(butcherChunkPrefab, spawnPos, Quaternion.identity);
            }
            else
            {
                chunkObj = new GameObject($"HomingCorpseChunk_{i + 1}");
                chunkObj.transform.position = spawnPos;
                CircleCollider2D col = chunkObj.AddComponent<CircleCollider2D>();
                col.isTrigger = true;
                col.radius = 0.25f;
            }

            HomingCorpseChunk chunk = chunkObj.GetComponent<HomingCorpseChunk>();
            if (chunk == null)
            {
                chunk = chunkObj.AddComponent<HomingCorpseChunk>();
            }

            chunk.Initialize(
                activeTarget,
                spreadDir,
                dmg,
                poiseDmg,
                gameObject,
                enemyLayer,
                () =>
                {
                    hitCount++;
                    lastButcherHitCount = hitCount;
                }
            );

            activeChunks.Add(chunk);
            spawnedCount++;

            if (butcherSpawnInterval > 0f && i < total - 1)
            {
                yield return new WaitForSeconds(butcherSpawnInterval);
            }
        }

        while (activeChunks.Count > 0)
        {
            for (int i = activeChunks.Count - 1; i >= 0; i--)
            {
                if (activeChunks[i] == null || activeChunks[i].IsFinished)
                {
                    activeChunks.RemoveAt(i);
                }
            }
            if (activeChunks.Count > 0)
            {
                yield return null;
            }
        }

        lastButcherHitCount = hitCount;
        string summary = $"Spawned={spawnedCount},HitCount={hitCount},ChunkHits={hitCount},Total={total},DamageEach={dmg:F1},PoiseEach={poiseDmg:F2},Cooldown={cd:F1}s";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ButcherChunksResult",
            summary
        );
        Debug.Log($"<color=cyan>[06_Partner][ButcherChunksResult] {summary}</color>");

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

        ballStopPoint = aimTarget;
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

        nextAttackTime = Mathf.Max(nextAttackTime, Time.time + Mathf.Max(0f, deployAttackStartDelay));

        SetIndependentHitboxesEnabled(true);
        ConsumeQueuedPursuitIfReady();
    }

    /// <summary>放出時的目標（2.1／4.1）：搜尋半徑內最近的敵人，不分種類，與滑鼠無關；沒有就不飛出。</summary>
    private bool TryGetDeployAimTarget(out Vector3 targetPos)
    {
        targetPos = transform.position;

        if (isOvercharged)
        {
            Transform nearestOverchargeTarget = FindNearestEnemyForOvercharge();
            if (nearestOverchargeTarget != null)
            {
                SetCurrentTarget(nearestOverchargeTarget);
                targetPos = nearestOverchargeTarget.position;
                return true;
            }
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
        if (!IsEnemyOrBossCandidate(candidate.gameObject)) return false;
        if (IsTargetExcluded(candidate)) return false;

        float dist = Vector2.Distance(transform.position, candidate.position);
        float maxRadius = isOvercharged ? Mathf.Max(detectionRadius, overchargeSearchRadius) : detectionRadius;
        if (dist > maxRadius) return false;

        bool blocked = Physics2D.Linecast(transform.position, candidate.position, obstacleLayer);
        return !blocked;
    }

    private bool IsTargetStillValidForCurrentLock(Transform target)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return false;
        if (!IsEnemyOrBossCandidate(target.gameObject)) return false;
        if (IsTargetExcluded(target)) return false;

        float dist = Vector2.Distance(transform.position, target.position);
        float maxRadius = isOvercharged ? Mathf.Max(detectionRadius, overchargeSearchRadius) : detectionRadius;
        if (dist > maxRadius) return false;

        return true;
    }

    private Transform FindBestTargetInRangeAndLineOfSight()
    {
        Transform bestTarget = null;
        float closestDistance = Mathf.Infinity;
        float searchRadius = isOvercharged ? Mathf.Max(detectionRadius, overchargeSearchRadius) : detectionRadius;

        Collider2D[] candidates = enemyLayer.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, searchRadius, enemyLayer)
            : Physics2D.OverlapCircleAll(transform.position, searchRadius);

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
        isMarkedRecalled = true;
        isBallFlying = false;
        isExpandingDeploy = false;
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

        if (isPursuitDashing && IsValidPursuitTargetTransform(pursuitDashTarget))
        {
            ApplyPursuitGuaranteedHit(pursuitDashTarget);
        }

        while (queuedPursuits.Count > 0)
        {
            QueuedPursuitRequest queued = queuedPursuits.Dequeue();
            if (IsValidPursuitTargetTransform(queued.target))
            {
                ApplyPursuitGuaranteedHit(queued.target);
            }
        }

        isPursuitDashing = false;
        pursuitDashTimer = 0f;
        pursuitDashTarget = null;
        queuedPursuits.Clear();

        isAttacking = false;
        targetUnreachableTimer = 0f;
        bestDistanceToCurrentTarget = Mathf.Infinity;
        currentTarget = null;
        currentState = PartnerAIState.FollowPlayer;

        if (punchCoroutine != null)
        {
            StopCoroutine(punchCoroutine);
            punchCoroutine = null;
        }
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

    public bool TryTriggerRecallParryCounterOnce(GameObject attacker)
    {
        if (!HasEquippedParryRemembrance || !IsRecallParryWindowActive)
        {
            return false;
        }

        if (pursuitTriggeredInCurrentRecall)
        {
            return false;
        }

        pursuitTriggeredInCurrentRecall = true;
        recallParrySucceeded = true;
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Parry);

        string attackerName = attacker != null ? attacker.name : "None";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ParryAndRebelCounter",
            $"Window={parryWindowDuration:F2}s,Attacker={attackerName},SinglePerRecall=True,ParrySuccess=True"
        );

        TriggerRebelCounterPursuit(attacker);
        return true;
    }

    public void TriggerRebelCounterPursuit(GameObject attacker = null)
    {
        Transform counterTarget = attacker != null ? attacker.transform : FindNearestEnemyOrBossForCounter();
        if (counterTarget == null || !IsValidPursuitTargetTransform(counterTarget))
        {
            return;
        }

        ApplyDefenseParryCounterPursuit(counterTarget);
    }

    private Transform FindNearestEnemyOrBossForCounter()
    {
        Transform nearest = null;
        float minDist = Mathf.Infinity;

        Collider2D[] hits = enemyLayer.value != 0
            ? Physics2D.OverlapCircleAll(transform.position, detectionRadius * 2f, enemyLayer)
            : FindObjectsByType<Collider2D>();

        foreach (var col in hits)
        {
            if (col == null || !IsEnemyOrBossCandidate(col.gameObject)) continue;
            if (!IsValidPursuitTargetTransform(col.transform)) continue;

            float d = Vector2.Distance(transform.position, col.transform.position);
            if (d < minDist)
            {
                minDist = d;
                nearest = col.transform;
            }
        }

        if (nearest == null && IsValidPursuitTargetTransform(bossTransform))
        {
            nearest = bossTransform;
        }

        return nearest;
    }

    private void ApplyDefenseParryCounterPursuit(Transform target)
    {
        if (!IsValidPursuitTargetTransform(target))
        {
            return;
        }

        Vector2 hitDir = ((Vector2)target.position - (Vector2)transform.position).normalized;
        if (hitDir.sqrMagnitude < 0.0001f)
        {
            hitDir = isFacingRight ? Vector2.right : Vector2.left;
        }

        float baseCounterDamage = useRemembranceDamageRange ? RollPursuitDamage() : rebelCounterDamage;
        float counterDamage = ApplyMarkBonusToDamage(target.gameObject, baseCounterDamage);
        CombatHitInfo counterHit = new CombatHitInfo(
            damage: counterDamage,
            poiseDamage: CalculatePoiseFromDamage(counterDamage),
            hitStunDuration: 0.2f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: hitDir,
            canBeParried: false,
            attackId: "NORA_COUNTER"
        );

        CombatHitUtility.SendHit(target.gameObject, counterHit);
        OnParryCounter?.Invoke();
    }

    #endregion

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (isParrying)
        {
            parryTimer -= Time.deltaTime;
            if (parryTimer <= 0f)
            {
                parryTimer = 0f;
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
                if (isOvercharged)
                {
                    Transform nearest = FindNearestEnemyForOvercharge();
                    if (nearest != null)
                    {
                        Vector2 dir = (Vector2)nearest.position - (Vector2)transform.position;
                        if (dir.sqrMagnitude > 0.0001f)
                        {
                            ballStopPoint = nearest.position;
                            ballFlyDirection = dir.normalized;
                        }
                    }
                }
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
            if (isAttacking || currentState != PartnerAIState.FollowPlayer) SettleToGround();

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
                PrepareRecallTarget(currentTarget);
                StartRecalling();
            }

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
            Transform candidate = pair.Key;
            float expireTime = pair.Value;

            if (candidate == null || !candidate.gameObject.activeInHierarchy || Time.time >= expireTime || IsUntargetableCandidate(candidate.gameObject, highAirBagHeightThreshold))
            {
                expiredExcludeKeys.Add(candidate);
                continue;
            }

            bool inRange = Vector2.Distance(transform.position, candidate.position) <= detectionRadius;
            bool hasLineOfSight = !Physics2D.Linecast(transform.position, candidate.position, obstacleLayer);
            if (inRange && hasLineOfSight)
            {
                expiredExcludeKeys.Add(candidate);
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
            if (Time.time >= expireTime)
            {
                excludedTargets.Remove(target);
                return false;
            }

            bool inRange = Vector2.Distance(transform.position, target.position) <= detectionRadius;
            bool hasLineOfSight = !Physics2D.Linecast(transform.position, target.position, obstacleLayer);
            if (inRange && hasLineOfSight)
            {
                excludedTargets.Remove(target);
                return false;
            }

            return true;
        }
        return false;
    }

    private void ExcludeTargetTemporarily(Transform target)
    {
        if (target == null) return;
        float duration = Mathf.Max(0.1f, unreachableExcludeDuration);
        excludedTargets[target] = Time.time + duration;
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

        // 飛到目標就停住，不穿過去繼續往前衝；停住期間仍算夥伴球（弱點判定有效），飛行時間到才展開
        float remaining = Vector2.Dot(ballStopPoint - (Vector2)transform.position, ballFlyDirection);
        float stepTime = Mathf.Max(Time.deltaTime, Time.fixedDeltaTime);
        float speed = remaining > 0.02f ? Mathf.Min(currentBallSpeed, remaining / stepTime) : 0f;

        if (rb != null)
        {
            rb.linearVelocity = ballFlyDirection * speed;
        }
        else
        {
            transform.position += (Vector3)(ballFlyDirection * speed * Time.deltaTime);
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

    #region AI 索敵與不可達排除 (4.1 規格)

    private void SearchAndSelectTarget()
    {
        if (isOvercharged)
        {
            Transform nearestOvercharge = FindNearestEnemyForOvercharge();
            if (nearestOvercharge != null)
            {
                SetCurrentTarget(nearestOvercharge);
                currentState = ResolveCombatState(currentTarget);
                return;
            }
        }

        if (IsTargetStillValidForCurrentLock(currentTarget))
        {
            currentState = ResolveCombatState(currentTarget);
            return;
        }

        Transform nextTarget = FindBestTargetInRangeAndLineOfSight();
        if (nextTarget != null)
        {
            SetCurrentTarget(nextTarget);
        }
        else
        {
            currentTarget = null;
            targetUnreachableTimer = 0f;
            bestDistanceToCurrentTarget = Mathf.Infinity;
            currentState = PartnerAIState.FollowPlayer;
        }
    }

    private bool IsEnemyOrBossCandidate(GameObject obj)
    {
        if (obj == null) return false;
        if (IsUntargetableCandidate(obj, highAirBagHeightThreshold)) return false;

        if (obj.CompareTag("Enemy") || obj.CompareTag("Boss")) return true;
        return obj.GetComponentInParent<BossController>() != null || obj.GetComponentInParent<MinionController>() != null;
    }

    private bool IsValidPursuitTargetTransform(Transform target)
    {
        if (target == null || !target.gameObject.activeInHierarchy)
        {
            return false;
        }

        if (IsUntargetableCandidate(target.gameObject, highAirBagHeightThreshold))
        {
            return false;
        }

        BossController boss = target.GetComponent<BossController>() ?? target.GetComponentInParent<BossController>();
        if (boss != null && (!boss.IsAlive || !boss.IsAttackableByPlayerAndPartner || boss.CurrentHealth <= 0f))
        {
            return false;
        }

        MinionController minion = target.GetComponent<MinionController>() ?? target.GetComponentInParent<MinionController>();
        if (minion != null && !minion.IsAlive)
        {
            return false;
        }

        HealthSystem targetHp = target.GetComponent<HealthSystem>() ?? target.GetComponentInParent<HealthSystem>();
        if (targetHp != null && targetHp.IsDead)
        {
            return false;
        }

        return true;
    }

    private void SetCurrentTarget(Transform target)
    {
        Transform previousTarget = currentTarget;
        bool targetChanged = previousTarget != target;

        if (targetChanged)
        {
            currentTarget = target;
            isRepositioning = false;
            targetUnreachableTimer = 0f;
            bestDistanceToCurrentTarget = currentTarget != null
                ? Vector2.Distance(transform.position, currentTarget.position)
                : Mathf.Infinity;
        }

        if (currentTarget == null)
        {
            currentState = PartnerAIState.FollowPlayer;
            if (targetChanged)
            {
                string fromName = previousTarget != null ? previousTarget.name : "None";
                DevToolsGMAndCsvLogger.Instance?.LogEvent(
                    "04_Partner",
                    "TargetSwitched",
                    $"From={fromName},To=None,State={currentState}"
                );
                Debug.Log($"<color=yellow>[04_Partner][TargetSwitched] From={fromName}, To=None, State={currentState}</color>");
            }
            return;
        }

        float dist = Vector2.Distance(transform.position, currentTarget.position);
        currentState = ResolveCombatState(currentTarget);

        if (targetChanged)
        {
            string fromName = previousTarget != null ? previousTarget.name : "None";
            string detail = $"From={fromName},To={currentTarget.name},Dist={dist:F2},State={currentState}";
            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "04_Partner",
                "TargetSwitched",
                detail
            );
            Debug.Log($"<color=yellow>[04_Partner][TargetSwitched] {detail}</color>");
        }
    }

    #endregion

    #region AI 追速、獨立普攻與追擊衝刺 (4.2 / 4.3 削韌與格擋追擊)

    /// <summary>
    /// 諾拉是 Kinematic，不受重力影響；從空中放出或追擊後會停在半空追敵、揮刀。
    /// 追敵與攻擊時讓她落到地面（跟隨時的高度由 FollowPlayer 控制）。
    /// </summary>
    private void SettleToGround()
    {
        LayerMask mask = groundLayer.value != 0 ? groundLayer : (playerController != null ? playerController.GroundLayer : groundLayer);
        if (mask.value == 0) return;

        Vector3 pos = transform.position;
        RaycastHit2D hit = Physics2D.Raycast(new Vector2(pos.x, pos.y + 2f), Vector2.down, 30f, mask);
        if (hit.collider == null) return;

        float standY = hit.point.y + StandHeight;
        if (Mathf.Abs(pos.y - standY) < 0.005f) return;
        pos.y = Mathf.MoveTowards(pos.y, standY, SettleSpeed * Time.deltaTime);
        transform.position = pos;
    }

    private float SideOfTarget(Transform target) =>
        BladeSpacing.SideOf(transform.position.x, target.position.x, isFacingRight);

    /// <summary>接下來要站的一側（目前這側靠牆時會換邊）。</summary>
    private float ChooseSide(Transform target) =>
        BladeSpacing.ChooseSide(target.position.x, SideOfTarget(target), bladeReach, ArenaBounds.LeftX + ArenaMargin, ArenaBounds.RightX - ArenaMargin);

    private float StandXFor(Transform target, float side) =>
        BladeSpacing.StandX(target.position.x, side, bladeReach, ArenaBounds.LeftX + ArenaMargin, ArenaBounds.RightX - ArenaMargin);

    /// <summary>站在刀片打得到的位置才攻擊；太近、或這一側靠牆站不下時，先移動到位。</summary>
    private PartnerAIState ResolveCombatState(Transform target)
    {
        float side = ChooseSide(target);
        float standX = StandXFor(target, side);
        float distanceX = Mathf.Abs(target.position.x - transform.position.x);
        bool wrongSide = side != SideOfTarget(target);

        if (distanceX < attackMinRange || wrongSide) isRepositioning = true;
        // 開始拉開距離後要真的站到位，不然目標一直靠近時會來回抖動
        else if (Mathf.Abs(standX - transform.position.x) <= RepositionTolerance || distanceX > bladeReach) isRepositioning = false;

        bool inRange = !isRepositioning && distanceX <= attackRange
            && Mathf.Abs(target.position.y - transform.position.y) <= attackVerticalRange;
        return inRange ? PartnerAIState.AttackTarget : PartnerAIState.ChaseTarget;
    }

    private void HandleChaseTargetAI()
    {
        if (isAttacking || currentTarget == null) return;

        float currentDist = Vector2.Distance(transform.position, currentTarget.position);
        float verticalDelta = Mathf.Abs(currentTarget.position.y - transform.position.y);
        bool hasLineOfSight = !Physics2D.Linecast(transform.position, currentTarget.position, obstacleLayer);

        float standX = StandXFor(currentTarget, ChooseSide(currentTarget));
        if (rb != null)
        {
            float velocityX = BladeSpacing.VelocityTo(transform.position.x, standX, aiMoveSpeed, Time.fixedDeltaTime);
            rb.linearVelocity = new Vector2(velocityX, rb.linearVelocity.y);
        }
        else
        {
            transform.position = Vector3.MoveTowards(
                transform.position,
                new Vector3(standX, transform.position.y, transform.position.z),
                aiMoveSpeed * Time.deltaTime
            );
        }

        if (isRepositioning) return;   // 正在拉開距離，不算「無法到達」

        if (currentDist < bestDistanceToCurrentTarget - 0.1f)
        {
            bestDistanceToCurrentTarget = currentDist;
            targetUnreachableTimer = Mathf.Max(0f, targetUnreachableTimer - Time.deltaTime * 2f);
            return;
        }

        // 04-01：沒有視線，或目標在較高平台／高台且距離未明顯縮短時，持續累計無法到達時間
        bool isUnreachableCandidate = !hasLineOfSight || verticalDelta > Mathf.Max(0.75f, attackVerticalRange * 0.6f);
        if (isUnreachableCandidate)
        {
            targetUnreachableTimer += Time.deltaTime;
            if (targetUnreachableTimer >= maxUnreachableTime)
            {
                Transform excluded = currentTarget;
                currentTarget = null;
                targetUnreachableTimer = 0f;
                bestDistanceToCurrentTarget = Mathf.Infinity;
                currentState = PartnerAIState.FollowPlayer;
                ExcludeTargetTemporarily(excluded);
                SearchAndSelectTarget();
            }
        }
    }

    private void HandleAttackTargetAI()
    {
        if (rb != null) rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        targetUnreachableTimer = 0f;
        if (currentTarget != null)
        {
            bestDistanceToCurrentTarget = Vector2.Distance(transform.position, currentTarget.position);
        }

        if (currentTarget == null || ResolveCombatState(currentTarget) != PartnerAIState.AttackTarget)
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

        // 有綁骨外觀時由動作表現，砸中那一刻才扣血；沒有外觀時維持原本的位移表現
        if (OnAttackStarted != null)
        {
            if (punchCoroutine != null) StopCoroutine(punchCoroutine);
            punchCoroutine = StartCoroutine(HeavyAttackRoutine(currentTarget, attackDir));
            return;
        }

        StartPunchAnimation(attackDir * 0.6f, 0.15f);
        ApplyDirectAttackDamage(currentTarget, attackDir);
    }

    private IEnumerator HeavyAttackRoutine(Transform target, Vector3 attackDir)
    {
        isAttacking = true;
        if (rb != null) rb.linearVelocity = Vector2.zero;

        float speed = attackInterval > 0.01f ? Mathf.Max(1f, 1f / attackInterval) : 1f;
        OnAttackStarted?.Invoke(speed);

        // 舉刀期間跟著目標微調距離，砸下時刀片才會剛好落在目標身上
        float impactTime = attackImpactDelay / speed;
        float side = target != null ? SideOfTarget(target) : 1f;
        for (float elapsed = 0f; elapsed < impactTime; elapsed += Time.deltaTime)
        {
            if (rb != null && !IsRecalledOrRecalling)
            {
                float velocityX = IsValidPursuitTargetTransform(target)
                    ? BladeSpacing.VelocityTo(transform.position.x, StandXFor(target, side), windupAlignSpeed * speed, Time.fixedDeltaTime)
                    : 0f;
                rb.linearVelocity = new Vector2(velocityX, 0f);
            }
            yield return null;
        }
        if (rb != null && !IsRecalledOrRecalling) rb.linearVelocity = Vector2.zero;

        if (!IsRecalledOrRecalling)
        {
            if (IsValidPursuitTargetTransform(target)) ApplyDirectAttackDamage(target, attackDir);
            OnAttackImpact?.Invoke();
            yield return new WaitForSeconds(attackCommitAfterImpact / speed);
        }

        isAttacking = false;
        punchCoroutine = null;
    }

    private void ApplyDirectAttackDamage(Transform target, Vector3 attackDir)
    {
        float rawDamage = RollNoraAttackDamage();
        float finalDamage = ApplyMarkBonusToDamage(target.gameObject, rawDamage);
        float finalPoise = CalculatePoiseFromDamage(finalDamage);
        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: finalDamage,
            poiseDamage: finalPoise,
            hitStunDuration: 0.2f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: attackDir,
            canBeParried: false,
            attackId: "NORA_SLAM"
        );

        string detail = $"Target={target.name},Damage={finalDamage:F1},Poise={finalPoise:F2},Interval={attackInterval:F2}s";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "04_Partner",
            "BasicAttack",
            detail
        );
        Debug.Log($"<color=cyan>[04_Partner][BasicAttack] {detail}</color>");

        CombatHitUtility.SendHit(target.gameObject, hitInfo);
    }

    public void TriggerCoopAttack(GameObject hitTarget, PursuitTriggerSource source)
    {
        if (hitTarget == null || !IsValidPursuitTargetTransform(hitTarget.transform))
            return;

        BossController hitBoss = hitTarget.GetComponent<BossController>() ?? hitTarget.GetComponentInParent<BossController>();
        if (hitBoss != null && (!hitBoss.IsAttackableByPlayerAndPartner || IsHalfAirBoss(hitBoss)))
        {
            Debug.Log($"<color=yellow>[B1-06] 目標 {hitBoss.name} 處於不可攻擊或半空狀態，取消追擊觸發（Source={source}）</color>");
            return;
        }

        if (source == PursuitTriggerSource.ParryCounter || IsRecalledOrRecalling)
        {
            string counterDetail = $"Target={hitTarget.name},Source={source},Mode=DirectCounterNoDash";
            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "04_Partner",
                "PursuitTriggered",
                counterDetail
            );
            Debug.Log($"<color=magenta>[04_Partner][PursuitTriggered] {counterDetail}</color>");
            ApplyDefenseParryCounterPursuit(hitTarget.transform);
            return;
        }

        QueuedPursuitRequest request = new QueuedPursuitRequest(hitTarget.transform, source);

        if (isBallFlying || isExpandingDeploy || isPursuitDashing)
        {
            queuedPursuits.Enqueue(request);
            string queuedDetail = $"Target={hitTarget.name},Source={source},Action=Queued,QueueCount={queuedPursuits.Count}";
            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "04_Partner",
                "PursuitTriggered",
                queuedDetail
            );
            Debug.Log($"<color=magenta>[04_Partner][PursuitTriggered] {queuedDetail}</color>");
            return;
        }

        string startDetail = $"Target={hitTarget.name},Source={source},Action=StartDash,Speed={pursuitDashSpeed:F1},Duration={pursuitDashDuration:F2}s";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "04_Partner",
            "PursuitTriggered",
            startDetail
        );
        Debug.Log($"<color=magenta>[04_Partner][PursuitTriggered] {startDetail}</color>");
        StartPursuitDash(request);
    }

    private void ConsumeQueuedPursuitIfReady()
    {
        if (isPursuitDashing || isBallFlying || isExpandingDeploy)
            return;

        if (IsRecalledOrRecalling || (switchManager != null && switchManager.currentState == GameControlState.Recalled))
        {
            queuedPursuits.Clear();
            return;
        }

        while (queuedPursuits.Count > 0)
        {
            QueuedPursuitRequest next = queuedPursuits.Dequeue();

            if (IsValidPursuitTargetTransform(next.target))
            {
                StartPursuitDash(next);
                return;
            }
        }
    }

    private void StartPursuitDash(QueuedPursuitRequest request)
    {
        if (IsRecalledOrRecalling) return;

        if (!IsValidPursuitTargetTransform(request.target))
        {
            pursuitDashTarget = null;
            isPursuitDashing = false;
            ConsumeQueuedPursuitIfReady();
            return;
        }

        pursuitDashTarget = request.target;
        activePursuitSource = request.source;

        pursuitDashSide = ChooseSide(pursuitDashTarget);
        pursuitDashDir = new Vector2(PursuitFacing, 0f);
        isPursuitDashing = true;
        pursuitDashTimer = pursuitDashDuration;

        if (pursuitCoroutine != null)
        {
            StopCoroutine(pursuitCoroutine);
        }
        pursuitCoroutine = StartCoroutine(PursuitDashRoutine());
    }

    /// <summary>追擊停下的位置：和目標同高，刀片剛好在目標身上。</summary>
    private Vector2 PursuitStopPoint()
    {
        return new Vector2(StandXFor(pursuitDashTarget, pursuitDashSide), pursuitDashTarget.position.y);
    }

    private IEnumerator PursuitDashRoutine()
    {
        while (pursuitDashTimer > 0f)
        {
            if (IsRecalledOrRecalling || (switchManager != null && switchManager.currentState == GameControlState.Recalled))
            {
                yield break;
            }

            if (!IsValidPursuitTargetTransform(pursuitDashTarget))
            {
                if (rb != null) rb.linearVelocity = Vector2.zero;
                isPursuitDashing = false;
                pursuitDashTarget = null;
                pursuitCoroutine = null;
                ConsumeQueuedPursuitIfReady();
                yield break;
            }

            Vector2 toStop = PursuitStopPoint() - (Vector2)transform.position;
            // 平常用固定的衝刺速度；目標太遠時加快，砸下時才一定到得了
            float remaining = Mathf.Max(pursuitDashTimer, Time.fixedDeltaTime);
            float dashSpeed = Mathf.Max(pursuitDashSpeed, toStop.magnitude / remaining);

            if (rb != null)
            {
                rb.linearVelocity = Vector2.ClampMagnitude(toStop / Time.fixedDeltaTime, dashSpeed);
            }
            else
            {
                transform.position += (Vector3)Vector2.ClampMagnitude(toStop, dashSpeed * Time.deltaTime);
            }

            pursuitDashTimer -= Time.deltaTime;
            yield return null;
        }

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        if (!IsRecalledOrRecalling && IsValidPursuitTargetTransform(pursuitDashTarget))
        {
            // 補上物理步進剩下的一小段，刀片才會對準
            Vector2 stop = PursuitStopPoint();
            transform.position = new Vector3(stop.x, stop.y, transform.position.z);
            ApplyPursuitGuaranteedHit(pursuitDashTarget);
        }

        isPursuitDashing = false;
        pursuitDashTarget = null;
        pursuitCoroutine = null;

        ConsumeQueuedPursuitIfReady();
    }

    private void ApplyPursuitGuaranteedHit(Transform target)
    {
        if (!IsValidPursuitTargetTransform(target)) return;

        Vector2 hitDir = ((Vector2)target.position - (Vector2)transform.position).normalized;
        if (hitDir.sqrMagnitude < 0.0001f) hitDir = pursuitDashDir;

        float basePursuitDamage = RollPursuitDamage();
        float pursuitDamage = ApplyMarkBonusToDamage(target.gameObject, basePursuitDamage);
        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: pursuitDamage,
            poiseDamage: CalculatePoiseFromDamage(pursuitDamage),
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: hitDir,
            canBeParried: false,
            attackId: "NORA_PURSUIT"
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

        // 跟在佩妮洛普移動方向的後方；攻擊模式的面向由滑鼠決定，不能拿來決定站位
        bool movingLeft = playerController != null ? playerController.LastMoveDirection < 0 : playerTransform.localScale.x < 0f;
        Vector3 targetOffset = followOffset;
        if (movingLeft)
        {
            targetOffset.x = -followOffset.x;
        }

        Vector3 targetPosition = playerTransform.position + targetOffset;
        transform.position = Vector3.Lerp(transform.position, targetPosition, Time.deltaTime * followSpeed);
    }

    #endregion

    #region 單一血條受擊轉交

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (!IsAlive) return;

        if (switchManager != null && switchManager.currentState == GameControlState.Deployed)
        {
            return;
        }

        if (playerController != null)
        {
            playerController.ApplyHit(hitInfo);
        }
        else
        {
            TakeDamage(hitInfo.Damage, hitInfo.HitStunDuration);
        }
    }

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, -1f);
    }

    private void TakeDamage(float amount, float customStunDuration)
    {
        if (!IsAlive || isInvincible) return;

        if (switchManager != null && switchManager.currentState == GameControlState.Deployed)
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

        // 攻擊模式的諾拉由 AI 控制：面向飛行方向或目標，沒有目標時與佩妮洛普同向
        if (isBallFlying)
        {
            if (Mathf.Abs(ballFlyDirection.x) > 0.01f) SetFacingRight(ballFlyDirection.x > 0f);
        }
        else if (currentTarget != null)
        {
            float dx = currentTarget.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f) SetFacingRight(dx > 0f);
        }
        else if (playerController != null)
        {
            SetFacingRight(playerController.IsFacingRight);
        }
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

#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
#endif
}

public class HomingCorpseChunk : MonoBehaviour
{
    private Transform target;
    private Vector2 velocityDir;
    private float speed = 18f;
    private float turnSpeed = 540f;
    private float damage = 60f;
    private float poiseDamage = 32f;
    private GameObject owner;
    private LayerMask enemyLayer;
    private float lifeTimer = 4f;
    private bool hasHit = false;
    private System.Action onHitCallback;

    public bool IsFinished => hasHit || lifeTimer <= 0f || this == null;

    public void Initialize(
        Transform targetTransform,
        Vector2 initialDir,
        float chunkDamage,
        float chunkPoise,
        GameObject ownerObj,
        LayerMask targetLayer,
        System.Action onHit = null)
    {
        target = targetTransform;
        velocityDir = initialDir.sqrMagnitude > 0.001f ? initialDir.normalized : Vector2.right;
        damage = chunkDamage;
        poiseDamage = chunkPoise > 0f ? chunkPoise : PoiseRatioSettings.CalculatePoise(chunkDamage);
        owner = ownerObj;
        enemyLayer = targetLayer;
        onHitCallback = onHit;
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

        if (target != null && target.gameObject.activeInHierarchy && !PartnerController.IsUntargetableCandidate(target.gameObject))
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
        if (PartnerController.IsUntargetableCandidate(other.gameObject)) return;

        bool isEnemy = enemyLayer.value != 0 && ((enemyLayer.value & (1 << other.gameObject.layer)) != 0);
        if (isEnemy || other.CompareTag("Enemy") || other.CompareTag("Boss")
            || other.GetComponentInParent<BossController>() != null
            || other.GetComponentInParent<MinionController>() != null)
        {
            HitTarget(other.gameObject);
        }
    }

    private void HitTarget(GameObject hitObj)
    {
        if (hasHit) return;
        hasHit = true;

        float finalPoise = poiseDamage > 0f ? poiseDamage : PoiseRatioSettings.CalculatePoise(damage);
        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: damage,
            poiseDamage: finalPoise,
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: owner,
            hitDirection: velocityDir,
            canBeParried: false
        );
        CombatHitUtility.SendHit(hitObj, hitInfo);
        onHitCallback?.Invoke();
        Destroy(gameObject);
    }
}