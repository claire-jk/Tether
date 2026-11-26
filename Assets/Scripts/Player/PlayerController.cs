using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class PlayerController : MonoBehaviour, IDamageable
{
    [Header("核心引用")]
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private PartnerController partnerController;
    [SerializeField] private Transform partnerTransform;
    [SerializeField] private HealthSystem healthSystem;

    [Header("基礎移動手感參數 (企劃第 1 項)")]
    [SerializeField] private MovementData playerGroundMove = new MovementData(10f, 60f, 80f, 120f);
    [SerializeField] private MovementData playerAirMove = new MovementData(10f, 30f, 10f, 60f);

    [Header("跳躍手感參數 (固定跳高 = 畫面高 1/5)")]
    [SerializeField] private bool useScreenHeightJump = true;
    [SerializeField] private float screenHeightJumpRatio = 0.2f; // 畫面高 1/5
    [SerializeField] private float fallbackJumpForce = 12f;
    [SerializeField] private float doubleJumpForce = 10f;
    [SerializeField] private float coyoteTime = 0.1f;
    [SerializeField] private float jumpBufferTime = 0.15f;
    [SerializeField] private Transform groundCheck;
    [SerializeField] private LayerMask groundLayer;

    [Header("Dash 與 滑步 (3.2 unit / 0.2s / 冷卻 0.8s / 無無敵)")]
    [SerializeField] private float slideDistance = 3.2f;       // 滑步固定距離 3.2 unit
    [SerializeField] private float dashDuration = 0.2f;        // 滑步時長 0.2s
    [SerializeField] private float chargeDashSpeed = 24f;
    [SerializeField] private float backstepSpeed = 10f;
    [SerializeField] private float chargeDashDuration = 0.35f;
    [SerializeField] private float dashCooldown = 0.8f;        // 冷卻 0.8s
    [SerializeField] private float chargeThreshold = 0.4f;

    [Header("連段小位移 (0.5 unit 不斷連段)")]
    [SerializeField] private float comboStepDistance = 0.5f;   // 每次連段位移 0.5 unit
    [SerializeField] private float comboStepDuration = 0.08f;  // 小位移持續時間

    [Header("近戰棺槨連招系統")]
    [SerializeField] private Transform attackPoint;
    [SerializeField] private float attackRange = 0.8f;
    [SerializeField] private float baseMeleeDamage = 20f;
    [SerializeField] private float baseMeleePoiseDamage = 12f;
    [SerializeField] private LayerMask enemyLayer;
    [SerializeField] private float comboForwardImpulse = 2.5f;

    [Header("遠程彈藥系統")]
    [SerializeField] private GameObject primaryBulletPrefab;
    [SerializeField] private GameObject utilityBulletPrefab;
    [SerializeField] private Transform firePoint;
    [SerializeField] private float primaryFireRate = 0.15f;
    [SerializeField] private float utilityFireRate = 2.0f;
    private float nextPrimaryFireTime = 0f;
    private float nextUtilityFireTime = 0f;

    [Header("機體資源與血量（已由 HealthSystem 統籌）")]
    [SerializeField] private float defaultHitStunDuration = 0.2f; // 01 預設受擊硬直 0.2s

    [Header("Parry & 投擲拋物線參數")]
    [SerializeField] private TrajectoryLine trajectoryLine;
    [SerializeField] private float throwForce = 18f;
    [SerializeField] private float partnerGravityScale = 1f;
    [SerializeField] private KeyCode parryKey = KeyCode.F;
    private bool isAimingThrow = false;

    // 喝水、受擊硬直與操控交接狀態變數
    private bool isHealing = false;
    private bool isPartnerControlling = false;
    private float hitStunTimer = 0f;
    private Coroutine healCoroutine;

    private const string DashCooldownKey = "Player_Dash";

    public float MaxHealth => healthSystem != null ? healthSystem.MaxHealth : 100f;
    public float CurrentHealth => healthSystem != null ? healthSystem.CurrentHealth : 100f;
    public bool IsDead => healthSystem != null && healthSystem.IsDead;
    public bool IsHitStunned => hitStunTimer > 0f;
    public bool IsPartnerControlling => isPartnerControlling;

    // 內部物理與狀態變數
    private Rigidbody2D rb;
    private bool isGrounded;
    private bool isFacingRight = true;
    private bool canDoubleJump;

    // 手感優化內部計時器
    private float coyoteTimeCounter;
    private float jumpBufferCounter;

    // Dash 內部狀態
    private bool isDashing;
    private float dashTimer;
    private float dashDirection;
    private float currentActiveDashSpeed;
    private float shiftHoldTimer;
    private bool isChargingDash;

    // 攻擊內部狀態
    private float attackMoveTimer;
    private int comboStep = 0;
    private float lastComboTime;
    private float comboResetDelay = 1.0f;

    private Tether.Player.PlayerShooting playerShooting;
    private readonly List<BufferedCommand> frameCommandList = new List<BufferedCommand>();

    private bool IsDashOnCooldown => CooldownManager.Instance != null && CooldownManager.Instance.IsOnCooldown(DashCooldownKey);
    private bool IsSwitchStunned => switchManager != null && switchManager.IsSwitchStunned;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        playerShooting = GetComponent<Tether.Player.PlayerShooting>();
        if (healthSystem == null)
        {
            healthSystem = GetComponent<HealthSystem>();
        }
        if (partnerController == null && partnerTransform != null)
        {
            partnerController = partnerTransform.GetComponent<PartnerController>();
        }
    }

    private void OnEnable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted += HandleActionInterrupted;
            CombatInputBuffer.Instance.OnPendingHitStunReady += HandlePendingHitStunReady;
        }

        if (healthSystem != null)
        {
            healthSystem.OnDied += HandleHealthDepleted;
        }

        if (switchManager != null)
        {
            switchManager.OnPartnerRecalled += HandlePartnerRecalledControl;
            switchManager.OnPartnerDeployedStarted += HandlePartnerDeployedControl;
        }
    }

    private void OnDisable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleActionInterrupted;
            CombatInputBuffer.Instance.OnPendingHitStunReady -= HandlePendingHitStunReady;
        }

        if (healthSystem != null)
        {
            healthSystem.OnDied -= HandleHealthDepleted;
        }

        if (switchManager != null)
        {
            switchManager.OnPartnerRecalled -= HandlePartnerRecalledControl;
            switchManager.OnPartnerDeployedStarted -= HandlePartnerDeployedControl;
        }
    }

    private void HandlePartnerRecalledControl()
    {
        // 收回時切換操控角色至諾拉（同時清空瞄準拋物線）
        isPartnerControlling = true;
        isAimingThrow = false;
        if (trajectoryLine != null && trajectoryLine.gameObject.activeSelf)
        {
            trajectoryLine.HideLine();
        }
    }

    private void HandlePartnerDeployedControl()
    {
        isPartnerControlling = false;
    }

    private void Update()
    {
        if (IsDead) return;

        // 暫停期間不保留預輸入，也不處理戰鬥輸入
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        // 受擊硬直期間不能行動
        if (hitStunTimer > 0f)
        {
            hitStunTimer -= Time.deltaTime;
            return;
        }

        // 02 規則：共用切換硬直（0.1s）期間不處理新的戰鬥輸入
        if (IsSwitchStunned)
        {
            return;
        }

        // 滑步/衝刺位移進行中：位移照常跑完，結束後才結算待處理硬直
        if (isDashing)
        {
            dashTimer -= Time.deltaTime;
            if (dashTimer <= 0f)
            {
                isDashing = false;
                CombatInputBuffer.Instance?.NotifyDashFinished();
            }
            return;
        }

        // 1. 面向滑鼠
        HandleFacing();

        // 2. 地面檢測與土狼時間
        if (groundCheck != null)
        {
            isGrounded = Physics2D.OverlapCircle(groundCheck.position, 0.2f, groundLayer);
        }

        if (isGrounded)
        {
            coyoteTimeCounter = coyoteTime;
            canDoubleJump = true;
        }
        else
        {
            coyoteTimeCounter -= Time.deltaTime;
        }

        // 3. 跳躍緩衝計時
        if (jumpBufferCounter > 0f)
        {
            jumpBufferCounter -= Time.deltaTime;
        }

        // 4. 收集同一幀指令並依 00 優先級處理
        ProcessFrameCommands();

        // 5. 若有緩衝指令且當前不在行動中，嘗試執行
        TryExecuteBufferedCommand();

        // 6. 跳躍與模式輸入
        HandleJumping();

        GameControlState currentState = switchManager != null ? switchManager.currentState : GameControlState.Recalled;
        if (currentState == GameControlState.Recalled)
        {
            HandleRecalledCombatInputs();
        }
        else
        {
            if (trajectoryLine != null && trajectoryLine.gameObject.activeSelf)
            {
                trajectoryLine.HideLine();
            }
            isAimingThrow = false;

            bool isPartnerDeploying = partnerController != null && (partnerController.IsBallFlying || partnerController.IsExpandingDeploy);
            if (!isPartnerDeploying)
            {
                HandleDeployedRangedInputs();
            }
        }

        if (isAimingThrow)
        {
            UpdateThrowTrajectory();
        }
    }

    private void FixedUpdate()
    {
        if (IsDead) return;

        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (IsSwitchStunned)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        if (isDashing)
        {
            rb.linearVelocity = new Vector2(dashDirection * currentActiveDashSpeed, 0f);
            return;
        }

        if (attackMoveTimer > 0f)
        {
            attackMoveTimer -= Time.fixedDeltaTime;
            return;
        }

        // Q 回復讀條期間不能移動
        if (isHealing)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        HandleMovement();
    }

    #region 00 總覽：指令收集、優先級與中斷處理

    private void ProcessFrameCommands()
    {
        if (CombatInputBuffer.Instance == null) return;

        frameCommandList.Clear();
        float now = Time.time;
        float moveX = Input.GetAxisRaw("Horizontal");
        GameControlState currentState = switchManager != null ? switchManager.currentState : GameControlState.Recalled;

        if (Input.GetButtonDown("Jump"))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.Jump, now, new Vector2(moveX, 0f)));
        }

        if (Input.GetKeyUp(KeyCode.LeftShift) || Input.GetKeyUp(KeyCode.RightShift))
        {
            if (Mathf.Abs(moveX) > 0.1f)
            {
                frameCommandList.Add(new BufferedCommand(CombatCommandType.Dash, now, new Vector2(moveX, 0f), isChargingDash));
            }
        }

        if (Input.GetKeyDown(KeyCode.R))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.FormationR, now));
        }

        if (Input.GetMouseButtonDown(1))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.RightClick, now));
        }

        if (Input.GetMouseButtonDown(0))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.LeftClick, now));
        }

        if (Input.GetKeyDown(KeyCode.Q))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.HealQ, now));
        }

        if (frameCommandList.Count == 0) return;

        BufferedCommand topCmd = CombatInputBuffer.Instance.SubmitFrameCommands(frameCommandList, currentState);
        if (topCmd.Type == CombatCommandType.None) return;

        bool executedNow = TryExecuteSingleCommand(topCmd, currentState);
        if (!executedNow)
        {
            bool isCooldownCmd = topCmd.Type == CombatCommandType.Dash;
            CombatInputBuffer.Instance.StoreBuffer(topCmd, isCooldownCmd);
        }
    }

    private void TryExecuteBufferedCommand()
    {
        if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.HasBufferedCommand) return;
        if (isHealing || hitStunTimer > 0f || IsSwitchStunned) return;

        BufferedCommand buffered = CombatInputBuffer.Instance.CurrentBuffer;

        if (buffered.Type == CombatCommandType.Jump && coyoteTimeCounter > 0f)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                jumpBufferCounter = jumpBufferTime;
            }
        }
        else if (buffered.Type == CombatCommandType.Dash && !IsDashOnCooldown)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                TriggerDash(buffered.MoveInput.x, buffered.IsChargedDash);
            }
        }
        else if (buffered.Type == CombatCommandType.HealQ && !isHealing)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                TryStartHeal();
            }
        }
    }

    private bool TryExecuteSingleCommand(BufferedCommand cmd, GameControlState currentState)
    {
        switch (cmd.Type)
        {
            case CombatCommandType.Jump:
                jumpBufferCounter = jumpBufferTime;
                CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Jump);
                return true;

            case CombatCommandType.Dash:
                if (IsDashOnCooldown) return false;
                TriggerDash(cmd.MoveInput.x, cmd.IsChargedDash);
                return true;

            case CombatCommandType.HealQ:
                if (isHealing) return false;
                TryStartHeal();
                return true;

            case CombatCommandType.LeftClick:
                if (isHealing)
                {
                    CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.LeftClick);
                }
                return false;

            case CombatCommandType.RightClick:
                if (isHealing)
                {
                    CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.RightClick);
                }
                return false;

            case CombatCommandType.FormationR:
                if (isHealing)
                {
                    CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.FormationR);
                }
                return false;

            default:
                return false;
        }
    }

    private void HandleActionInterrupted(InterruptCause cause)
    {
        if (isHealing)
        {
            CancelHeal();
        }
    }

    private void HandlePendingHitStunReady(float stunDuration)
    {
        hitStunTimer = Mathf.Max(hitStunTimer, stunDuration);
    }

    #endregion

    #region 手感優化：平滑移動與跳躍處理

    private void HandleMovement()
    {
        float targetInput = Input.GetAxisRaw("Horizontal");

        if (isHealing && Mathf.Abs(targetInput) > 0.01f)
        {
            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Move);
            return;
        }

        MovementData currentMoveData = isGrounded ? playerGroundMove : playerAirMove;

        float targetSpeed = targetInput * currentMoveData.maxSpeed;
        float currentSpeedX = rb.linearVelocity.x;

        float accelRate;
        if (Mathf.Abs(targetInput) > 0.01f)
        {
            bool isTurning = (targetInput > 0 && currentSpeedX < 0) || (targetInput < 0 && currentSpeedX > 0);
            accelRate = isTurning ? currentMoveData.turnAcceleration : currentMoveData.acceleration;
        }
        else
        {
            accelRate = currentMoveData.deceleration;
        }

        float newSpeedX = Mathf.MoveTowards(currentSpeedX, targetSpeed, accelRate * Time.deltaTime);
        rb.linearVelocity = new Vector2(newSpeedX, rb.linearVelocity.y);
    }

    private float CalculateFixedJumpVelocity()
    {
        if (!useScreenHeightJump || Camera.main == null || !Camera.main.orthographic)
        {
            return fallbackJumpForce;
        }

        float screenWorldHeight = Camera.main.orthographicSize * 2f;
        float targetJumpHeight = screenWorldHeight * screenHeightJumpRatio; // 畫面高 1/5
        float gravity = Mathf.Abs(Physics2D.gravity.y * rb.gravityScale);

        if (gravity <= 0.01f) return fallbackJumpForce;
        return Mathf.Sqrt(2f * gravity * targetJumpHeight);
    }

    private void HandleJumping()
    {
        if (jumpBufferCounter > 0f && coyoteTimeCounter > 0f)
        {
            float jumpVel = CalculateFixedJumpVelocity();
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, jumpVel);
            jumpBufferCounter = 0f;
            coyoteTimeCounter = 0f;
        }
        else if (jumpBufferCounter > 0f && canDoubleJump && switchManager != null && switchManager.currentState == GameControlState.Recalled)
        {
            if (partnerController != null && !partnerController.IsDisabled)
            {
                rb.linearVelocity = new Vector2(rb.linearVelocity.x, doubleJumpForce);
                canDoubleJump = false;
                jumpBufferCounter = 0f;
                Debug.Log("<color=cyan>[Recalled] 夥伴噴射二段跳發動！</color>");
            }
        }
    }

    #endregion

    #region Dash 邏輯

    private void TriggerDash(float moveInput, bool isCharged)
    {
        if (IsDashOnCooldown) return;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Dash);

        isDashing = true;
        // 滑步無無敵幀：不開啟任何無敵旗標
        CooldownManager.Instance?.StartCooldown(DashCooldownKey, dashCooldown);

        float facingDir = isFacingRight ? 1f : -1f;
        float inputDir = Mathf.Sign(moveInput);
        float baseSlideSpeed = slideDistance / Mathf.Max(0.01f, dashDuration); // 3.2 unit / 0.2s = 16 unit/s

        if (Mathf.Approximately(inputDir, facingDir))
        {
            dashDirection = facingDir;
            currentActiveDashSpeed = isCharged ? chargeDashSpeed : baseSlideSpeed;
            dashTimer = isCharged ? chargeDashDuration : dashDuration;
        }
        else
        {
            dashDirection = inputDir;
            currentActiveDashSpeed = isCharged ? chargeDashSpeed : backstepSpeed;
            dashTimer = dashDuration;
        }
    }

    /// <summary>
    /// 連段小位移（0.5 unit），不觸發行動中斷通知，保持連段不中斷
    /// </summary>
    public void TriggerComboStepImpulse(Vector2 aimDirection)
    {
        if (isDashing || isHealing || IsHitStunned || IsSwitchStunned) return;

        float dirX = Mathf.Abs(aimDirection.x) > 0.05f
            ? Mathf.Sign(aimDirection.x)
            : (isFacingRight ? 1f : -1f);

        float stepSpeed = comboStepDistance / Mathf.Max(0.01f, comboStepDuration);
        rb.linearVelocity = new Vector2(dirX * stepSpeed, rb.linearVelocity.y);
        attackMoveTimer = comboStepDuration;
    }

    #endregion

    #region 近戰招式組 (Recalled)

    private void HandleRecalledCombatInputs()
    {
        if (Time.time - lastComboTime > comboResetDelay)
        {
            comboStep = 0;
        }

        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
        {
            shiftHoldTimer += Time.deltaTime;
            if (shiftHoldTimer >= chargeThreshold && !isChargingDash)
            {
                isChargingDash = true;
            }
        }

        if (Input.GetKeyUp(KeyCode.LeftShift) || Input.GetKeyUp(KeyCode.RightShift))
        {
            shiftHoldTimer = 0f;
            isChargingDash = false;
        }

        if (Input.GetMouseButtonDown(0))
        {
            if (Input.GetKey(KeyCode.W))
            {
                PerformUpwardAttack();
            }
            else if (!isGrounded && Input.GetKey(KeyCode.S))
            {
                PerformDownwardAttack();
            }
            else
            {
                PerformNormalMeleeAttack();
            }
        }

        if (Input.GetKeyDown(parryKey))
        {
            PerformParry();
        }

        if (Input.GetMouseButtonDown(1))
        {
            isAimingThrow = true;
        }
        else if (Input.GetMouseButtonUp(1))
        {
            if (isAimingThrow)
            {
                ThrowPartner();
                isAimingThrow = false;
                if (trajectoryLine != null) trajectoryLine.HideLine();
            }
        }
    }

    private void PerformUpwardAttack()
    {
        float facingDir = isFacingRight ? 1f : -1f;
        float jumpVel = CalculateFixedJumpVelocity();
        rb.linearVelocity = new Vector2(facingDir * 8f, jumpVel * 0.95f);
        attackMoveTimer = 0.15f;
        ExecuteHitDetection(1.2f, "上跳攻擊");
    }

    private void PerformDownwardAttack()
    {
        float jumpVel = CalculateFixedJumpVelocity();
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, -jumpVel * 1.4f);
        attackMoveTimer = 0.2f;
        ExecuteHitDetection(1.5f, "下壓攻擊");
    }

    private void PerformNormalMeleeAttack()
    {
        lastComboTime = Time.time;
        comboStep++;

        if (comboStep > 4) comboStep = 1;

        float facingDir = isFacingRight ? 1f : -1f;
        rb.linearVelocity = new Vector2(facingDir * comboForwardImpulse * comboStep, rb.linearVelocity.y);
        ExecuteHitDetection(1.0f + (comboStep * 0.2f), $"棺槨第 {comboStep} 擊");
    }

    private void ExecuteHitDetection(float damageMultiplier, string attackName)
    {
        if (attackPoint == null) return;
        Collider2D[] hitEnemies = Physics2D.OverlapCircleAll(attackPoint.position, attackRange, enemyLayer);
        Vector2 hitDir = isFacingRight ? Vector2.right : Vector2.left;

        foreach (Collider2D enemy in hitEnemies)
        {
            CombatHitInfo hitInfo = new CombatHitInfo(
                damage: baseMeleeDamage * damageMultiplier,
                poiseDamage: baseMeleePoiseDamage * damageMultiplier,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.PlayerMelee,
                attacker: gameObject,
                hitDirection: hitDir,
                canBeParried: false
            );

            CombatHitUtility.SendHit(enemy.gameObject, hitInfo);
            Debug.Log($"<color=yellow>[Hit!] {attackName} 命中目標：{enemy.name}</color>");
        }
    }

    private void PerformParry()
    {
        if (partnerController != null && !partnerController.IsDisabled)
        {
            partnerController.TriggerParry();

            if (Tether.Core.CameraShakeAndTilt.Instance != null)
            {
                Tether.Core.CameraShakeAndTilt.Instance.TriggerParryTilt(5f, 0.15f);
            }

            Debug.Log("<color=cyan>[Player] 發動招架 (Parry)！</color>");
        }
    }

    private void UpdateThrowTrajectory()
    {
        if (trajectoryLine == null) return;

        Vector3 mouseWorldPos = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        mouseWorldPos.z = 0f;

        Vector3 startPos = transform.position;
        Vector2 throwDirection = (mouseWorldPos - startPos).normalized;
        Vector2 startingVelocity = throwDirection * throwForce;

        trajectoryLine.RenderLine(startPos, startingVelocity, partnerGravityScale);
    }

    private void ThrowPartner()
    {
        if (switchManager == null || partnerController == null || partnerController.IsDisabled) return;

        Vector3 mouseWorldPos = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        mouseWorldPos.z = 0f;

        Vector2 throwDirection = (mouseWorldPos - transform.position).normalized;
        Vector2 throwVelocity = throwDirection * throwForce;

        switchManager.ToggleState();

        if (partnerTransform != null)
        {
            partnerTransform.position = transform.position;
            Rigidbody2D partnerRb = partnerTransform.GetComponent<Rigidbody2D>();
            if (partnerRb != null)
            {
                partnerRb.gravityScale = partnerGravityScale;
                partnerRb.linearVelocity = throwVelocity;
            }
        }

        Debug.Log("<color=orange>[Player] 沿著拋物線投擲出夥伴！</color>");
    }

    #endregion

    #region 遠程與資源 (Deployed)

    private void HandleDeployedRangedInputs()
    {
        if (playerShooting != null && playerShooting.CurrentFormationState == Tether.Player.FormationState.Ready)
        {
            return;
        }

        if (Input.GetMouseButton(0))
        {
            if (Time.time >= nextPrimaryFireTime)
            {
                ShootPrimaryBullet();
                nextPrimaryFireTime = Time.time + primaryFireRate;
            }
        }

        if (Input.GetMouseButtonDown(1))
        {
            if (Time.time >= nextUtilityFireTime)
            {
                ShootUtilityBulletToPartner();
                nextUtilityFireTime = Time.time + utilityFireRate;
            }
        }
    }

    private void ShootPrimaryBullet()
    {
        if (primaryBulletPrefab == null || firePoint == null) return;
        Vector3 mousePos = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        Vector2 fireDirection = (mousePos - firePoint.position).normalized;

        GameObject bulletObj = Instantiate(primaryBulletPrefab, firePoint.position, Quaternion.identity);
        Bullet bullet = bulletObj.GetComponent<Bullet>();
        if (bullet != null) bullet.Initialize(fireDirection, GetComponent<Collider2D>());

        if (partnerController != null) partnerController.TriggerCoopAttack();
    }

    private void ShootUtilityBulletToPartner()
    {
        if (utilityBulletPrefab == null || firePoint == null || partnerTransform == null) return;
        Vector2 directionToPartner = (partnerTransform.position - firePoint.position).normalized;

        GameObject bulletObj = Instantiate(utilityBulletPrefab, firePoint.position, Quaternion.identity);
        Bullet bullet = bulletObj.GetComponent<Bullet>();
        if (bullet != null) bullet.Initialize(directionToPartner, GetComponent<Collider2D>());

        if (partnerController != null) partnerController.TriggerCoopAttack();
    }

    #endregion

    #region 受到攻擊、死亡與喝水自我治療

    public bool IsAlive => !IsDead;

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (IsDead) return;

        // 01 規則：若處於 0.3s 完美格擋窗口且該攻擊可被格擋，則免疫傷害與硬直
        if (hitInfo.CanBeParried && switchManager != null && switchManager.IsParryActive)
        {
            Debug.Log("<color=cyan>[Parry!] 成功格擋敵方攻擊，免疫本次傷害與硬直！</color>");
            return;
        }

        TakeDamageFromEnemy(hitInfo.Damage, hitInfo.HitStunDuration);
    }

    public void TakeDamageFromEnemy(float damage, float customStunDuration = -1f)
    {
        if (IsDead) return;

        float stunToApply = customStunDuration >= 0f ? customStunDuration : defaultHitStunDuration;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.TakeDamage);

        if (healthSystem != null)
        {
            healthSystem.TakeDamage(damage);
        }

        Debug.Log($"<color=orange>[Player] 主角受到 {damage} 點傷害，剩餘血量：{CurrentHealth}</color>");

        if (IsDead) return;

        if (isDashing)
        {
            CombatInputBuffer.Instance?.RegisterHitDuringDash(stunToApply);
        }
        else if (stunToApply > 0f)
        {
            hitStunTimer = Mathf.Max(hitStunTimer, stunToApply);
        }
    }

    private void HandleHealthDepleted()
    {
        if (isHealing)
        {
            CancelHeal();
        }

        StatusEffectSystem statusSystem = GetComponent<StatusEffectSystem>();
        if (statusSystem != null)
        {
            statusSystem.ClearAllEffectsOnDeath();
        }

        Debug.Log("<color=red>[Player] 主角血量歸零，觸發死亡！</color>");
    }

    private void TryStartHeal()
    {
        if (healthSystem == null) return;

        if (healthSystem.CurrentHealCharges <= 0)
        {
            Debug.Log("[Player] 治療藥水已用盡！");
            return;
        }

        if (healthSystem.CurrentHealth >= healthSystem.MaxHealth)
        {
            Debug.Log("[Player] 血量已滿，無需治療！");
            return;
        }

        if (isHealing) return;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.HealQ);
        healCoroutine = StartCoroutine(HealRoutine());
    }

    private IEnumerator HealRoutine()
    {
        isHealing = true;
        Debug.Log("[Player] 開始喝水讀條 (2 秒)...");

        float healDuration = 2.0f;
        float timer = 0f;

        while (timer < healDuration)
        {
            timer += Time.deltaTime;
            yield return null;
        }

        float actualHealAmount = healthSystem != null ? healthSystem.CompleteHealCharge() : 0f;
        Debug.Log($"<color=green>[Player] 喝水完成！恢復 {actualHealAmount} HP，當前血量：{CurrentHealth}，剩餘藥水：{healthSystem?.CurrentHealCharges}</color>");

        isHealing = false;
        healCoroutine = null;
    }

    private void CancelHeal()
    {
        if (healCoroutine != null)
        {
            StopCoroutine(healCoroutine);
            healCoroutine = null;
        }
        isHealing = false;
        Debug.Log("<color=yellow>[Player] 喝水動作被中斷！</color>");
    }

    #endregion

    #region 通用與 Gizmos

    private void HandleFacing()
    {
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

    private void OnDrawGizmosSelected()
    {
        if (groundCheck != null)
        {
            Gizmos.color = isGrounded ? Color.green : Color.red;
            Gizmos.DrawWireSphere(groundCheck.position, 0.2f);
        }

        if (attackPoint != null)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(attackPoint.position, attackRange);
        }
    }
    #endregion
}