using System.Collections;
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

    [Header("AI 追蹤與仇恨優先級設定 (企劃第 18 項)")]
    [SerializeField] private LayerMask enemyLayer;          // 敵人/Boss Layer
    [SerializeField] private LayerMask obstacleLayer;       // 牆壁/障礙物 Layer (檢測線段阻擋)
    [SerializeField] private float detectionRadius = 8f;   // 搜尋敵人範圍
    [SerializeField] private float attackRange = 1.5f;      // AI 攻擊距離
    [SerializeField] private float aiMoveSpeed = 5f;       // 一般移動速度
    [SerializeField] private float attackInterval = 1f;    // AI 自動攻擊間隔
    [SerializeField] private float attackDamage = 15f;     // 無 Hitbox 攻擊傷害值
    [SerializeField] private float attackPoiseDamage = 10f;// 無 Hitbox 攻擊削韌值
    [SerializeField] private float maxUnreachableTime = 3f;// 3 秒打不到則下調優先級

    [Header("放出夥伴球與地形擦邊設定 (02 模式切換)")]
    [SerializeField] private float defaultBallFlySpeed = 25f;
    [SerializeField] private float defaultBallFlyDuration = 0.5f;
    [SerializeField] private float defaultExpandDelay = 0.5f;
    [Tooltip("擦邊地形時的速度倍率（同 3.2 擦邊倍率）")]
    [SerializeField] private float terrainGrazeSpeedMultiplier = 0.75f;

    // AI 內部狀態控制
    private PartnerAIState currentState = PartnerAIState.FollowPlayer;
    private Transform currentTarget;
    private float targetUnreachableTimer = 0f;
    private float nextAttackTime = 0f;
    private Transform ignoredTarget;                      // 被下調優先級的暫時忽略目標
    private float ignoreTimer = 0f;

    // 放出球飛行與展開狀態
    private bool isBallFlying = false;
    private bool isExpandingDeploy = false;
    private bool hasQueuedCoopPursuit = false;
    private bool isControllingPartner = false;
    private Vector2 ballFlyDirection = Vector2.right;
    private float currentBallSpeed = 25f;
    private float ballFlyTimer = 0f;
    private Coroutine punchCoroutine;
    private Coroutine deployFlowCoroutine;

    [Header("追隨與懸浮設定")]
    [SerializeField] private Vector3 followOffset = new Vector3(-1.5f, 1f, 0f); // 懸浮偏移量
    [SerializeField] private float followSpeed = 8f;      // 平滑追隨速度

    [Header("夥伴機體移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerMechGroundMove = new MovementData(12f, 70f, 90f, 140f); // 夥伴機體地面組
    [SerializeField] private MovementData partnerMechAirMove = new MovementData(12f, 35f, 15f, 70f);    // 夥伴機體空中組

    [Header("夥伴 NPC 移動參數 (企劃第 1 項)")]
    [SerializeField] private MovementData partnerNPCGroundMove = new MovementData(8f, 40f, 60f, 80f);    // 夥伴 NPC 地面組
    [SerializeField] private MovementData partnerNPCAirMove = new MovementData(8f, 20f, 10f, 40f);      // 夥伴 NPC 空中組

    [Header("登場與收回衝刺設定")]
    [Tooltip("剛被 E 鍵放出時衝向 Boss 的超高速")]
    [SerializeField] private float rushSpeed = 25f;        // 登場極速衝刺速度
    [Tooltip("登場衝刺的最長持續時間（秒）")]
    [SerializeField] private float rushDuration = 0.5f;     // 衝刺持續時間
    [SerializeField] private float recallSpeed = 30f;       // 收回時飛回主角的速度

    private float rushTimer = 0f;                           // 衝刺計時器
    private bool isRushing = false;                          // 是否正在衝刺狀態
    private bool isRecalling = false;                        // 是否正在高速飛回主角身邊

    // ==========================================
    // Parry 招架機制參數
    // ==========================================
    [Header("Parry 招架機制 (0.3s 視窗)")]
    [SerializeField] private float parryWindowDuration = 0.3f; // Parry 視窗長度
    private float parryTimer = 0f;
    private bool isParrying = false;

    [Header("血量與停機規則")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float currentHealth;
    [SerializeField] private bool isDisabled = false;
    private bool isInvincible = false; // 1f 無敵幀標籤

    private SpriteRenderer spriteRenderer;
    private Collider2D partnerCollider;
    private Rigidbody2D rb;
    private bool isFacingRight = true;
    private bool isAttacking = false; // 避免動態演出重複疊加

    // 提供外部讀取的屬性
    public bool IsDisabled => isDisabled;
    public bool IsAlive => !isDisabled && (playerController == null || playerController.IsAlive);
    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public bool IsParrying => isParrying;
    public bool IsBallFlying => isBallFlying;
    public bool IsExpandingDeploy => isExpandingDeploy;
    public bool IsControllingPartner => isControllingPartner;

    private GameControlState lastControlState; // 記錄上一次的控制狀態，用來偵測切換瞬間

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

    /// <summary>
    /// 放出夥伴球：以指定速度（預設 25 unit/s）朝目標飛出指定時間（預設 0.5s）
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
        Vector2 dir = (aimTarget - transform.position);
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
    /// 飛行結束後進入展開延遲（0.5s），完成後正式展開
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

        if (hasQueuedCoopPursuit)
        {
            hasQueuedCoopPursuit = false;
            TriggerCoopAttack();
        }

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
    /// 收回夥伴：關閉獨立 Hitbox（不消失）、切換操控角色至諾拉、結算進行中/排隊追擊
    /// </summary>
    public void EnterRecalledState(bool immediate = false)
    {
        isBallFlying = false;
        isExpandingDeploy = false;
        isRushing = false;
        isRecalling = !immediate;
        isControllingPartner = true; // 切換操控角色至諾拉

        SettlePursuitQueueAndActiveActions();

        // 關閉諾拉獨立 Hitbox，但保持物件不消失（不呼叫 SetActive(false)）
        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }
        SetPartnerActive(true);
        SetIndependentHitboxesEnabled(false);

        if (rb != null)
        {
            rb.gravityScale = 0f;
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
        hasQueuedCoopPursuit = false;
        isAttacking = false;
        targetUnreachableTimer = 0f;
        currentTarget = null;
        currentState = PartnerAIState.FollowPlayer;

        if (punchCoroutine != null)
        {
            StopCoroutine(punchCoroutine);
            punchCoroutine = null;
        }

        if (deployFlowCoroutine != null)
        {
            StopCoroutine(deployFlowCoroutine);
            deployFlowCoroutine = null;
        }
    }

    public void TriggerRushToBoss()
    {
        if (bossTransform != null && !isDisabled)
        {
            isRushing = true;
            isRecalling = false;
            rushTimer = rushDuration;
            Debug.Log("<color=orange>[Partner AI] 登場！發動超高速突進衝向 Boss！</color>");
        }
        else
        {
            isRushing = false;
        }
    }

    public void StartRecalling()
    {
        if (isDisabled) return;

        EnterRecalledState(immediate: false);
        Debug.Log("<color=cyan>[Partner AI] 收回中：關閉獨立 Hitbox（不消失）、切換操控至諾拉、已結算追擊</color>");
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

    #region Parry 招架機制 (企劃第 15 項)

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
        Debug.Log("<color=green>★★ 精準 Parry 成功！完美彈開攻擊並造成打斷效果 ★★</color>");
    }

    #endregion

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        // 1. Parry 視窗倒數
        if (isParrying)
        {
            parryTimer -= Time.deltaTime;
            if (parryTimer <= 0f)
            {
                isParrying = false;
                Debug.Log("<color=gray>[Parry] 招架視窗結束</color>");
            }
        }

        // 2. 被忽略的目標計時冷卻
        if (ignoredTarget != null)
        {
            ignoreTimer += Time.deltaTime;
            if (ignoreTimer >= 5f)
            {
                ignoredTarget = null;
                ignoreTimer = 0f;
            }
        }

        if (switchManager == null || playerTransform == null) return;

        if (isDisabled)
        {
            SetPartnerActive(false);
            return;
        }

        HandleFacing();

        // 3. 形態與 AI 狀態驅動
        if (switchManager.currentState == GameControlState.Deployed)
        {
            isRecalling = false;
            isControllingPartner = false;
            SetPartnerActive(true);

            if (isBallFlying)
            {
                HandleBallFlightUpdate();
                return;
            }

            if (isExpandingDeploy)
            {
                if (rb != null) rb.linearVelocity = Vector2.zero;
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
            else if (playerTransform != null)
            {
                transform.position = playerTransform.position;
            }
        }

        lastControlState = switchManager.currentState;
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

        // 擦邊地形倍率（同 3.2 擦邊倍率）：降低沿擦邊方向的速度倍率，避免卡死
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

        if (IsWeakPointObject(other.gameObject))
        {
            switchManager?.NotifyWeakPointBroken(other.gameObject, other.ClosestPoint(transform.position));
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (!isBallFlying) return;

        if (IsWeakPointObject(collision.gameObject))
        {
            Vector2 hitPoint = collision.contactCount > 0
                ? collision.GetContact(0).point
                : (Vector2)transform.position;
            switchManager?.NotifyWeakPointBroken(collision.gameObject, hitPoint);
        }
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

    #region AI 仇恨與優先級搜尋 (企劃第 18 項)

    private void SearchAndSelectTarget()
    {
        if (bossTransform != null && bossTransform != ignoredTarget)
        {
            float distToBoss = Vector2.Distance(transform.position, bossTransform.position);
            bool isBlocked = Physics2D.Linecast(transform.position, bossTransform.position, obstacleLayer);

            if (!isBlocked && distToBoss <= detectionRadius)
            {
                SetCurrentTarget(bossTransform);
                return;
            }
        }

        Collider2D[] enemies = Physics2D.OverlapCircleAll(transform.position, detectionRadius, enemyLayer);
        Transform bestTarget = null;
        float closestDistance = Mathf.Infinity;

        foreach (var col in enemies)
        {
            if (col.transform == ignoredTarget) continue;

            float dist = Vector2.Distance(transform.position, col.transform.position);
            bool isBlocked = Physics2D.Linecast(transform.position, col.transform.position, obstacleLayer);

            if (!isBlocked && dist < closestDistance)
            {
                closestDistance = dist;
                bestTarget = col.transform;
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

    #region AI 移動與無 Hitbox 攻擊 (企劃第 18 項)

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
            Debug.Log($"<color=yellow>[Partner AI] 追蹤 {currentTarget.name} 超過 3 秒打不到/無路徑，暫時下調該目標優先級！</color>");
            ignoredTarget = currentTarget;
            currentTarget = null;
            targetUnreachableTimer = 0f;
            currentState = PartnerAIState.FollowPlayer;
        }
    }

    private void HandleAttackTargetAI()
    {
        if (rb != null) rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (Time.time >= nextAttackTime)
        {
            ExecuteDirectDamageAttack();
            nextAttackTime = Time.time + attackInterval;
        }
    }

    private void ExecuteDirectDamageAttack()
    {
        if (currentTarget == null) return;

        Debug.Log($"<color=cyan>[Partner AI] 執行無 Hitbox 直接攻擊！目標：{currentTarget.name}</color>");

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

        if (isBallFlying || isExpandingDeploy)
        {
            hasQueuedCoopPursuit = true;
            return;
        }

        Debug.Log("<color=cyan>[Partner AI] 響應主角射擊，進行協同追擊！</color>");

        Vector3 attackDir = currentTarget != null ?
            (currentTarget.position - transform.position).normalized :
            (isFacingRight ? Vector3.right : Vector3.left);

        StartPunchAnimation(attackDir * 1.2f, 0.12f);

        if (currentTarget != null)
        {
            CombatHitInfo hitInfo = new CombatHitInfo(
                damage: attackDamage * 0.5f,
                poiseDamage: attackPoiseDamage * 0.5f,
                hitStunDuration: 0.15f,
                sourceType: DamageSourceType.PartnerAttack,
                attacker: gameObject,
                hitDirection: attackDir,
                canBeParried: false
            );

            CombatHitUtility.SendHit(currentTarget.gameObject, hitInfo);
        }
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
        Vector3 targetOffset = followOffset;
        if (playerTransform.localScale.x < 0)
        {
            targetOffset.x = -followOffset.x;
        }
        Vector3 targetPosition = playerTransform.position + targetOffset;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }

        transform.position = Vector3.MoveTowards(transform.position, targetPosition, recallSpeed * Time.deltaTime);

        if (Vector3.Distance(transform.position, targetPosition) < 0.3f)
        {
            isRecalling = false;
            transform.position = playerTransform.position;
            Debug.Log("<color=cyan>[Partner AI] 已回到主角身邊（保持不消失，獨立 Hitbox 已關閉）！</color>");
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

        // 防禦模式（Recalled）或獨立 Hitbox 關閉時不受傷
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
}