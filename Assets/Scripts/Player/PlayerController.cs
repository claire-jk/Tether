using System;
using System.Collections;
using System.Collections.Generic;
using Tether.Boss;
using Tether.Core;
using UnityEngine;

public class PlayerController : MonoBehaviour, IDamageable
{
    [Header("核心引用")]
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private PartnerController partnerController;
    [SerializeField] private Transform partnerTransform;
    [SerializeField] private HealthSystem healthSystem;
    [SerializeField] private SpriteRenderer playerSpriteRenderer;

    [Header("06 配置系統與休息點限制")]
    [SerializeField] private LoadoutConfig activeLoadout;
    [SerializeField] private InventoryData inventoryData;
    [SerializeField] private MonoBehaviour restPointProviderBehaviour; // 可掛實作 IRestPointProvider 的元件
    [SerializeField] private bool isAtRestPoint = false;              // 若未指定 IRestPointProvider，可用此旗標測試是否在休息點
    [SerializeField] private float defaultRecallInvincibleTime = 0.2f; // 06 收回無敵預設秒數（由追憶配置覆寫）

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("開發版 GM 測試用（僅 Editor / Development Build 生效）")]
    [SerializeField] private bool gmBypassRestPointAndUnlock = false; // 開發版 GM 測試用：允許隨處換裝與忽略未解鎖限制
#endif

    [Header("1.1 受擊無敵與閃爍表現")]
    [SerializeField] private float damageInvincibleDuration = 1.0f;   // 受擊無敵時間（預設 1 秒）
    [SerializeField] private float invincibleBlinkInterval = 0.08f;   // 無敵閃爍間隔（秒）
    [SerializeField] private float blinkMinAlpha = 0.25f;             // 閃爍時的最低透明度

    [Header("24 玩家端互動：強制拉扯、暈眩、障礙物推動與貼牆無敵")]
    [SerializeField] private LayerMask wallAndObstacleMask = ~0;
    [SerializeField] private float wallCheckDistance = 0.25f;
    [SerializeField] private float obstaclePushForce = 12f;
    [SerializeField] private float obstaclePushCheckRadius = 0.65f;
    [SerializeField] private float wallPinInvincibleDuration = 1.0f;

    public bool IsAtRestPoint =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmBypassRestPointAndUnlock ||
#endif
        (restPointProviderBehaviour is IRestPointProvider provider
            ? provider.IsAtRestPoint
            : isAtRestPoint);

    public LoadoutConfig ActiveLoadout => activeLoadout;
    public InventoryData Inventory => inventoryData;
    public bool IsDamageInvincible => damageInvincibleTimer > 0f;
    public bool IsRecallInvincibleActive => recallInvincibleTimer > 0f;
    public bool IsInvincible => IsDamageInvincible || IsRecallInvincibleActive;
    public bool HasUpwardSlashUnlocked =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmBypassRestPointAndUnlock ||
#endif
        (inventoryData != null && inventoryData.UpwardSlashUnlocked);
    public bool HasDownwardDiveUnlocked =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmBypassRestPointAndUnlock ||
