using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Tether.Core;
using Tether.Boss; // 引入 Boss 命名空間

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

    [Header("AI 索敵與仇恨設定 (04 規格)")]
    [SerializeField] private LayerMask enemyLayer;                // 敵人/Boss Layer
    [SerializeField] private LayerMask obstacleLayer;             // 牆壁/障礙物 Layer (檢測線段阻擋)
    [SerializeField] private float detectionRadius = 8f;         // 搜尋半徑 8 unit
    [SerializeField] private float attackRange = 1.5f;            // 攻擊距離 1.5 unit
    [SerializeField] private float aiMoveSpeed = 5f;             // 追速 5 unit/s
    [SerializeField] private float attackInterval = 1.3f;         // 獨立普攻基準間隔 1.3s
    [SerializeField] private float attackDamage = 15f;           // 普攻傷害值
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

    [Header("放出夥伴球與地形擦邊設定 (02 模式切換 / 05 機制破壞)")]
    [SerializeField] private float defaultBallFlySpeed = 25f;
    [SerializeField] private float defaultBallFlyDuration = 0.5f;
    [SerializeField] private float defaultExpandDelay = 0.5f;
    [Tooltip("擦邊地形時的速度倍率（同 3.2 擦邊倍率）")]
    [SerializeField] private float terrainGrazeSpeedMultiplier = 0.75f;

    [Header("06 屠夫：5 顆追蹤屍塊（各 60 傷 / 冷卻 10s）")]
    [SerializeField] private KeyCode butcherTriggerKey = KeyCode.G; // 屠夫快捷觸發鍵（可改為 None 僅由 UI/外部呼叫）
    [SerializeField] private int butcherChunkCount = 5;           // 5 顆追蹤屍塊
    [SerializeField] private float butcherChunkDamage = 60f;      // 每顆 60 傷
    [SerializeField] private float butcherChunkPoiseDamage = 15f;
    [SerializeField] private float butcherCooldown = 10f;         // 冷卻 10s
    [SerializeField] private float butcherSpawnInterval = 0.12f;
    [SerializeField] private GameObject butcherChunkPrefab;       // 若指定 Prefab 會掛載 HomingCorpseChunk

    [Header("06 反叛者：格擋視窗（0.3s）與反擊追擊")]
    [SerializeField] private float rebelCounterDamage = 35f;
    [SerializeField] private float rebelCounterPoiseDamage = 20f;
    [SerializeField] private float rebelCounterDashSpeed = 26f;
    [SerializeField] private float rebelCounterDashDuration = 0.15f;

    private const string ButcherCooldownKey = "Partner_ButcherChunks";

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

    [Header("Parry 招架機制 (0.3s 視窗)")]
    [SerializeField] private float parryWindowDuration = 0.3f;
    private float parryTimer = 0f;
    private bool isParrying = false;

    [Header("血量與停機規則")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float currentHealth;
    [SerializeField] private bool isDisabled = false;
    private bool isInvincible = false;

    private SpriteRenderer spriteRenderer;
    private Collider2D partnerCollider;
    private Rigidbody2D rb;
    private bool isFacingRight = true;
    private bool isAttacking = false;

    public bool IsDisabled => isDisabled;
    public bool IsAlive => !isDisabled && (playerController == null || playerController.IsAlive);
    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public bool IsParrying => isParrying;
    public bool IsBallFlying => isBallFlying;
    public bool IsExpandingDeploy => isExpandingDeploy;
    public bool IsControllingPartner => isControllingPartner;
    public bool IsPursuitDashing => isPursuitDashing;
    public bool IsButcherOnCooldown => CooldownManager.Instance != null && CooldownManager.Instance.IsOnCooldown(ButcherCooldownKey);

    private GameControlState lastControlState;
    private readonly List<Transform> expiredExcludeKeys = new List<Transform>();

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        partnerCollider = GetComponent<Collider2D>();
        rb = GetComponent<Rigidbody2D>();
        currentHealth = maxHealth;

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
    }

    private void OnEnable()
    {
        if (switchManager == null || switchManager.currentState == GameControlState.Deployed)
        {
            SetPartnerActive(true);
            SetIndependentHitboxesEnabled(true);
            TriggerRushToBoss();
        }
    }

    #region 06 屠夫：5 顆追蹤屍塊（各 60 傷、冷卻 10s）

    /// <summary>
    /// 觸發屠夫技能：發射 5 顆追蹤屍塊（每顆 60 傷），冷卻 10s
    /// 可由按鍵、UI Button OnClick 或外部技能系統呼叫
    /// </summary>
    public bool TryTriggerButcherChunks()
    {
        if (isDisabled) return false;
        if (IsButcherOnCooldown)
        {
            float rem = CooldownManager.Instance != null ? CooldownManager.Instance.GetRemainingCooldown(ButcherCooldownKey) : 0f;
            Debug.Log($"<color=yellow>[Butcher] 追蹤屍塊冷卻中，剩餘 {rem:F1}s</color>");
            return false;
        }

        CooldownManager.Instance?.StartCooldown(ButcherCooldownKey, butcherCooldown);
        if (butcherCoroutine != null)
        {
            StopCoroutine(butcherCoroutine);
        }
        butcherCoroutine = StartCoroutine(SpawnButcherChunksRoutine());

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ButcherChunks",
            $"Count={butcherChunkCount},DamageEach={butcherChunkDamage},Cooldown={butcherCooldown}"
        );

        return true;
    }

    private IEnumerator SpawnButcherChunksRoutine()
    {
        Transform target = currentTarget != null ? currentTarget : bossTransform;
        int count = Mathf.Max(1, butcherChunkCount);

        for (int i = 0; i < count; i++)
        {
            if (isDisabled) yield break;

            Transform activeTarget = currentTarget != null ? currentTarget : (target != null ? target : bossTransform);
            Vector2 spreadDir = Quaternion.Euler(0f, 0f, (i - (count - 1) * 0.5f) * 18f) * (isFacingRight ? Vector2.right : Vector2.left);
            Vector3 spawnPos = transform.position + (Vector3)(spreadDir * 0.6f);

            if (butcherChunkPrefab != null)
            {
                GameObject chunkObj = Instantiate(butcherChunkPrefab, spawnPos, Quaternion.identity);
                HomingCorpseChunk chunk = chunkObj.GetComponent<HomingCorpseChunk>();
                if (chunk == null)
                {
                    chunk = chunkObj.AddComponent<HomingCorpseChunk>();
                }
                chunk.Initialize(activeTarget, spreadDir, butcherChunkDamage, butcherChunkPoiseDamage, gameObject, enemyLayer);
            }
            else
            {
                // 若未指定 Prefab，直接對目標造成每顆 60 點傷害並記錄發射
                if (activeTarget != null)
                {
                    Vector2 hitDir = ((Vector2)activeTarget.position - (Vector2)spawnPos).normalized;
                    CombatHitInfo chunkHit = new CombatHitInfo(
                        damage: butcherChunkDamage,
                        poiseDamage: butcherChunkPoiseDamage,
                        hitStunDuration: 0.15f,
                        sourceType: DamageSourceType.PartnerAttack,
                        attacker: gameObject,
                        hitDirection: hitDir,
                        canBeParried: false
                    );
                    CombatHitUtility.SendHit(activeTarget.gameObject, chunkHit);
                }
                Debug.Log($"<color=red>[Butcher] 追蹤屍塊 #{i + 1}/{count} 發射（各 {butcherChunkDamage} 傷）！</color>");
            }

            if (butcherSpawnInterval > 0f && i < count - 1)
            {
                yield return new WaitForSeconds(butcherSpawnInterval);
            }
        }

        butcherCoroutine = null;
    }

    #endregion

    /// <summary>
    /// 放出夥伴球：以指定速度朝目標飛出指定時間
    /// </summary>
    public void BeginDeployedBallFlight(float flySpeed = -1f, float flyDuration = -1f)
    {
        if (isDisabled) return;

        isControllingPartner = false;
        isRecalling = false;
        isExpandingDeploy = false;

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

        Vector3 aimTarget = GetDeployAimTarget();
        Vector2 dir = aimTarget - transform.position;
        ballFlyDirection = dir.sqrMagnitude > 0.0001f
            ? dir.normalized
            : (isFacingRight ? Vector2.right : Vector2.left);

        currentBallSpeed = flySpeed > 0f ? flySpeed : defaultBallFlySpeed;
        ballFlyTimer = flyDuration > 0f ? flyDuration : defaultBallFlyDuration;
        isBallFlying = true;

        if (rb != null)
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = ballFlyDirection * currentBallSpeed;
        }

        Debug.Log($"<color=orange>[Partner Ball] 夥伴球飛出！速度：{currentBallSpeed} unit/s，時間：{ballFlyTimer:F2}s</color>");
    }

    /// <summary>
    /// 飛行結束後進入展開延遲，完成後正式展開並處理排隊追擊
    /// </summary>
    public void CompleteDeployExpansion()
    {
        if (isDisabled) return;

        isBallFlying = false;
        isExpandingDeploy = false;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        SetIndependentHitboxesEnabled(true);
        TriggerRushToBoss();
        ConsumeQueuedPursuitIfReady();

        Debug.Log("<color=green>[Partner Deploy] 展開延遲結束，夥伴正式展開並接管 AI！</color>");
    }

    private Vector3 GetDeployAimTarget()
    {
        if (currentTarget != null) return currentTarget.position;
        if (bossTransform != null) return bossTransform.position;

        if (Camera.main != null)
        {
            Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Input.mousePosition);
            mouseWorld.z = transform.position.z;
            return mouseWorld;
        }

        return transform.position + (isFacingRight ? Vector3.right * 5f : Vector3.left * 5f);
    }

    /// <summary>
    /// 收回夥伴：關閉獨立 Hitbox（不消失）、切換操控角色至諾拉、立即結算進行中與排隊追擊
    /// </summary>
    public void EnterRecalledState(bool immediate = false)
    {
        isBallFlying = false;
        isExpandingDeploy = false;
        isRushing = false;
        isRecalling = !immediate;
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

        if (rb != null)
        {
            rb.gravityScale = 1f;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }

        if (immediate && playerTransform != null)
        {
            transform.position = playerTransform.position;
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
        if (bossTransform != null && !isDisabled && !IsTargetExcluded(bossTransform))
        {
            float dist = Vector2.Distance(transform.position, bossTransform.position);
            bool blocked = Physics2D.Linecast(transform.position, bossTransform.position, obstacleLayer);
            if (!blocked && dist <= detectionRadius)
            {
                isRushing = true;
                isRecalling = false;
                rushTimer = rushDuration;
                Debug.Log("<color=orange>[Partner AI] 登場！發動超高速突進衝向 Boss！</color>");
                return;
            }
        }
        isRushing = false;
    }

    public void StartRecalling()
    {
        if (isDisabled) return;

        EnterRecalledState(immediate: false);
        Debug.Log("<color=cyan>[Partner AI] 收回中：關閉獨立 Hitbox（不消失）、切換操控至諾拉、已立即結算追擊</color>");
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

    #region Parry 招架機制與 06 反叛者反擊追擊（0.3s 視窗）

    public void TriggerParry()
    {
        isParrying = true;
        parryTimer = parryWindowDuration; // 0.3s 格擋視窗

        if (CameraShakeAndTilt.Instance != null)
        {
            CameraShakeAndTilt.Instance.TriggerParryTilt(5f, 0.15f);
        }

        StartCoroutine(ParryHitboxFrameRoutine());
    }

    private IEnumerator ParryHitboxFrameRoutine()
    {
        SetIndependentHitboxesEnabled(false);
        Debug.Log("<color=cyan>[Parry] 格擋成功！畫面扭轉 5 度，暫時關閉 Hitbox...</color>");

        yield return new WaitForEndOfFrame();

        if (switchManager == null || switchManager.currentState == GameControlState.Deployed)
        {
            SetIndependentHitboxesEnabled(true);
        }

        Debug.Log("<color=green>[Parry] 1f 已過，精確重新獲得 Hitbox！</color>");
    }

    public bool CheckParrySuccess(GameObject attacker, float incomingDamage)
    {
        if (isParrying || (switchManager != null && switchManager.IsParryActive))
        {
            isParrying = false;
            parryTimer = 0f;
            OnParrySuccess(attacker);
            return true;
        }
        return false;
    }

    private void OnParrySuccess(GameObject attacker)
    {
        Debug.Log("<color=green>★★ 精準 Parry 成功！完美彈開攻擊並觸發反叛者反擊追擊 ★★</color>");

        string attackerName = attacker != null ? attacker.name : "None";
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Partner",
            "ParryAndRebelCounter",
            $"Window={parryWindowDuration:F2}s,Attacker={attackerName}"
        );

        TriggerRebelCounterPursuit(attacker);
    }

    /// <summary>
    /// 06 反叛者：格擋成功後向攻擊者／目標發動反擊追擊
    /// </summary>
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
            CombatHitInfo counterHit = new CombatHitInfo(
                damage: rebelCounterDamage,
                poiseDamage: rebelCounterPoiseDamage,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.PartnerAttack,
                attacker: gameObject,
                hitDirection: dir,
                canBeParried: false
            );
            CombatHitUtility.SendHit(target.gameObject, counterHit);
            Debug.Log($"<color=green>[Rebel Counter] 反擊追擊命中 {target.name}（{rebelCounterDamage} 傷）！</color>");
        }
    }

    #endregion

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (isDisabled)
        {
            SetPartnerActive(false);
            if (switchManager != null) lastControlState = switchManager.currentState;
            return;
        }

        // 06 屠夫快捷鍵觸發（若 butcherTriggerKey 設為 None 則僅由外部／UI 呼叫）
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
                Debug.Log("<color=gray>[Parry] 招架視窗結束</color>");
            }
        }

        UpdateExcludedTargets();

        if (switchManager == null || playerTransform == null) return;

        HandleFacing();

        if (switchManager.currentState == GameControlState.Deployed)
        {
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
            HandleRecalledRegen();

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

        if (switchManager != null && switchManager.currentState == GameControlState.Recalled && !isDisabled && !isRecalling)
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
            isBallFlying = false;
            isExpandingDeploy = true;
            if (rb != null) rb.linearVelocity = Vector2.zero;
            Debug.Log("<color=yellow>[Partner Ball] 0.5s 飛行結束，進入 0.5s 展開延遲...</color>");
        }
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (!isBallFlying) return;

        if (IsTerrainObject(collision.gameObject))
        {
            Vector2 normal = collision.contactCount > 0 ? collision.GetContact(0).normal : Vector2.up;
            Vector2 slideDir = (ballFlyDirection - Vector2.Dot(ballFlyDirection, normal) * normal).normalized;
            if (slideDir.sqrMagnitude > 0.001f)
            {
                ballFlyDirection = slideDir;
            }

            float grazedSpeed = currentBallSpeed * terrainGrazeSpeedMultiplier;
            if (rb != null)
            {
                rb.linearVelocity = ballFlyDirection * grazedSpeed;
            }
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
        return (obstacleLayer.value & (1 << obj.layer)) != 0;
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

    #region AI 索敵與不可達排除（搜尋半徑 8 unit 選最近敵人、3s 排除與恢復）

    private void SearchAndSelectTarget()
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
            if (IsTargetExcluded(col.transform)) continue;

            float dist = Vector2.Distance(transform.position, col.transform.position);
            if (dist > detectionRadius) continue;

            bool isBlocked = Physics2D.Linecast(transform.position, col.transform.position, obstacleLayer);
            if (!isBlocked && dist < closestDistance)
            {
                closestDistance = dist;
                bestTarget = col.transform;
            }
        }

        if (bestTarget == null && bossTransform != null && !IsTargetExcluded(bossTransform))
        {
            float distToBoss = Vector2.Distance(transform.position, bossTransform.position);
            bool isBlocked = Physics2D.Linecast(transform.position, bossTransform.position, obstacleLayer);
            if (!isBlocked && distToBoss <= detectionRadius)
            {
                bestTarget = bossTransform;
            }
        }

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

    #region AI 追速、獨立普攻（1.3s / 1.5 unit / 5 unit/s）與追擊衝刺（25 unit/s / 0.12s / 必中）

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
            Debug.Log($"<color=yellow>[Partner AI] 追蹤 {currentTarget.name} 超過 {maxUnreachableTime}s 無法到達，暫時排除 {unreachableExcludeDuration}s 後恢復！</color>");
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

        Debug.Log($"<color=cyan>[Partner AI] 獨立普攻命中（間隔 {attackInterval}s / 距離 {attackRange}）！目標：{currentTarget.name}</color>");

        Vector3 attackDir = (currentTarget.position - transform.position).normalized;
        StartPunchAnimation(attackDir * 0.6f, 0.15f);

        CombatHitInfo hitInfo = new CombatHitInfo(
            damage: attackDamage,
            poiseDamage: attackPoiseDamage,
            hitStunDuration: 0.2f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: attackDir,
            canBeParried: false
        );

        CombatHitUtility.SendHit(currentTarget.gameObject, hitInfo);
    }

    public void TriggerCoopAttack()
    {
        if (switchManager == null || switchManager.currentState != GameControlState.Deployed || isDisabled)
            return;

        if (isBallFlying || isExpandingDeploy || isPursuitDashing)
        {
            queuedPursuitCount++;
            return;
        }

        StartPursuitDash();
    }

    private void ConsumeQueuedPursuitIfReady()
    {
        if (queuedPursuitCount > 0 && !isPursuitDashing && !isBallFlying && !isExpandingDeploy && !isDisabled)
        {
            if (switchManager == null || switchManager.currentState == GameControlState.Deployed)
            {
                queuedPursuitCount = Mathf.Max(0, queuedPursuitCount - 1);
                StartPursuitDash();
            }
        }
    }

    private void StartPursuitDash()
    {
        Transform target = currentTarget != null ? currentTarget : bossTransform;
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
            if (switchManager != null && switchManager.currentState == GameControlState.Recalled)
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

        if (pursuitDashTarget != null)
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
            damage: attackDamage * pursuitDamageMultiplier,
            poiseDamage: attackPoiseDamage * pursuitPoiseMultiplier,
            hitStunDuration: 0.15f,
            sourceType: DamageSourceType.PartnerAttack,
            attacker: gameObject,
            hitDirection: hitDir,
            canBeParried: false
        );

        CombatHitUtility.SendHit(target.gameObject, hitInfo);
        Debug.Log($"<color=cyan>[Partner Pursuit] 追擊衝刺（25 unit/s / 0.12s）必中目標：{target.name}！</color>");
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

    #region 收回狀態自然回血與召回移動

    private void HandleRecalledRegen()
    {
        if (currentHealth < maxHealth && !isDisabled)
        {
            float regenAmount = maxHealth * 0.02f;
            currentHealth = Mathf.Min(maxHealth, currentHealth + regenAmount);
        }
    }

    private void HandleRecallMovement()
    {
        if (playerTransform == null)
        {
            isRecalling = false;
            return;
        }

        Vector3 targetPosition = playerTransform.position;

        if (rb != null)
        {
            rb.gravityScale = 0f;
            rb.linearVelocity = Vector2.zero;
        }

        transform.position = Vector3.MoveTowards(transform.position, targetPosition, recallSpeed * Time.deltaTime);

        if (Vector3.Distance(transform.position, targetPosition) <= 0.3f)
        {
            isRecalling = false;
            transform.position = targetPosition;
            if (rb != null)
            {
                rb.gravityScale = 1f;
            }
            Debug.Log("<color=cyan>[Partner AI] 已飛回主角身邊（獨立 Hitbox 已關閉，進入防禦移動模式）！</color>");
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

    #region 血量管理、修復與停機機制

    public void RepairHealth(float amount)
    {
        if (isDisabled)
        {
            currentHealth += amount;
            Debug.Log($"<color=green>[Partner] 停機修復中... 當前進度：{currentHealth}/{maxHealth}</color>");

            if (currentHealth >= maxHealth)
            {
                currentHealth = maxHealth;
                isDisabled = false;
                if (spriteRenderer != null) spriteRenderer.color = Color.white;
                Debug.Log("<color=green>[Partner] 修復完成，成功重新啟動！</color>");
            }
        }
        else
        {
            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
            Debug.Log($"<color=green>[Partner] 獲得修復！當前血量：{currentHealth}/{maxHealth}</color>");
        }
    }

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (!IsAlive) return;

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

    private void DisablePartner()
    {
        isDisabled = true;
        currentHealth = 0f;

        if (spriteRenderer != null)
        {
            spriteRenderer.color = Color.gray;
        }

        SetPartnerActive(false);

        if (switchManager != null && switchManager.currentState == GameControlState.Deployed)
        {
            switchManager.ToggleState();
        }

        Debug.Log("<color=red>[Partner] 血量歸零，夥伴停機！</color>");
    }

    #endregion

    #region 通用面向與顯示

    private void HandleFacing()
    {
        if (Camera.main == null) return;
        Vector3 mousePosition = Camera.main.ScreenToWorldPoint(Input.mousePosition);

        if (mousePosition.x > transform.position.x && !isFacingRight) Flip();
        else if (mousePosition.x < transform.position.x && isFacingRight) Flip();
    }

    private void Flip()
    {
        isFacingRight = !isFacingRight;
        Vector3 scale = transform.localScale;
        scale.x *= -1;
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
        Debug.Log($"<color=red>[Butcher Chunk] 追蹤屍塊命中 {hitObj.name}，造成 {damage} 傷！</color>");
        Destroy(gameObject);
    }
}