#endif
        (inventoryData != null && inventoryData.DownwardDiveUnlocked);

    public event Action<LoadoutConfig> OnLoadoutChanged;
    public event Action<bool> OnChargeDashReadyChanged;

    [Header("基礎移動手感參數 (企劃第 1 項)")]
    [SerializeField] private MovementData playerGroundMove = new MovementData(5f, 60f, 80f, 120f);
    [SerializeField] private MovementData playerAirMove = new MovementData(5f, 30f, 10f, 60f);

    [Header("跳躍手感參數 (固定跳高 = 畫面高 1/5)")]
    [SerializeField] private bool useScreenHeightJump = true;
    [SerializeField] private float screenHeightJumpRatio = 0.2f; // 畫面高 1/5
    [SerializeField] private float fallbackJumpForce = 12f;
    [SerializeField] private float doubleJumpForce = 10f;
    [Tooltip("跳躍時的重力倍率。越大起落越快、越有重量；跳躍高度不變")]
    [SerializeField, Min(0.1f)] private float jumpGravityScale = 2.5f;
    [Tooltip("下落時重力再乘上的倍率（1 = 上升和下落一樣快）")]
    [SerializeField, Min(1f)] private float fallGravityMultiplier = 1.3f;
    [Tooltip("最快下落速度（unit/秒）")]
    [SerializeField, Min(1f)] private float maxFallSpeed = 18f;
    [Tooltip("起跳後先等速上升的時間（秒），之後才開始減速；跳躍高度不變。越長起跳越平緩，0 = 一離地就減速")]
    [SerializeField, Range(0f, 0.3f)] private float jumpRiseHoldTime = 0.15f;
    [SerializeField] private float coyoteTime = 0.1f;
    [SerializeField] private float jumpBufferTime = 0.15f;
    [SerializeField] private Transform groundCheck;
    [SerializeField] private LayerMask groundLayer;

    [Header("5.2 二段跳破壞物件設定")]
    [SerializeField] private float doubleJumpBreakRadius = 0.85f;

    [Header("Dash 與 滑步 (衝刺速度 16 / 蓄力後按住 Shift 持續超級衝＝移動速度 × 1.357 / 沒按方向不衝刺)")]
    [SerializeField] private float slideDistance = 3.2f;       // 滑步參考距離 3.2 unit
    [SerializeField] private float normalDashSpeed = 16f;      // 5.1 規格：衝刺速度統一為 16 unit/s
    [SerializeField] private float dashDuration = 0.2f;        // 普通衝刺時長 0.2s
    [Tooltip("佩妮洛普朝面向方向滑步的速度（距離＝速度 × dashDuration，12 × 0.2 = 2.4）")]
    [SerializeField] private float penelopeSlideSpeed = 12f;
    [Tooltip("佩妮洛普背向滑步（和滑鼠面向相反）的速度（10 × 0.2 = 2.0）")]
    [SerializeField] private float penelopeBackSlideSpeed = 10f;
    [Tooltip("超級衝（蓄力衝刺）的速度＝防禦模式地面移動速度 × 此倍率（7 × 1.357 ≈ 9.5）")]
    [SerializeField] private float chargeDashSpeedMultiplier = 1.357f;
    [Tooltip("超級衝的最短時間；之後按住 Shift 就一直持續，放開才停")]
    [SerializeField] private float chargeDashDuration = 0.35f;
    [SerializeField] private float dashCooldown = 0.8f;        // 冷卻 0.8s
    [SerializeField] private float chargeThreshold = 0.4f;     // 長按逾 0.4s 完成蓄力

    [Header("5.1 蓄力完成提示（程式與美術對接）")]
    [SerializeField] private bool logChargeReadyDebug = true;
    [SerializeField] private bool tintSpriteOnChargeReady = true;
    [SerializeField] private Color chargeReadyTintColor = new Color(1f, 0.92f, 0.35f, 1f);

    [Header("05 移動技能撞擊與機制破壞設定（僅防禦模式生效）")]
    [SerializeField] private float dashImpactDamage = 5f;        // 移動技能打敵人 5 傷
    [SerializeField] private float dashImpactPoiseDamage = 0f;   // 不削韌 (0)
    [SerializeField] private float dashHitCheckRadius = 0.75f;
    [SerializeField] private LayerMask dashDestructibleLayer = ~0;

    [Header("連段小位移 (0.5 unit 不斷連段)")]
    [SerializeField] private float comboStepDistance = 0.5f;   // 每次連段位移 0.5 unit
    [SerializeField] private float comboStepDuration = 0.08f;  // 小位移持續時間

    [Header("撞擊判定圖層")]
    [SerializeField] private LayerMask enemyLayer;

    [Header("機體資源與血量（已由 HealthSystem 統籌）")]
    [SerializeField] private float defaultHitStunDuration = 0.2f; // 01 預設受擊硬直 0.2s

    [Header("6.2 收回無敵可辨識表現（程式與美術對接）")]
    [SerializeField] private bool tintSpriteOnRecallInvincible = true;
    [SerializeField] private Color recallInvincibleTintColor = new Color(0.65f, 0.92f, 1f, 1f);
    [SerializeField] private GameObject recallInvincibleVfxRoot; // 美術可掛載收回無敵特效物件

    // 喝水、受擊硬直、暈眩、強制拉扯、無敵計時與操控交接狀態變數
    [SerializeField] private float healDuration = 2.0f;
    private bool isHealing = false;
    private float healTimer = 0f;
    private bool isPartnerControlling = false;
    private float hitStunTimer = 0f;
    private float stunTimer = 0f;
    private float recallInvincibleTimer = 0f;
    private float damageInvincibleTimer = 0f;
    private float blinkTimer = 0f;
    private bool blinkDimmed = false;
    private Coroutine healCoroutine;

    // 強制拉扯狀態
    private bool isForcedPullActive = false;
    private Vector2 forcedPullVelocity = Vector2.zero;
    private float forcedPullTimer = 0f;
    private float forcedPullStopDistance = 1.5f;
    private Transform forcedPullAnchor;

    private const string DashCooldownKey = "Player_Dash";

    public float MaxHealth => healthSystem != null ? healthSystem.MaxHealth : 100f;
    public float CurrentHealth => healthSystem != null ? healthSystem.CurrentHealth : 100f;
    public bool IsDead => healthSystem != null && healthSystem.IsDead;
    public bool IsGrounded => isGrounded;
    public bool IsStunned => stunTimer > 0f;
    public bool IsHitStunned => hitStunTimer > 0f || stunTimer > 0f;
    public bool IsForcedPulling => isForcedPullActive;
    public bool IsPartnerControlling => isPartnerControlling;
    public bool IsHealing => isHealing;
    public int RemainingHealCharges => healthSystem != null ? healthSystem.CurrentHealCharges : 0;
    public float HealCastProgress => isHealing && healDuration > 0.0001f
        ? Mathf.Clamp01(healTimer / healDuration)
        : 0f;
    public bool IsFacingRight => isFacingRight;
    public int LastMoveDirection => lastMoveDirection;
    public bool IsChargeDashReady => isChargingDash;

    // 以下供角色外觀讀取，不影響操作邏輯
    public bool IsDashing => isDashing;
    /// <summary>超級衝（蓄力衝刺）進行中：按住 Shift 會一直持續。</summary>
    public bool IsChargedDashing => isDashing && isCurrentDashCharged;
    public float DashDirectionX => dashDirection;
    public bool IsInDoubleJump => isInDoubleJumpWindow;
    public float ComboStepVelocityX => attackMoveTimer > 0f ? comboStepSpeed : 0f;
    public LayerMask GroundLayer => groundLayer;

    public bool IsInAttackMode => attackMoveTimer > 0f
        || (playerShooting != null && playerShooting.IsComboActiveOrInRetention);
    public float ChargeProgress => chargeThreshold > 0.0001f
        ? Mathf.Clamp01(shiftHoldTimer / chargeThreshold)
        : (isChargingDash ? 1f : 0f);

    // 內部物理與狀態變數
    private Rigidbody2D rb;
    private bool isGrounded;
    private bool isFacingRight = true;
    private int lastMoveDirection = 1;
    private bool canDoubleJump;
    private bool isInDoubleJumpWindow;
    private readonly HashSet<GameObject> doubleJumpBrokenTargets = new HashSet<GameObject>();

    // 手感優化內部計時器
    private float coyoteTimeCounter;
    private float jumpBufferCounter;

    // 起跳等速上升：剩餘的物理步數與上升速度
    private int jumpRiseHoldSteps;
    private float jumpRiseSpeed;

    // Dash 內部狀態
    private bool isDashing;
    private bool isCurrentDashCharged;
    private bool hasDashedInAir;
    private float dashTimer;
    private float dashDirection;
    private float currentActiveDashSpeed;
    private float shiftHoldTimer;
    private bool isChargingDash;
    private bool releaseDashOnCurrentFrame;
    private bool releaseChargedDashOnCurrentFrame;
    private float releaseDashDirX;
    private readonly HashSet<GameObject> dashDamagedTargets = new HashSet<GameObject>();

    // 超級衝：連續幾個物理步幾乎沒有前進就視為撞牆
    private const int SuperDashBlockedStepLimit = 3;
    private int superDashBlockedSteps;
    private float superDashLastX;
    private bool superDashNeedsShiftRelease;   // 結束後要先放開 Shift 才能重新蓄力

    // 攻擊小位移內部狀態
    private float attackMoveTimer;
    private float comboStepSpeed;

    private Tether.Player.PlayerShooting playerShooting;
    private readonly List<BufferedCommand> frameCommandList = new List<BufferedCommand>();

    /// <summary>防禦模式（操控諾拉）的地面移動速度，即超級衝的「原速」。</summary>
    private float DefenseGroundSpeed => partnerController != null
        ? partnerController.GetCurrentMovementData(true, true).maxSpeed
        : playerGroundMove.maxSpeed;

    private bool IsDashOnCooldown => CooldownManager.Instance != null && CooldownManager.Instance.IsOnCooldown(DashCooldownKey);
    private bool IsSwitchStunned => switchManager != null && switchManager.IsSwitchStunned;
    private bool IsSwitchOnCooldown => switchManager != null && switchManager.IsSwitchOnCooldown;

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
        if (playerSpriteRenderer == null)
        {
            playerSpriteRenderer = GetComponent<SpriteRenderer>();
            if (playerSpriteRenderer == null)
            {
                playerSpriteRenderer = GetComponentInChildren<SpriteRenderer>();
            }
        }
        lastMoveDirection = transform.localScale.x < 0f ? -1 : 1;
        isFacingRight = lastMoveDirection > 0;
    }

    private void Start()
    {
        if (activeLoadout != null)
        {
            ApplyLoadoutEffects(activeLoadout);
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

        StopForcedPull();
        EndDoubleJumpWindow();
        SetChargeDashReady(false);
        SetSpriteAlpha(1f);
        blinkDimmed = false;
        blinkTimer = 0f;
    }

    public bool IsToolUnlocked(WeaponConfig tool)
    {
        if (tool == null || inventoryData == null) return true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (gmBypassRestPointAndUnlock) return true;
#endif
        return inventoryData.HasAmmo(tool);
    }

    public bool IsRemembranceUnlocked(RemembranceConfig remembrance)
    {
        if (remembrance == null || inventoryData == null) return true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (gmBypassRestPointAndUnlock) return true;
#endif
        return inventoryData.HasRemembrance(remembrance);
    }

    private bool ValidateLoadoutUnlocked(LoadoutConfig loadout)
    {
        if (loadout == null || inventoryData == null) return true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (gmBypassRestPointAndUnlock) return true;
#endif

        for (int i = 0; i < LoadoutConfig.ToolSlotCount; i++)
        {
            WeaponConfig tool = loadout.GetToolByIndex(i);
            if (tool != null && !inventoryData.HasAmmo(tool))
            {
                Debug.LogWarning($"<color=yellow>[Loadout] 尚未取得屍鍛工具：{tool.weaponId}（{tool.name}），無法裝備！</color>");
                return false;
            }
        }

        RemembranceConfig rem = loadout.GetEquippedRemembrance();
        if (rem != null && !inventoryData.HasRemembrance(rem))
        {
            Debug.LogWarning($"<color=yellow>[Loadout] 尚未取得追憶：{rem.remembranceId}（{rem.name}），無法裝備！</color>");
            return false;
        }

        return true;
    }

    public bool TryEquipLoadout(LoadoutConfig newLoadout)
    {
        if (newLoadout == null) return false;

        if (!IsAtRestPoint)
        {
            Debug.LogWarning("<color=yellow>[Loadout] 只能在休息點更換屍鍛工具與追憶配置，戰鬥中無法更換！</color>");
            return false;
        }

        if (!ValidateLoadoutUnlocked(newLoadout))
        {
            return false;
        }

        bool appliedSuccess = newLoadout.TryApplyAtRestPoint(true, applied =>
        {
            activeLoadout = applied;
            ApplyLoadoutEffects(applied);
            OnLoadoutChanged?.Invoke(applied);
        });

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "06_Loadout",
            "TryEquipLoadout",
            $"Loadout={newLoadout.name},AtRestPoint={IsAtRestPoint},Success={appliedSuccess}"
        );

        return appliedSuccess;
    }

    public bool TrySetToolSlot(int slotIndex, WeaponConfig newTool)
    {
        if (!IsAtRestPoint)
        {
            Debug.LogWarning("<color=yellow>[Loadout] 只能在休息點內切換屍鍛工具！</color>");
            return false;
        }

        if (newTool != null && !IsToolUnlocked(newTool))
        {
            Debug.LogWarning($"<color=yellow>[Loadout] 尚未取得屍鍛工具：{newTool.weaponId}（{newTool.name}）！</color>");
            return false;
        }

        LoadoutConfig workingConfig = activeLoadout != null
            ? activeLoadout.CreateRuntimeClone()
            : ScriptableObject.CreateInstance<LoadoutConfig>();

        workingConfig.SetToolByIndex(slotIndex, newTool);
        return TryEquipLoadout(workingConfig);
    }

    public bool TrySetRemembrance(RemembranceConfig newRemembrance)
    {
        if (!IsAtRestPoint)
        {
            Debug.LogWarning("<color=yellow>[Loadout] 只能在休息點內切換追憶！</color>");
            return false;
        }

        if (newRemembrance != null && !IsRemembranceUnlocked(newRemembrance))
        {
            Debug.LogWarning($"<color=yellow>[Loadout] 尚未取得追憶：{newRemembrance.remembranceId}（{newRemembrance.name}）！</color>");
            return false;
        }

        LoadoutConfig workingConfig = activeLoadout != null
            ? activeLoadout.CreateRuntimeClone()
            : ScriptableObject.CreateInstance<LoadoutConfig>();

        workingConfig.SetEquippedRemembrance(newRemembrance);
        return TryEquipLoadout(workingConfig);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool GmEquipRemembrance(RemembranceConfig targetRemembrance)
    {
        if (targetRemembrance == null) return false;

        LoadoutConfig workingConfig = activeLoadout != null
            ? activeLoadout.CreateRuntimeClone()
            : ScriptableObject.CreateInstance<LoadoutConfig>();

        workingConfig.SetEquippedRemembrance(targetRemembrance);
        activeLoadout = workingConfig;
        ApplyLoadoutEffects(workingConfig);
        OnLoadoutChanged?.Invoke(workingConfig);
        Debug.Log($"<color=magenta>[GM] 已強制裝備追憶：{targetRemembrance.remembranceId}（{targetRemembrance.name}）</color>");
        return true;
    }

    public void SetGmBypassRestPointAndUnlock(bool bypass)
    {
        gmBypassRestPointAndUnlock = bypass;
    }
#endif

    public bool TrySetRemembranceSlot(int slotIndex, RemembranceConfig newRemembrance)
    {
        return TrySetRemembrance(newRemembrance);
    }

    private void ApplyLoadoutEffects(LoadoutConfig applied)
    {
        if (applied == null) return;

        if (playerShooting != null)
        {
            playerShooting.ApplyLoadout(applied, true);
        }

        RemembranceConfig equipped = applied.GetEquippedRemembrance();
        if (partnerController != null && equipped != null)
        {
            partnerController.SendMessage("ApplyRemembranceConfig", equipped, SendMessageOptions.DontRequireReceiver);
        }
    }

    public void SetRestPointState(bool atRestPoint)
    {
        isAtRestPoint = atRestPoint;
    }

    private float GetCurrentRecallInvincibleDuration()
    {
        RemembranceConfig rem = activeLoadout != null ? activeLoadout.GetEquippedRemembrance() : null;
        if (rem != null)
        {
            return Mathf.Max(0f, rem.recallInvincibleTime);
        }

        return Mathf.Max(0f, defaultRecallInvincibleTime);
    }

    private void HandlePartnerRecalledControl()
    {
        isPartnerControlling = true;

        float invincibleDuration = GetCurrentRecallInvincibleDuration();
        if (invincibleDuration > 0f)
        {
            recallInvincibleTimer = Mathf.Max(recallInvincibleTimer, invincibleDuration);
            blinkTimer = 0f;
            blinkDimmed = true;
        }

        RefreshInvincibleVisual();
    }

    private void HandlePartnerDeployedControl()
    {
        isPartnerControlling = false;
    }

    private void SetChargeDashReady(bool ready)
    {
        if (isChargingDash == ready) return;
        isChargingDash = ready;

        if (playerSpriteRenderer != null && tintSpriteOnChargeReady && !IsInvincible)
        {
            playerSpriteRenderer.color = ready ? chargeReadyTintColor : Color.white;
        }

        if (ready && logChargeReadyDebug)
        {
            Debug.Log("<color=yellow>[5.1 ChargeDash] 蓄力已完成！按住 Shift 並按方向即進入超級衝，放開 Shift 停止；沒按方向就放開會取消蓄力。</color>");
        }

        OnChargeDashReadyChanged?.Invoke(ready);
    }

    private void CancelChargeDashState()
    {
        shiftHoldTimer = 0f;
        releaseDashOnCurrentFrame = false;
        releaseChargedDashOnCurrentFrame = false;
        releaseDashDirX = 0f;
        if (isChargingDash)
        {
            SetChargeDashReady(false);
        }
    }

    private void BeginDoubleJumpWindow()
    {
        isInDoubleJumpWindow = true;
        doubleJumpBrokenTargets.Clear();
        EvaluateDoubleJumpDestructibles();
    }

    private void EndDoubleJumpWindow()
    {
        isInDoubleJumpWindow = false;
        doubleJumpBrokenTargets.Clear();
    }

    private void EvaluateDoubleJumpDestructibles()
    {
        if (!isInDoubleJumpWindow) return;

        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, doubleJumpBreakRadius, dashDestructibleLayer);
        foreach (var col in hits)
        {
            if (col == null || col.gameObject == gameObject) continue;
            if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;

            IDestructible destructible = col.GetComponent<IDestructible>() ?? col.GetComponentInParent<IDestructible>();
            if (destructible == null) continue;

            Component destructibleComp = destructible as Component;
            GameObject targetRoot = destructibleComp != null
                ? destructibleComp.gameObject
                : (col.attachedRigidbody != null ? col.attachedRigidbody.gameObject : col.gameObject);

            if (doubleJumpBrokenTargets.Contains(targetRoot)) continue;

            Vector2 hitPoint = col.ClosestPoint(transform.position);
            bool broken = destructible.TryBreak(DestructionSourceFlags.DoubleJump, gameObject, hitPoint);
            if (broken)
            {
                doubleJumpBrokenTargets.Add(targetRoot);
            }
        }
    }

    private void UpdateInvincibleTimersAndBlink()
    {
        bool wasInvincible = IsInvincible;

        if (recallInvincibleTimer > 0f)
        {
            recallInvincibleTimer = Mathf.Max(0f, recallInvincibleTimer - Time.deltaTime);
        }

        if (damageInvincibleTimer > 0f)
        {
            damageInvincibleTimer = Mathf.Max(0f, damageInvincibleTimer - Time.deltaTime);
        }

        if (IsInvincible)
        {
            float interval = Mathf.Max(0.02f, invincibleBlinkInterval);
            blinkTimer += Time.deltaTime;
            if (blinkTimer >= interval)
            {
                blinkTimer = 0f;
                blinkDimmed = !blinkDimmed;
            }
            RefreshInvincibleVisual();
        }
        else if (wasInvincible || blinkDimmed || blinkTimer > 0f || (recallInvincibleVfxRoot != null && recallInvincibleVfxRoot.activeSelf))
        {
            blinkDimmed = false;
            blinkTimer = 0f;
            RefreshInvincibleVisual();
        }
    }

    private void SetSpriteAlpha(float alpha)
    {
        if (playerSpriteRenderer == null) return;
        Color c = playerSpriteRenderer.color;
        if (!Mathf.Approximately(c.a, alpha))
        {
            c.a = alpha;
            playerSpriteRenderer.color = c;
        }
    }

    private bool IsInDefenseRecalledMode()
    {
        return switchManager != null && switchManager.currentState == GameControlState.Recalled;
    }

    /// <summary>地面一定可以；空中只有諾拉能衝刺一次，佩妮洛普不能空中滑步。</summary>
    private bool HasDashAvailable => isGrounded || (IsInDefenseRecalledMode() && !hasDashedInAir);

    private void UpdateChargeDashInput()
    {
        releaseDashOnCurrentFrame = false;
        releaseChargedDashOnCurrentFrame = false;
        releaseDashDirX = 0f;

        if (!IsInDefenseRecalledMode())
        {
            if (shiftHoldTimer > 0f || isChargingDash)
            {
                CancelChargeDashState();
            }
            return;
        }

        bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool shiftReleased = Input.GetKeyUp(KeyCode.LeftShift) || Input.GetKeyUp(KeyCode.RightShift);
        float moveX = Input.GetAxisRaw("Horizontal");
        bool hasHorizontalInput = Mathf.Abs(moveX) > 0.01f;

        if (superDashNeedsShiftRelease)
        {
            if (!shiftHeld) superDashNeedsShiftRelease = false;
            return;
        }

        if (shiftHeld)
        {
            shiftHoldTimer += Time.deltaTime;
            if (!isChargingDash && shiftHoldTimer >= chargeThreshold)
            {
                SetChargeDashReady(true);
            }

            // 蓄力完成且按著方向：不用放開 Shift，直接進入超級衝
            if (isChargingDash && hasHorizontalInput && !IsDashOnCooldown && HasDashAvailable)
            {
                releaseDashOnCurrentFrame = true;
                releaseChargedDashOnCurrentFrame = true;
                releaseDashDirX = Mathf.Sign(moveX);
            }
        }
        else if (!shiftReleased && (shiftHoldTimer > 0f || isChargingDash))
        {
            // 在硬直等不讀輸入的期間放開了 Shift
            CancelChargeDashState();
        }

        if (shiftReleased)
        {
            bool stillHoldingAnyShift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!stillHoldingAnyShift)
            {
                bool isChargedRelease = isChargingDash || shiftHoldTimer >= chargeThreshold;
                if (hasHorizontalInput)
                {
                    releaseDashOnCurrentFrame = true;
                    releaseChargedDashOnCurrentFrame = isChargedRelease;
                    releaseDashDirX = Mathf.Sign(moveX);
                }
                else if (isChargedRelease)
                {
                    Debug.Log("<color=yellow>[5.1 ChargeDash] 蓄力完成後放開 Shift 但未按方向，已取消蓄力且不衝刺。</color>");
                    DevToolsGMAndCsvLogger.Instance?.LogInput("ChargeDash Cancelled (NoDirection)");
                }

                shiftHoldTimer = 0f;
                SetChargeDashReady(false);
            }
        }
    }

    private void Update()
    {
        if (IsDead)
        {
            StopForcedPull();
            EndDoubleJumpWindow();
            SetChargeDashReady(false);
            SetSpriteAlpha(1f);
            return;
        }

        UpdateInvincibleTimersAndBlink();

        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        if (stunTimer > 0f)
        {
            stunTimer = Mathf.Max(0f, stunTimer - Time.deltaTime);
            EndDoubleJumpWindow();
            CancelChargeDashState();
            if (Input.GetKeyDown(KeyCode.E))
            {
                Debug.Log("<color=yellow>[Player] 暈眩中，禁止行動與 E 切換！</color>");
                DevToolsGMAndCsvLogger.Instance?.LogInput("Blocked SwitchE (Stunned)");
            }
            return;
        }

        UpdateLastMoveDirection();

        if (hitStunTimer > 0f)
        {
            EndDoubleJumpWindow();
            hitStunTimer -= Time.deltaTime;
            if (Input.GetKeyDown(KeyCode.E))
            {
                Debug.Log("<color=yellow>[Player] 受擊硬直中，無法執行 E 切換！</color>");
                DevToolsGMAndCsvLogger.Instance?.LogInput("Blocked SwitchE (HitStunned)");
            }
            return;
        }

        if (IsSwitchStunned)
        {
            EndDoubleJumpWindow();
            CancelChargeDashState();
            return;
        }

        // 超級衝結束的那一格繼續往下執行，讓跳躍與 E 立即生效
        if (isDashing && !(isCurrentDashCharged && TryFinishSuperDash()))
        {
            EndDoubleJumpWindow();
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(dashDirection * currentActiveDashSpeed, rb.linearVelocity.y);
            }
            EvaluateDashImpacts();
            dashTimer -= Time.deltaTime;
            if (dashTimer <= 0f && !isCurrentDashCharged)
            {
                isDashing = false;
                isCurrentDashCharged = false;
                dashDamagedTargets.Clear();
                CombatInputBuffer.Instance?.NotifyDashFinished();
            }
            return;
        }

        UpdateChargeDashInput();
        HandleFacing();

        if (groundCheck != null)
        {
            isGrounded = Physics2D.OverlapCircle(groundCheck.position, 0.2f, groundLayer);
        }

        if (isGrounded)
        {
            coyoteTimeCounter = coyoteTime;
            canDoubleJump = true;
            hasDashedInAir = false;
            EndDoubleJumpWindow();
            switchManager?.NotifyLandedOnGround();
        }
        else
        {
            coyoteTimeCounter -= Time.deltaTime;
        }

        if (jumpBufferCounter > 0f)
        {
            jumpBufferCounter -= Time.deltaTime;
        }

        HandleComboStepInputDuringActiveOrRetention();
        ProcessFrameCommands();
        TryExecuteBufferedCommand();
        HandleJumping();
        EvaluateDoubleJumpDestructibles();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (Input.GetKeyDown(KeyCode.K))
        {
            CombatHitInfo testHit = new CombatHitInfo(
                damage: 20f,
                poiseDamage: 10f,
                hitStunDuration: 0.2f,
                sourceType: DamageSourceType.EnemyAttack,
                attacker: gameObject,
                hitDirection: new Vector2(-lastMoveDirection, 0f),
                canBeParried: true,
                hitPosition: transform.position
            );
            CombatHitUtility.SendHit(gameObject, testHit);
        }
#endif
    }

    private void FixedUpdate()
    {
        if (IsDead)
        {
            CancelJumpRiseHold();
            return;
        }

        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        ApplyJumpGravity();

        if (isForcedPullActive)
        {
            StepForcedPullFixed();
            return;
        }

        if (IsStunned)
        {
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            }
            return;
        }

        if (IsSwitchStunned)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        if (isDashing)
        {
            if (isCurrentDashCharged) TrackSuperDashProgress();
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(dashDirection * currentActiveDashSpeed, rb.linearVelocity.y);
            }
            PushObstaclesAlongHorizontal(dashDirection, currentActiveDashSpeed * Time.fixedDeltaTime);
            EvaluateDashImpacts();
            return;
        }

        EvaluateDoubleJumpDestructibles();

        if (attackMoveTimer > 0f)
        {
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(comboStepSpeed, rb.linearVelocity.y);
            }
            PushObstaclesAlongHorizontal(Mathf.Sign(comboStepSpeed), Mathf.Abs(comboStepSpeed) * Time.fixedDeltaTime);
            attackMoveTimer -= Time.fixedDeltaTime;
            return;
        }

        if (isHealing)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        HandleMovement();
        float moveDirX = Input.GetAxisRaw("Horizontal");
        if (Mathf.Abs(moveDirX) > 0.01f)
        {
            PushObstaclesAlongHorizontal(Mathf.Sign(moveDirX), Mathf.Abs(rb.linearVelocity.x) * Time.fixedDeltaTime);
        }
    }

    #region 24 玩家端擴充：強制拉扯、暈眩、起身震退、障礙物推動與貼牆無敵

    public void ApplyForcedPull(Vector2 pullVelocity, float duration = 0.8f, float stopDistance = 1.5f, Transform anchor = null)
    {
        if (IsDead || rb == null) return;

        EndSuperDash("ForcedPull");
        isForcedPullActive = true;
        forcedPullVelocity = pullVelocity;
        forcedPullTimer = Mathf.Max(0.05f, duration);
        forcedPullStopDistance = Mathf.Max(0f, stopDistance);
        forcedPullAnchor = anchor;

        if (isHealing)
        {
            CancelHeal();
        }
        EndDoubleJumpWindow();
        CancelChargeDashState();

        Debug.Log($"<color=purple>[Player] 受到強制拉扯（速度 {pullVelocity}、最長 {forcedPullTimer:F2}s）</color>");
    }

    public void StopForcedPull()
    {
        isForcedPullActive = false;
        forcedPullTimer = 0f;
        forcedPullVelocity = Vector2.zero;
        forcedPullAnchor = null;

        if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        }
    }

    private void StepForcedPullFixed()
    {
        if (rb == null)
        {
            StopForcedPull();
            return;
        }

        forcedPullTimer -= Time.fixedDeltaTime;
        if (forcedPullTimer <= 0f)
        {
            StopForcedPull();
            return;
        }

        Vector2 currentPos = rb.position;
        Vector2 stepVec;

        if (forcedPullAnchor != null)
        {
            Vector2 toAnchor = (Vector2)forcedPullAnchor.position - currentPos;
            float dist = toAnchor.magnitude;
            if (dist <= forcedPullStopDistance + 0.05f)
            {
                StopForcedPull();
                return;
            }
            float speed = forcedPullVelocity.magnitude > 0.01f ? forcedPullVelocity.magnitude : 15f;
            float maxStep = Mathf.Min(speed * Time.fixedDeltaTime, dist - forcedPullStopDistance);
            stepVec = toAnchor.normalized * Mathf.Max(0f, maxStep);
        }
        else
        {
            stepVec = forcedPullVelocity * Time.fixedDeltaTime;
        }

        float stepDist = stepVec.magnitude;
        if (stepDist <= 0.0001f)
        {
            StopForcedPull();
            return;
        }

        Vector2 dir = stepVec / stepDist;
        float allowedDist = ClampDistanceAgainstWall(currentPos, dir, stepDist);
        Vector2 nextPos = currentPos + dir * allowedDist;

        rb.linearVelocity = allowedDist > 0.001f ? (dir * (allowedDist / Time.fixedDeltaTime)) : Vector2.zero;
        rb.MovePosition(nextPos);

        if (allowedDist <= 0.005f)
        {
            StopForcedPull();
        }
    }

    public void ApplyStun(float duration)
    {
        if (IsDead || duration <= 0f) return;

        stunTimer = Mathf.Max(stunTimer, duration);
        EndSuperDash("Stunned");
        isDashing = false;
        isCurrentDashCharged = false;
        StopForcedPull();

        if (isHealing)
        {
            CancelHeal();
        }
        EndDoubleJumpWindow();
        CancelChargeDashState();
        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.TakeDamage);
        CombatInputBuffer.Instance?.ClearBuffer();

        Debug.Log($"<color=red>[Player] 進入暈眩狀態 {duration:F2}s，禁止行動與 E 切換！</color>");
    }

    public void ApplyWakeupShockwavePush(float radius, float pushDistance)
    {
        if (radius <= 0f || pushDistance <= 0f) return;

        Vector2 origin = transform.position;
        Collider2D[] hits = Physics2D.OverlapCircleAll(origin, radius);
        HashSet<Transform> pushed = new HashSet<Transform>();

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null) continue;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

            Transform root = col.attachedRigidbody != null ? col.attachedRigidbody.transform : col.transform;
            if (pushed.Contains(root)) continue;
            pushed.Add(root);

            float dx = root.position.x - origin.x;
            Vector2 dir = Mathf.Abs(dx) > 0.0001f ? new Vector2(Mathf.Sign(dx), 0f) : Vector2.right;
            float safeDist = ClampDistanceAgainstWall(root.position, dir, pushDistance);

            if (col.attachedRigidbody != null && col.attachedRigidbody.bodyType == RigidbodyType2D.Dynamic)
            {
                col.attachedRigidbody.position += dir * safeDist;
            }
            else
            {
                root.position += (Vector3)(dir * safeDist);
            }
        }
    }

    private void PushObstaclesAlongHorizontal(float dirX, float moveAmount)
    {
        if (Mathf.Abs(dirX) <= 0.01f || moveAmount <= 0f) return;

        float signX = Mathf.Sign(dirX);
        Vector2 origin = (Vector2)transform.position + new Vector2(signX * 0.45f, 0f);
        Collider2D[] hits = Physics2D.OverlapCircleAll(origin, obstaclePushCheckRadius);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null || col.isTrigger) continue;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
            if (col.GetComponent<IDamageable>() != null || col.GetComponentInParent<IDamageable>() != null) continue;

            string lowerName = col.gameObject.name.ToLowerInvariant();
            bool isPushableObstacle =
                col.GetComponent<DestructibleProp>() != null ||
                col.GetComponentInParent<DestructibleProp>() != null ||
                lowerName.Contains("obstacle") ||
                lowerName.Contains("box") ||
                lowerName.Contains("crate") ||
                lowerName.Contains("corpse") ||
                lowerName.Contains("屍袋");

            if (!isPushableObstacle) continue;

            Rigidbody2D targetRb = col.attachedRigidbody;
            if (targetRb != null && targetRb.bodyType == RigidbodyType2D.Dynamic)
            {
                float safePush = ClampDistanceAgainstWall(targetRb.position, new Vector2(signX, 0f), Mathf.Max(moveAmount, obstaclePushForce * Time.fixedDeltaTime));
                targetRb.position += new Vector2(signX * safePush, 0f);
            }
            else
            {
                float safePush = ClampDistanceAgainstWall(col.transform.position, new Vector2(signX, 0f), Mathf.Max(moveAmount, obstaclePushForce * Time.fixedDeltaTime));
                col.transform.position += new Vector3(signX * safePush, 0f, 0f);
            }
        }
    }

    private bool IsPinnedAgainstWall(Vector2 pushDirection)
    {
        Vector2 dir = pushDirection.sqrMagnitude > 0.0001f ? pushDirection.normalized : new Vector2(-lastMoveDirection, 0f);
        RaycastHit2D[] hits = Physics2D.RaycastAll(transform.position, dir, wallCheckDistance, wallAndObstacleMask);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
            if (col.GetComponent<IDamageable>() != null || col.GetComponentInParent<IDamageable>() != null) continue;
            return true;
        }

        return false;
    }

    private float ClampDistanceAgainstWall(Vector2 fromPos, Vector2 dir, float desiredDistance)
    {
        if (desiredDistance <= 0f) return 0f;

        RaycastHit2D[] hits = Physics2D.RaycastAll(fromPos, dir, desiredDistance + wallCheckDistance, wallAndObstacleMask);
        float allowed = desiredDistance;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
            if (col.GetComponent<IDamageable>() != null || col.GetComponentInParent<IDamageable>() != null) continue;

            float safe = Mathf.Max(0f, hits[i].distance - wallCheckDistance);
            if (safe < allowed)
            {
                allowed = safe;
            }
        }

        return allowed;
    }

    private void GrantDamageInvulnerability(float duration, string reason)
    {
        float dur = Mathf.Max(0f, duration);
        if (dur <= 0f) return;

        damageInvincibleTimer = Mathf.Max(damageInvincibleTimer, dur);
        blinkTimer = 0f;
        blinkDimmed = true;
        SetSpriteAlpha(Mathf.Clamp01(blinkMinAlpha));
        DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "DamageInvincibleGranted", $"Reason={reason},Duration={dur:F2}s");
        Debug.Log($"<color=cyan>[Player] 啟動受擊無敵 {dur:F2}s（原因：{reason}）</color>");
    }

    #endregion

    #region 00 總覽：指令收集、優先級與中斷處理

    private void ProcessFrameCommands()
    {
        if (CombatInputBuffer.Instance == null) return;
        if (IsStunned) return;

        frameCommandList.Clear();
        float now = Time.time;
        float moveX = Input.GetAxisRaw("Horizontal");
        GameControlState currentState = switchManager != null ? switchManager.currentState : GameControlState.Recalled;

        if (Input.GetButtonDown("Jump"))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.Jump, now, new Vector2(moveX, 0f)));
        }

        bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool shiftJustPressed = Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift);
        bool dirJustPressed = Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.D)
                              || Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow);
        bool hasHorizontalInput = Mathf.Abs(moveX) > 0.01f;

        if (IsInDefenseRecalledMode())
        {
            if (releaseDashOnCurrentFrame && hasHorizontalInput)
            {
                frameCommandList.Add(new BufferedCommand(CombatCommandType.Dash, now, new Vector2(releaseDashDirX, 0f), releaseChargedDashOnCurrentFrame));
            }
        }
        else if (hasHorizontalInput && (shiftJustPressed || (shiftHeld && dirJustPressed)))
        {
            float dirX = Mathf.Sign(moveX);
            frameCommandList.Add(new BufferedCommand(CombatCommandType.Dash, now, new Vector2(dirX, 0f), false));
        }

        if (Input.GetKeyDown(KeyCode.E))
        {
            frameCommandList.Add(new BufferedCommand(CombatCommandType.SwitchE, now));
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

        DevToolsGMAndCsvLogger.Instance?.LogInput($"Cmd -> {topCmd.Type} (Mode:{currentState})");

        bool executedNow = TryExecuteSingleCommand(topCmd, currentState);
        if (!executedNow)
        {
            bool isCooldownCmd = topCmd.Type == CombatCommandType.Dash || topCmd.Type == CombatCommandType.SwitchE;
            CombatInputBuffer.Instance.StoreBuffer(topCmd, isCooldownCmd);
        }
    }

    private void TryExecuteBufferedCommand()
    {
        if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.HasBufferedCommand) return;
        if (isHealing || hitStunTimer > 0f || stunTimer > 0f || IsSwitchStunned) return;

        BufferedCommand buffered = CombatInputBuffer.Instance.CurrentBuffer;

        if (buffered.Type == CombatCommandType.Jump && coyoteTimeCounter > 0f)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                jumpBufferCounter = jumpBufferTime;
                DevToolsGMAndCsvLogger.Instance?.LogInput("ConsumeBuffer -> Jump");
            }
        }
        else if (buffered.Type == CombatCommandType.Dash && !IsDashOnCooldown && HasDashAvailable)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                DevToolsGMAndCsvLogger.Instance?.LogInput("ConsumeBuffer -> Dash");
                TriggerDash(buffered.MoveInput.x, buffered.IsChargedDash);
            }
        }
        else if (buffered.Type == CombatCommandType.SwitchE && !IsSwitchOnCooldown && !IsHitStunned)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                DevToolsGMAndCsvLogger.Instance?.LogInput("ConsumeBuffer -> SwitchE");
                switchManager?.ExecuteSwitchCommand();
            }
        }
        else if (buffered.Type == CombatCommandType.HealQ && !isHealing)
        {
            if (CombatInputBuffer.Instance.TryConsumeBuffer(out buffered))
            {
                DevToolsGMAndCsvLogger.Instance?.LogInput("ConsumeBuffer -> HealQ");
                TryStartHeal();
            }
        }
        else if (buffered.Type == CombatCommandType.LeftClick && playerShooting != null)
        {
            if (playerShooting.TryTriggerBufferedLeftClickNow())
            {
                CombatInputBuffer.Instance.TryConsumeBuffer(out _);
                DevToolsGMAndCsvLogger.Instance?.LogInput("ConsumeBuffer -> LeftClick");
            }
        }
    }

    private bool TryExecuteSingleCommand(BufferedCommand cmd, GameControlState currentState)
    {
        if (IsStunned) return false;

        switch (cmd.Type)
        {
            case CombatCommandType.Jump:
                jumpBufferCounter = jumpBufferTime;
                CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Jump);
                return true;

            case CombatCommandType.Dash:
                if (IsDashOnCooldown || !HasDashAvailable) return false;
                if (Mathf.Abs(cmd.MoveInput.x) <= 0.01f) return false;
                TriggerDash(cmd.MoveInput.x, cmd.IsChargedDash);
                return true;

            case CombatCommandType.SwitchE:
                if (switchManager == null) return false;
                return switchManager.ExecuteSwitchCommand();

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
        if (IsDamageInvincible) return;
        hitStunTimer = Mathf.Max(hitStunTimer, stunDuration);
    }

    #endregion

    #region 手感優化：平滑移動與跳躍處理

    private void UpdateLastMoveDirection()
    {
        float inputX = Input.GetAxisRaw("Horizontal");
        if (Mathf.Abs(inputX) > 0.01f)
        {
            lastMoveDirection = inputX > 0f ? 1 : -1;
            return;
        }

        if (isDashing && Mathf.Abs(dashDirection) > 0.01f)
        {
            lastMoveDirection = dashDirection > 0f ? 1 : -1;
            return;
        }

        if (rb != null && Mathf.Abs(rb.linearVelocity.x) > 0.05f)
        {
            lastMoveDirection = rb.linearVelocity.x > 0f ? 1 : -1;
        }
    }

    private void HandleMovement()
    {
        if (IsStunned || isForcedPullActive) return;

        float targetInput = Input.GetAxisRaw("Horizontal");

        if (isHealing && Mathf.Abs(targetInput) > 0.01f)
        {
            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Move);
            return;
        }

        bool isRecalledDefenseMode = switchManager != null && switchManager.currentState == GameControlState.Recalled;
        MovementData currentMoveData = isRecalledDefenseMode && partnerController != null && !partnerController.IsDisabled
            ? partnerController.GetCurrentMovementData(true, isGrounded)
            : (isGrounded ? playerGroundMove : playerAirMove);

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

        float newSpeedX = Mathf.MoveTowards(currentSpeedX, targetSpeed, accelRate * Time.fixedDeltaTime);
        rb.linearVelocity = new Vector2(newSpeedX, rb.linearVelocity.y);
    }

    /// <summary>起跳後先等速上升一小段，接著上升用 jumpGravityScale，下落再加重，避免滯空太久。被勾走時位移由程式控制，維持原本的重力。</summary>
    private void ApplyJumpGravity()
    {
        if (rb == null || rb.bodyType != RigidbodyType2D.Dynamic) return;
        if (isForcedPullActive)
        {
            jumpRiseHoldSteps = 0;
            rb.gravityScale = 1f;
            return;
        }

        Vector2 velocity = rb.linearVelocity;
        if (jumpRiseHoldSteps > 0)
        {
            // 撞到天花板等原因慢下來就提早結束，立刻恢復重力
            if (velocity.y > jumpRiseSpeed - 0.1f)
            {
                jumpRiseHoldSteps--;
                rb.gravityScale = 0f;
                return;
            }
            jumpRiseHoldSteps = 0;
        }

        rb.gravityScale = velocity.y < -0.01f ? jumpGravityScale * fallGravityMultiplier : jumpGravityScale;
        if (velocity.y < -maxFallSpeed) rb.linearVelocity = new Vector2(velocity.x, -maxFallSpeed);
    }

    private void CancelJumpRiseHold()
    {
        jumpRiseHoldSteps = 0;
        // 看重力而不是剩餘步數：最後一步用完時重力仍是 0
        if (rb != null && rb.gravityScale <= 0f) rb.gravityScale = jumpGravityScale;
    }

    /// <summary>
    /// 起跳：先等速上升 jumpRiseHoldTime，再由重力減速到最高點。
    /// 高度 H = v × t + v² / 2g，反推 v，所以改變等速時間不會改變跳躍高度。
    /// </summary>
    private void StartJump()
    {
        jumpRiseHoldSteps = 0;
        jumpRiseSpeed = fallbackJumpForce;

        // 用上升時的重力算：下落中二段跳時 rb.gravityScale 是下落的倍率，高度會不對
        float gravity = Mathf.Abs(Physics2D.gravity.y * jumpGravityScale);
        Camera cam = Camera.main;
        if (useScreenHeightJump && cam != null && cam.orthographic && gravity > 0.01f)
        {
            float targetJumpHeight = cam.orthographicSize * 2f * screenHeightJumpRatio;
            // 以整數物理步計時，高度才不受取捨誤差影響
            jumpRiseHoldSteps = Mathf.RoundToInt(jumpRiseHoldTime / Time.fixedDeltaTime);
            float holdTime = jumpRiseHoldSteps * Time.fixedDeltaTime;
            jumpRiseSpeed = gravity * (Mathf.Sqrt(holdTime * holdTime + 2f * targetJumpHeight / gravity) - holdTime);
        }

        rb.linearVelocity = new Vector2(rb.linearVelocity.x, jumpRiseSpeed);
    }

    private void HandleJumping()
    {
        if (IsStunned || isForcedPullActive) return;

        if (jumpBufferCounter > 0f && coyoteTimeCounter > 0f)
        {
            StartJump();
            jumpBufferCounter = 0f;
            coyoteTimeCounter = 0f;
        }
        else if (jumpBufferCounter > 0f && canDoubleJump && switchManager != null && switchManager.currentState == GameControlState.Recalled)
        {
            StartJump();
            canDoubleJump = false;
            jumpBufferCounter = 0f;
            BeginDoubleJumpWindow();
            Debug.Log("<color=cyan>[Recalled] 夥伴噴射二段跳發動！</color>");
        }
    }

    #endregion

    #region Dash 邏輯與 05 撞擊／機制破壞

    private void TriggerDash(float moveInput, bool isCharged)
    {
        if (IsStunned || isForcedPullActive) return;
        if (IsDashOnCooldown) return;
        if (!HasDashAvailable) return;
        if (Mathf.Abs(moveInput) <= 0.01f) return;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.Dash);
        EndDoubleJumpWindow();

        isDashing = true;
        isCurrentDashCharged = isCharged;
        if (!isGrounded)
        {
            hasDashedInAir = true;
        }
        dashDamagedTargets.Clear();
        CooldownManager.Instance?.StartCooldown(DashCooldownKey, dashCooldown);

        float inputDir = Mathf.Sign(moveInput);
        lastMoveDirection = inputDir > 0f ? 1 : -1;

        dashDirection = inputDir;
        if (isCharged)
        {
            currentActiveDashSpeed = DefenseGroundSpeed * chargeDashSpeedMultiplier;
            dashTimer = chargeDashDuration;
            superDashBlockedSteps = 0;
            superDashLastX = float.NaN;
            DevToolsGMAndCsvLogger.Instance?.LogInput("SuperDash Start");
        }
        else
        {
            if (IsInDefenseRecalledMode())
            {
                currentActiveDashSpeed = normalDashSpeed;
            }
            else
            {
                bool isBackward = (inputDir > 0f) != isFacingRight;
                currentActiveDashSpeed = isBackward ? penelopeBackSlideSpeed : penelopeSlideSpeed;
            }
            dashTimer = dashDuration;
        }

        CancelChargeDashState();

        if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
        {
            rb.linearVelocity = new Vector2(dashDirection * currentActiveDashSpeed, rb.linearVelocity.y);
        }
    }

    /// <summary>更新超級衝：處理轉向與結束條件。回傳 true 代表這一格結束了。</summary>
    private bool TryFinishSuperDash()
    {
        string reason = null;
        bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (!IsInDefenseRecalledMode()) reason = "ModeSwitched";
        else if (switchManager.IsHarpoonLocked) reason = "Hooked";
        else if (Input.GetButtonDown("Jump")) reason = "Jump";
        else if (Input.GetKeyDown(KeyCode.E) && !IsSwitchOnCooldown) reason = "SwitchE";
        else if (superDashBlockedSteps >= SuperDashBlockedStepLimit) reason = "Wall";
        else if (!shiftHeld && dashTimer <= 0f) reason = "ShiftReleased";

        if (reason != null)
        {
            EndSuperDash(reason);
            return true;
        }

        float moveX = Input.GetAxisRaw("Horizontal");
        if (Mathf.Abs(moveX) > 0.01f && !Mathf.Approximately(Mathf.Sign(moveX), dashDirection))
        {
            dashDirection = Mathf.Sign(moveX);
            superDashBlockedSteps = 0;
            superDashLastX = float.NaN;
        }
        return false;
    }

    private void TrackSuperDashProgress()
    {
        if (rb == null) return;
        float x = rb.position.x;
        if (!float.IsNaN(superDashLastX))
        {
            float expected = currentActiveDashSpeed * Time.fixedDeltaTime;
            bool blocked = (x - superDashLastX) * dashDirection < expected * 0.2f;
            superDashBlockedSteps = blocked ? superDashBlockedSteps + 1 : 0;
        }
        superDashLastX = x;
    }

    /// <summary>結束超級衝；不在超級衝時不做任何事。冷卻從結束時重新計算。</summary>
    private void EndSuperDash(string reason)
    {
        if (!IsChargedDashing) return;

        isDashing = false;
        isCurrentDashCharged = false;
        dashTimer = 0f;
        dashDamagedTargets.Clear();
        superDashNeedsShiftRelease = true;
        CooldownManager.Instance?.StartCooldown(DashCooldownKey, dashCooldown);

        // 收回到一般移動速度，避免停下後還滑很遠
        if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
        {
            float maxSpeed = DefenseGroundSpeed;
            rb.linearVelocity = new Vector2(Mathf.Clamp(rb.linearVelocity.x, -maxSpeed, maxSpeed), rb.linearVelocity.y);
        }

        DevToolsGMAndCsvLogger.Instance?.LogInput($"SuperDash End ({reason})");
        CombatInputBuffer.Instance?.NotifyDashFinished();
    }

    private void TryBreakByDash(Collider2D col)
    {
        IDestructible destructible = col.GetComponent<IDestructible>() ?? col.GetComponentInParent<IDestructible>();
        if (destructible == null) return;

        DestructionSourceFlags sourceFlag = isCurrentDashCharged
            ? DestructionSourceFlags.DefenseChargeDash
            : DestructionSourceFlags.DefenseDash;
        destructible.TryBreak(sourceFlag, gameObject, col.ClosestPoint(transform.position));
    }

    private void EvaluateDashImpacts()
    {
        if (!isDashing) return;
        if (switchManager == null || switchManager.currentState != GameControlState.Recalled) return;

        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, dashHitCheckRadius, dashDestructibleLayer);
        Vector2 hitDir = new Vector2(dashDirection, 0f);

        foreach (var col in hits)
        {
            if (col == null || col.gameObject == gameObject) continue;
            if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;

            TryBreakByDash(col);

            bool isEnemy = enemyLayer.value != 0 && ((enemyLayer.value & (1 << col.gameObject.layer)) != 0);
            if (isEnemy || col.CompareTag("Enemy") || col.CompareTag("Boss")
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<MinionController>() != null)
            {
                GameObject targetRoot = col.attachedRigidbody != null ? col.attachedRigidbody.gameObject : col.gameObject;
                if (!dashDamagedTargets.Contains(targetRoot))
                {
                    dashDamagedTargets.Add(targetRoot);
                    CombatHitInfo hitInfo = new CombatHitInfo(
                        damage: dashImpactDamage,
                        poiseDamage: dashImpactPoiseDamage,
                        hitStunDuration: 0.1f,
                        sourceType: DamageSourceType.PlayerMelee,
                        attacker: gameObject,
                        hitDirection: hitDir,
                        canBeParried: false,
                        attackId: "NORA_DASH",
                        hitPosition: col.ClosestPoint(transform.position)
                    );
                    CombatHitUtility.SendHit(targetRoot, hitInfo);
                }
            }
        }

        if (!isCurrentDashCharged) return;

        // 受擊會中斷超級衝，所以要在碰到之前就先破壞前方物件（往前多看兩個物理步）
        Vector2 ahead = (Vector2)transform.position + hitDir * (currentActiveDashSpeed * Time.fixedDeltaTime * 2f);
        foreach (var col in Physics2D.OverlapCircleAll(ahead, dashHitCheckRadius, dashDestructibleLayer))
        {
            if (col == null || col.gameObject == gameObject) continue;
            if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;
            TryBreakByDash(col);
        }
    }

    private void HandleComboStepInputDuringActiveOrRetention()
    {
        if (isDashing || isHealing || IsHitStunned || IsSwitchStunned) return;
        if (attackMoveTimer > 0f) return;
        if (playerShooting == null || !playerShooting.IsComboActiveOrInRetention) return;

        bool pressLeft = Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow);
        bool pressRight = Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow);
        if (!pressLeft && !pressRight) return;

        float dirX = pressRight ? 1f : -1f;
        TriggerComboStepImpulse(new Vector2(dirX, 0f));
    }

    public void TriggerComboStepImpulse(Vector2 moveDirection)
    {
        Debug.Log($"[ComboStep] dir={moveDirection.x}, frame={Time.frameCount}");
        if (isDashing || isHealing || IsHitStunned || IsSwitchStunned || rb == null) return;

        float dirX = Mathf.Abs(moveDirection.x) > 0.01f
            ? Mathf.Sign(moveDirection.x)
            : (isFacingRight ? 1f : -1f);

        float duration = Mathf.Max(0.01f, comboStepDuration);
        comboStepSpeed = dirX * (comboStepDistance / duration);
        attackMoveTimer = duration;
        lastMoveDirection = dirX > 0f ? 1 : -1;

        if (rb.bodyType == RigidbodyType2D.Dynamic)
        {
            rb.linearVelocity = new Vector2(comboStepSpeed, rb.linearVelocity.y);
        }
    }

    #endregion

    #region 受到攻擊、死亡與喝水自我治療

    public bool IsAlive => !IsDead;

    public void ApplyHit(CombatHitInfo hitInfo)
    {
        if (IsDead) return;

        if (TryHandleRecallParry(hitInfo))
        {
            return;
        }

        if (IsInvincible)
        {
            if (IsRecallInvincibleActive)
            {
                Debug.Log($"<color=cyan>[Invincible] 收回無敵生效（剩餘 {recallInvincibleTimer:F2}s），免疫本次傷害！</color>");
                DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "TakeDamageBlocked", $"Reason=RecallInvincible,Damage={hitInfo.Damage:F1}");
            }
            else
            {
                Debug.Log($"<color=cyan>[Invincible] 受擊無敵生效（剩餘 {damageInvincibleTimer:F2}s），免疫本次傷害與硬直！</color>");
                DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "TakeDamageBlocked", $"Reason=DamageInvincible,Damage={hitInfo.Damage:F1}");
            }
            return;
        }

        TakeDamageFromEnemy(hitInfo.Damage, hitInfo.HitStunDuration, hitInfo.HitDirection);
    }

    private bool TryHandleRecallParry(CombatHitInfo hitInfo)
    {
        if (!hitInfo.CanBeParried) return false;
        if (switchManager == null || switchManager.currentState != GameControlState.Recalled) return false;
        if (partnerController == null) return false;

        if (!partnerController.HasEquippedParryRemembrance || !partnerController.IsRecallParryWindowActive)
        {
            return false;
        }

        bool pursuitFired = partnerController.TryTriggerRecallParryCounterOnce(hitInfo.Attacker);
        Debug.Log($"<color=cyan>[Parry!] 成功以 NM_Parry 格擋敵方攻擊，免疫本次傷害與硬直！追擊觸發：{pursuitFired}</color>");
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "TakeDamageBlocked",
            $"Reason=NM_Parry,Damage={hitInfo.Damage:F1},PursuitFired={pursuitFired},Attacker={hitInfo.Attacker?.name ?? "None"}"
        );
        return true;
    }

    public void TakeDamageFromEnemy(float damage, float customStunDuration = -1f, Vector2 hitDirection = default)
    {
        if (IsDead) return;

        if (IsInvincible)
        {
            DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "TakeDamageBlocked", $"Reason=Invincible,Damage={damage:F1}");
            return;
        }

        float stunToApply = customStunDuration >= 0f ? customStunDuration : defaultHitStunDuration;

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.TakeDamage);

        if (healthSystem != null)
        {
            healthSystem.TakeDamage(damage);
        }

        Vector2 pushDir = hitDirection.sqrMagnitude > 0.0001f
            ? hitDirection.normalized
            : new Vector2(-lastMoveDirection, 0f);

        bool pinnedAgainstWall = IsPinnedAgainstWall(pushDir);
        float invulnDuration = pinnedAgainstWall
            ? Mathf.Max(damageInvincibleDuration, wallPinInvincibleDuration)
            : damageInvincibleDuration;

        if (invulnDuration > 0f)
        {
            GrantDamageInvulnerability(invulnDuration, pinnedAgainstWall ? "PinnedAgainstWall" : "TakeDamage");
        }

        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "PlayerTakeDamage",
            $"Damage={damage:F1},CurrentHP={CurrentHealth:F1}/{MaxHealth:F1},Stun={stunToApply:F2},PinnedWall={pinnedAgainstWall}"
        );

        Debug.Log($"<color=orange>[Player] 主角受到 {damage} 點傷害，剩餘血量：{CurrentHealth}，啟動受擊無敵 {invulnDuration:F1}s（貼牆無敵={pinnedAgainstWall}）</color>");

        if (IsDead) return;

        // 超級衝沒有固定長度，不能等位移結束才進硬直：受擊立即中斷
        EndSuperDash("Hit");

        if (isDashing)
        {
            CombatInputBuffer.Instance?.RegisterHitDuringDash(stunToApply);
        }
        else if (stunToApply > 0f)
        {
            hitStunTimer = Mathf.Max(hitStunTimer, stunToApply);
            CombatInputBuffer.Instance?.ClearBuffer();
        }
    }

    private void HandleHealthDepleted()
    {
        EndSuperDash("Dead");
        StopForcedPull();
        EndDoubleJumpWindow();

        if (isHealing)
        {
            CancelHeal();
        }

        StatusEffectSystem statusSystem = GetComponent<StatusEffectSystem>();
        if (statusSystem != null)
        {
            statusSystem.ClearAllEffectsOnDeath();
        }

        BossController activeBoss = FindAnyObjectByType<BossController>();
        if (activeBoss != null)
        {
            activeBoss.NotifyBossBattleEnded("PlayerDefeated");
            activeBoss.RequestShutdown();
        }

        SetSpriteAlpha(1f);
        DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "PlayerDeath", $"Player={gameObject.name},RemainingCharges={healthSystem?.CurrentHealCharges ?? 0}");
        Debug.Log("<color=red>[Player] 主角血量歸零，觸發死亡！</color>");
    }

    private void TryStartHeal()
    {
        if (IsStunned) return;
        if (healthSystem == null) return;

        if (healthSystem.CurrentHealCharges <= 0)
        {
            Debug.Log("[Player] 治療藥水已用盡！");
            return;
        }

        if (isHealing) return;

        if (healthSystem.CurrentHealth >= healthSystem.MaxHealth)
        {
            Debug.Log("[Player] 血量已滿，仍按 1.3 規格照常進入 Q 回復讀條並扣次數（溢出無效）。");
        }

        CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.HealQ);
        DevToolsGMAndCsvLogger.Instance?.LogEvent(
            "01_Log",
            "UseHealStart",
            $"CurrentHP={CurrentHealth:F1}/{MaxHealth:F1},Charges={healthSystem.CurrentHealCharges}/{healthSystem.MaxHealCharges}"
        );
        healCoroutine = StartCoroutine(HealRoutine());
    }

    private IEnumerator HealRoutine()
    {
        isHealing = true;
        healTimer = 0f;
        Debug.Log($"[Player] 開始喝水讀條 ({healDuration} 秒)...");

        while (healTimer < healDuration)
        {
            if (IsStunned)
            {
                CancelHeal();
                yield break;
            }
            healTimer += Time.deltaTime;
            yield return null;
        }

        float actualHealAmount = healthSystem != null ? healthSystem.CompleteHealCharge() : 0f;
        Debug.Log($"<color=green>[Player] 喝水完成！實際恢復 {actualHealAmount} HP（溢出無效），當前血量：{CurrentHealth}，剩餘藥水：{healthSystem?.CurrentHealCharges}</color>");

        healTimer = 0f;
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
        healTimer = 0f;
        isHealing = false;
        DevToolsGMAndCsvLogger.Instance?.LogEvent("01_Log", "UseHealCancelled", $"CurrentHP={CurrentHealth:F1}/{MaxHealth:F1}");
        Debug.Log("<color=yellow>[Player] 喝水動作被中斷！</color>");
    }

    #endregion

    #region 通用與 Gizmos

    private void HandleFacing()
    {
        bool isRecalledMode = switchManager != null && switchManager.currentState == GameControlState.Recalled;
        if (isRecalledMode)
        {
            SetFacingRight(lastMoveDirection >= 0);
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

    private void OnDrawGizmosSelected()
    {
        if (groundCheck != null)
        {
            Gizmos.color = isGrounded ? Color.green : Color.red;
            Gizmos.DrawWireSphere(groundCheck.position, 0.2f);
        }

        if (isInDoubleJumpWindow)
        {
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, doubleJumpBreakRadius);
        }

        if (isDashing)
        {
            Gizmos.color = isCurrentDashCharged ? Color.yellow : Color.cyan;
            Gizmos.DrawWireSphere(transform.position, dashHitCheckRadius);
        }
    }

    private void SetRecallInvincibleVisual(bool active)
    {
        if (recallInvincibleVfxRoot != null && recallInvincibleVfxRoot.activeSelf != active)
        {
            recallInvincibleVfxRoot.SetActive(active);
        }
    }

    private void RefreshInvincibleVisual()
    {
        bool recallActive = IsRecallInvincibleActive;
        SetRecallInvincibleVisual(recallActive);

        if (playerSpriteRenderer == null) return;

        float targetAlpha = 1f;
        Color baseColor = Color.white;

        if (IsInvincible)
        {
            targetAlpha = blinkDimmed ? Mathf.Clamp01(blinkMinAlpha) : 1f;
            if (recallActive && tintSpriteOnRecallInvincible)
            {
                baseColor = recallInvincibleTintColor;
            }
            else if (isChargingDash && tintSpriteOnChargeReady)
            {
                baseColor = chargeReadyTintColor;
            }
        }
        else if (isChargingDash && tintSpriteOnChargeReady)
        {
            baseColor = chargeReadyTintColor;
            targetAlpha = chargeReadyTintColor.a;
        }

        baseColor.a = targetAlpha;
        playerSpriteRenderer.color = baseColor;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [ContextMenu("測試：套用配置（驗收休息點限制）")]
    private void ContextMenuTestEquipLoadout()
    {
        if (activeLoadout == null)
        {
            Debug.LogWarning("[PlayerController] Inspector 的 Active Loadout 尚未指定。");
            return;
        }

        bool applied = TryEquipLoadout(activeLoadout);
        Debug.Log($"[ContextMenu] 休息點狀態：{IsAtRestPoint}，換裝是否成功：{applied}");
    }

    [ContextMenu("測試：主角扣 10 血")]
    private void ContextMenuTestTakeDamage()
    {
        if (healthSystem == null)
        {
            Debug.LogWarning("[ContextMenu] 尚未指定 HealthSystem。");
            return;
        }

        float before = healthSystem.CurrentHealth;
        healthSystem.TakeDamage(10f);
        Debug.Log($"[ContextMenu] 扣血測試：{before} -> {healthSystem.CurrentHealth}");
    }
#endif
    #endregion
}