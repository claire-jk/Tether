using System;
using System.Collections.Generic;
using UnityEngine;
using Tether.Boss;

namespace Tether.Player
{
    public enum BulletType
    {
        Normal,  // 普攻射彈
        Ground   // 陣勢射彈
    }

    public enum FunctionalBulletType
    {
        None,        // 無（走一般普攻連段）
        Suppression, // 1. 抑制彈
        Mark,        // 2. 標記彈
        Pursuit,     // 3. 追擊彈
        Homing,      // 4. 追蹤彈
        Mourning,    // 5. 報喪彈
        Explosive    // 6. 炸藥彈
    }

    public enum FormationState
    {
        Normal,  // 普通狀態 (未取出陣勢彈)
        Ready    // 陣勢彈準備狀態 (按下 R 後)
    }

    [Serializable]
    public struct FunctionalBulletCooldownEntry
    {
        public FunctionalBulletType bulletType;
        public float cooldownDuration;
    }

    public class PlayerShooting : MonoBehaviour
    {
        [Header("射擊點位與核心引用")]
        [SerializeField] private Transform muzzlePoint; // 槍口位置
        [SerializeField] private SwitchManager switchManager;
        [SerializeField] private PartnerController partnerController;
        [SerializeField] private PlayerController playerController;

        [Header("06 屍鍛工具三欄與追憶配置（僅休息點更換）")]
        [SerializeField] private LoadoutConfig currentLoadout;
        [SerializeField] private WeaponConfig nbToolConfig;            // NB_ 屍鍛工具
        [SerializeField] private WeaponConfig abToolConfig;            // AB_ 屍鍛工具
        [SerializeField] private WeaponConfig fbToolConfig;            // FB_ 屍鍛工具
        [SerializeField] private RemembranceConfig equippedRemembrance; // 目前裝備的單一追憶

        [Header("普攻連段狀態機設定 (03 規格)")]
        [SerializeField] private int maxComboHits = 3;                 // 完整普攻連段段數
        [SerializeField] private float shotInterval = 0.16f;           // 射擊間隔（秒）
        [SerializeField] private float comboRetentionDuration = 0.5f;  // 連段保留時間（0.5s）
        [SerializeField] private float comboCooldownDuration = 0.6f;   // 連段冷卻時間（秒）

        [Header("射擊參數與區間隨機整數傷害 (1.2 規格)")]
        [SerializeField] private float fireRange = 50f;          // 射程
        [SerializeField] private float normalDamage = 15f;       // 普攻基準傷害（未設定區間時備用）
        [SerializeField] private float normalPoiseDamage = 8f;   // 普攻削韌
        [SerializeField] private bool useIntegerDamageRange = true;
        [SerializeField] private int damageRangeMin = 12;        // 傷害隨機區間下限（含）
        [SerializeField] private int damageRangeMax = 18;        // 傷害隨機區間上限（含）
        [SerializeField] private int markBulletAdditiveBonus = 5; // 標記彈固定加算加成（+5）
        [SerializeField] private LayerMask hitLayers;            // 檢測圖層

        [Header("6 種功能彈設定與冷卻 (1.5 規格)")]
        [SerializeField] private FunctionalBulletType activeFunctionalBullet = FunctionalBulletType.None;
        [SerializeField] private GameObject projectileBulletPrefab; // 可選：若指定則生成實體 Bullet 物件
        [SerializeField] private float explosiveRadius = 2.5f;
        [SerializeField] private float explosiveDamageMultiplier = 1.4f;
        [SerializeField] private float homingTurnSpeedDegPerSec = 360f;
        [SerializeField]
        private List<FunctionalBulletCooldownEntry> functionalBulletCooldowns = new List<FunctionalBulletCooldownEntry>
        {
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Suppression, cooldownDuration = 0f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Mark, cooldownDuration = 0f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Pursuit, cooldownDuration = 0f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Homing, cooldownDuration = 0f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Mourning, cooldownDuration = 0f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Explosive, cooldownDuration = 0f }
        };

        [Header("陣勢彈 (Ground Formation) 設定")]
        [SerializeField] private GameObject formationPrefab;       // 陣勢彈 / 陣地範圍 Prefab
        [SerializeField] private GameObject formationBulletPrefab; // 飛行的陣勢彈子彈 Prefab (需掛載 Bullet.cs)
        [SerializeField] private FormationEffectType selectedFormationEffect = FormationEffectType.PulseDamageAndHeal;
        [SerializeField] private float formationCooldown = 5f;     // 冷卻時間 (秒)

        [Header("當前狀態")]
        [SerializeField] private BulletType currentBulletType = BulletType.Normal;
        [SerializeField] private FormationState formationState = FormationState.Normal;

        private const string FormationCooldownKey = "Player_Formation";
        private const string ComboCooldownKey = "Player_ComboCooldown";
        private const string FunctionalBulletCooldownKeyPrefix = "Player_FuncBullet_";

        private GameObject currentFormationInstance; // 場上唯一陣勢實例
        private bool isFormationActive = false;       // 是否已在場上觸發

        // 連段狀態機內部變數
        private int comboCount = 0;
        private int shotSequenceCounter = 0;
        private float nextShotAllowedTime = 0f;
        private float lastComboHitTime = -999f;
        private readonly HashSet<GameObject> markedTargets = new HashSet<GameObject>();

        private Camera mainCamera;
        private Collider2D playerCollider;

        public float FormationCooldownTimer => CooldownManager.Instance != null
            ? CooldownManager.Instance.GetRemainingCooldown(FormationCooldownKey)
            : 0f;

        public float ActiveFunctionalBulletCooldownRemaining =>
            GetFunctionalBulletCooldownRemaining(activeFunctionalBullet);

        private bool IsFormationOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(FormationCooldownKey);

        private bool IsComboOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(ComboCooldownKey);

        private bool CanShootNow => Time.time >= nextShotAllowedTime && !IsComboOnCooldown;

        public bool IsFormationActive => isFormationActive;
        public FormationState CurrentFormationState => formationState;
        public FunctionalBulletType ActiveFunctionalBullet => activeFunctionalBullet;
        public BulletType CurrentBulletType => currentBulletType;
        public int ComboCount => comboCount;
        public LoadoutConfig CurrentLoadout => currentLoadout;
        public WeaponConfig NbToolConfig => nbToolConfig;
        public WeaponConfig AbToolConfig => abToolConfig;
        public WeaponConfig FbToolConfig => fbToolConfig;
        public RemembranceConfig EquippedRemembrance => equippedRemembrance;

        private void Awake()
        {
            mainCamera = Camera.main;
            if (muzzlePoint == null) muzzlePoint = transform;
            playerCollider = GetComponent<Collider2D>();
            if (switchManager == null)
            {
                switchManager = FindAnyObjectByType<SwitchManager>();
            }
            if (playerController == null)
            {
                playerController = GetComponent<PlayerController>();
            }
            if (partnerController == null)
            {
                partnerController = FindAnyObjectByType<PartnerController>();
            }
        }

        private void OnEnable()
        {
            if (CombatInputBuffer.Instance != null)
            {
                CombatInputBuffer.Instance.OnActionInterrupted += HandleActionInterrupted;
            }
        }

        private void OnDisable()
        {
            if (CombatInputBuffer.Instance != null)
            {
                CombatInputBuffer.Instance.OnActionInterrupted -= HandleActionInterrupted;
            }
        }

        private static string GetFunctionalBulletCooldownKey(FunctionalBulletType type)
        {
            return $"{FunctionalBulletCooldownKeyPrefix}{type}";
        }

        public float GetFunctionalBulletCooldownDuration(FunctionalBulletType type)
        {
            if (type == FunctionalBulletType.None || functionalBulletCooldowns == null) return 0f;

            for (int i = 0; i < functionalBulletCooldowns.Count; i++)
            {
                if (functionalBulletCooldowns[i].bulletType == type)
                {
                    return Mathf.Max(0f, functionalBulletCooldowns[i].cooldownDuration);
                }
            }
            return 0f;
        }

        public bool IsFunctionalBulletOnCooldown(FunctionalBulletType type)
        {
            if (type == FunctionalBulletType.None) return false;
            return CooldownManager.Instance != null && CooldownManager.Instance.IsOnCooldown(GetFunctionalBulletCooldownKey(type));
        }

        public float GetFunctionalBulletCooldownRemaining(FunctionalBulletType type)
        {
            if (type == FunctionalBulletType.None) return 0f;
            return CooldownManager.Instance != null
                ? CooldownManager.Instance.GetRemainingCooldown(GetFunctionalBulletCooldownKey(type))
                : 0f;
        }

        private void StartFunctionalBulletCooldown(FunctionalBulletType type)
        {
            if (type == FunctionalBulletType.None) return;
            float duration = GetFunctionalBulletCooldownDuration(type);
            if (duration > 0f)
            {
                CooldownManager.Instance?.StartCooldown(GetFunctionalBulletCooldownKey(type), duration);
            }
        }

        /// <summary>
        /// 06 配置系統：僅在休息點套用屍鍛工具三欄（NB_/AB_/FB_）與單一追憶
        /// </summary>
        public bool ApplyLoadout(LoadoutConfig loadout, bool isAtRestPoint)
        {
            if (!isAtRestPoint)
            {
                Debug.LogWarning("<color=yellow>[PlayerShooting] 只能在休息點更換屍鍛工具與追憶配置，戰鬥中無法更換！</color>");
                return false;
            }

            if (loadout == null) return false;

            currentLoadout = loadout;
            nbToolConfig = loadout.nbTool;
            abToolConfig = loadout.abTool;
            fbToolConfig = loadout.fbTool;
            equippedRemembrance = loadout.GetEquippedRemembrance();

            if (nbToolConfig != null)
            {
                if (nbToolConfig.bulletPrefab != null)
                {
                    projectileBulletPrefab = nbToolConfig.bulletPrefab;
                }
                if (nbToolConfig.fireRate > 0f)
                {
                    shotInterval = nbToolConfig.fireRate;
                }
            }

            if (abToolConfig != null)
            {
                SyncFunctionalBulletFromConfig(abToolConfig);
            }

            if (fbToolConfig != null && fbToolConfig.bulletPrefab != null)
            {
                formationBulletPrefab = fbToolConfig.bulletPrefab;
            }

            string remName = equippedRemembrance != null
                ? (!string.IsNullOrEmpty(equippedRemembrance.displayName) ? equippedRemembrance.displayName : equippedRemembrance.name)
                : "無";
            Debug.Log($"<color=green>[PlayerShooting] 已於休息點套用配置：{loadout.name}（NB:{nbToolConfig?.name ?? "無"} / AB:{abToolConfig?.name ?? "無"} / FB:{fbToolConfig?.name ?? "無"} | 追憶:{remName}）</color>");
            return true;
        }

        private void SyncFunctionalBulletFromConfig(WeaponConfig abConfig)
        {
            string idOrName = $"{abConfig.weaponId}_{abConfig.displayName}_{abConfig.name}".ToLowerInvariant();

            if (idOrName.Contains("suppression") || idOrName.Contains("抑制"))
            {
                activeFunctionalBullet = FunctionalBulletType.Suppression;
            }
            else if (idOrName.Contains("mark") || idOrName.Contains("標記"))
            {
                activeFunctionalBullet = FunctionalBulletType.Mark;
            }
            else if (idOrName.Contains("pursuit") || idOrName.Contains("追擊"))
            {
                activeFunctionalBullet = FunctionalBulletType.Pursuit;
            }
            else if (idOrName.Contains("homing") || idOrName.Contains("追蹤"))
            {
                activeFunctionalBullet = FunctionalBulletType.Homing;
            }
            else if (idOrName.Contains("mourning") || idOrName.Contains("報喪"))
            {
                activeFunctionalBullet = FunctionalBulletType.Mourning;
            }
            else if (idOrName.Contains("explosive") || idOrName.Contains("炸藥"))
            {
                activeFunctionalBullet = FunctionalBulletType.Explosive;
            }
            else if (idOrName.Contains("tranq"))
            {
                activeFunctionalBullet = FunctionalBulletType.None;
            }
        }

        private bool IsInDeployedMode()
        {
            if (switchManager == null) return true;
            return switchManager.currentState != GameControlState.Recalled;
        }

        private bool IsPartnerDeployingOrExpanding()
        {
            return partnerController != null && (partnerController.IsBallFlying || partnerController.IsExpandingDeploy);
        }

        private void Update()
        {
            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            // 連段保留 0.5s 檢查：超過 0.5s 未繼續連段則重置並進入連段冷卻
            if (comboCount > 0 && (Time.time - lastComboHitTime) > comboRetentionDuration)
            {
                ExpireComboAndStartCooldown();
            }

            if (!IsInDeployedMode())
            {
                if (formationState == FormationState.Ready)
                {
                    formationState = FormationState.Normal;
                }
                return;
            }

            if (IsPartnerDeployingOrExpanding())
            {
                return;
            }

            // 1. 檢查是否有預輸入的左鍵射擊指令，在射擊間隔與連段冷卻結束後消耗
            TryConsumeBufferedLeftClick();

            // 2. 不可用模式下直接忽略 R 鍵；僅在可用模式下處理 R 鍵（不在冷卻中保留）
            HandleFormationToggleInput();

            // 3. 統一由 PlayerShooting 處理 Deployed 下的左鍵射擊與右鍵操作
            HandleDeployedShootingInputs();
        }

        private void HandleDeployedShootingInputs()
        {
            if (Input.GetMouseButton(0))
            {
                Shoot(isFromBuffer: false);
            }

            if (Input.GetMouseButtonDown(1))
            {
                HandleDeployedRightClick();
            }
        }

        private void HandleDeployedRightClick()
        {
            // 僅在 Deployed 模式可用；Recalled 模式已在 CombatInputBuffer / Update 忽略
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.RightClick);
            if (formationState == FormationState.Ready)
            {
                formationState = FormationState.Normal;
            }
        }

        public void SetBulletType(BulletType type)
        {
            currentBulletType = type;
            Debug.Log($"<color=cyan>[射擊系統] 設定基礎彈種為：{currentBulletType}</color>");
        }

        public void SetFunctionalBulletType(FunctionalBulletType type)
        {
            activeFunctionalBullet = type;
            Debug.Log($"<color=cyan>[射擊系統] 設定功能彈為：{activeFunctionalBullet}</color>");
        }

        public void SetFormationEffectType(FormationEffectType effectType)
        {
            selectedFormationEffect = effectType;
        }

        private void ExpireComboAndStartCooldown()
        {
            comboCount = 0;
            CooldownManager.Instance?.StartCooldown(ComboCooldownKey, comboCooldownDuration);
        }

        private void HandleActionInterrupted(InterruptCause cause)
        {
            switch (cause)
            {
                case InterruptCause.Jump:
                case InterruptCause.Dash:
                case InterruptCause.HealQ:
                case InterruptCause.SwitchE:
                case InterruptCause.FormationR:
                case InterruptCause.RightClick:
                case InterruptCause.TakeDamage:
                    ResetCombo();
                    break;
            }
        }

        public void ResetCombo()
        {
            comboCount = 0;
        }

        private void TryConsumeBufferedLeftClick()
        {
            if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.HasBufferedCommand) return;
            if (!CanShootNow) return;

            BufferedCommand buffered = CombatInputBuffer.Instance.CurrentBuffer;
            if (buffered.Type == CombatCommandType.LeftClick)
            {
                if (CombatInputBuffer.Instance.TryConsumeBuffer(out _))
                {
                    Shoot(isFromBuffer: true);
                }
            }
        }

        public bool TryTriggerBufferedLeftClickNow()
        {
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding() || !CanShootNow)
            {
                return false;
            }

            Shoot(isFromBuffer: true);
            return true;
        }

        private void HandleFormationToggleInput()
        {
            if (!Input.GetKeyDown(KeyCode.R)) return;

            // 不可用模式（Recalled 或夥伴放出/展開中）直接忽略，不存入緩衝
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            if (IsFormationOnCooldown)
            {
                // 規格：R 不在冷卻中保留，冷卻中按下直接忽略或提示，不呼叫 StoreBuffer
                Debug.Log($"<color=yellow>[陣勢彈] 正在冷卻中！剩餘 {FormationCooldownTimer:F1} 秒（R 不保留冷卻緩衝）</color>");
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.FormationR);
            ToggleFormationState();
        }

        private void ToggleFormationState()
        {
            if (isFormationActive || currentFormationInstance != null)
            {
                RecallFormation();
                formationState = FormationState.Normal;
                return;
            }

            if (formationState == FormationState.Normal)
            {
                formationState = FormationState.Ready;
                Debug.Log("<color=yellow>[射擊系統] 按下 R：進入【陣勢彈準備狀態】，請點擊左鍵發射！</color>");
            }
            else
            {
                formationState = FormationState.Normal;
                Debug.Log("<color=gray>[射擊系統] 按下 R：取消準備，回到【普通狀態】</color>");
            }
        }

        private string NextAttackId(string prefix)
        {
            shotSequenceCounter++;
            return $"{prefix}_{comboCount}_{shotSequenceCounter}_{Time.frameCount}";
        }

        /// <summary>
        /// 在區間 [min, max]（含上下限）內隨機取整數，再執行加算加成（例如標記彈 +5）
        /// </summary>
        private int RollIntegerDamageInRange(int minInclusive, int maxInclusive, int additiveBonus = 0)
        {
            int low = Mathf.Min(minInclusive, maxInclusive);
            int high = Mathf.Max(minInclusive, maxInclusive);
            int rolled = UnityEngine.Random.Range(low, high + 1);
            return rolled + additiveBonus;
        }

        private int GetActiveFunctionalAdditiveBonus()
        {
            switch (activeFunctionalBullet)
            {
                case FunctionalBulletType.Mark:
                    return markBulletAdditiveBonus;
                default:
                    return 0;
            }
        }

        private void Shoot(bool isFromBuffer = false)
        {
            DevToolsGMAndCsvLogger.Instance?.LogInput($"Shoot Normal (combo:{comboCount}, fromBuffer:{isFromBuffer})");
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            if (mainCamera == null) mainCamera = Camera.main;
            if (mainCamera == null) return;

            Vector3 mouseWorldPos = mainCamera.ScreenToWorldPoint(Input.mousePosition);
            mouseWorldPos.z = 0f;
            Vector2 shootDirection = (mouseWorldPos - muzzlePoint.position).normalized;

            if (formationState == FormationState.Ready)
            {
                if (isFromBuffer || Input.GetMouseButtonDown(0))
                {
                    CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.LeftClick);
                    ShootFormationBullet(shootDirection);
                    formationState = FormationState.Normal;
                }
                return;
            }

            // 射擊間隔或連段冷卻中：保留左鍵預輸入（非冷卻緩衝）
            if (!CanShootNow)
            {
                if (!isFromBuffer && Input.GetMouseButtonDown(0))
                {
                    CombatInputBuffer.Instance?.StoreBuffer(
                        new BufferedCommand(CombatCommandType.LeftClick, Time.time),
                        isCooldownBuffer: false
                    );
                }
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.LeftClick);
            nextShotAllowedTime = Time.time + shotInterval;
            ShootNormalBullet(shootDirection);
        }

        private void ShootFormationBullet(Vector2 direction)
        {
            if (formationBulletPrefab == null)
            {
                Debug.LogError("<color=red>[射擊系統] 未設定 formationBulletPrefab！</color>");
                return;
            }

            ClearExistingFormationImmediate();

            GameObject bulletObj = Instantiate(formationBulletPrefab, muzzlePoint.position, Quaternion.identity);
            Bullet bulletScript = bulletObj.GetComponent<Bullet>();

            if (bulletScript != null)
            {
                bulletScript.InitializeAsFormationBullet(direction, playerCollider, formationPrefab, (createdFormation) =>
                {
                    ClearExistingFormationImmediate();

                    currentFormationInstance = createdFormation;
                    isFormationActive = true;

                    if (createdFormation != null)
                    {
                        FormationArea area = createdFormation.GetComponent<FormationArea>();
                        if (area != null)
                        {
                            area.EffectType = selectedFormationEffect;
                        }
                    }

                    CooldownManager.Instance?.StartCooldown(FormationCooldownKey, formationCooldown);
                    Debug.Log($"<color=yellow>[陣勢彈] 陣勢已展開（{selectedFormationEffect}），開始進入 {formationCooldown} 秒冷卻！</color>");
                });
            }

            formationState = FormationState.Normal;
        }

        private void ClearExistingFormationImmediate()
        {
            if (currentFormationInstance != null)
            {
                Destroy(currentFormationInstance);
                currentFormationInstance = null;
            }
            isFormationActive = false;
        }

        private float GetCombinedDamageMultiplier()
        {
            float mult = 1f;
            if (nbToolConfig != null && nbToolConfig.damageMultiplier > 0f) mult *= nbToolConfig.damageMultiplier;
            if (equippedRemembrance != null && equippedRemembrance.damageBonusMultiplier > 0f)
            {
                mult *= equippedRemembrance.damageBonusMultiplier;
            }
            return mult;
        }

        private float GetCombinedPoiseMultiplier()
        {
            float mult = 1f;
            if (nbToolConfig != null && nbToolConfig.poiseMultiplier > 0f) mult *= nbToolConfig.poiseMultiplier;
            if (equippedRemembrance != null && equippedRemembrance.poiseBonusMultiplier > 0f)
            {
                mult *= equippedRemembrance.poiseBonusMultiplier;
            }
            return mult;
        }

        private float ComputeRolledBaseDamage()
        {
            int additive = GetActiveFunctionalAdditiveBonus();
            if (useIntegerDamageRange)
            {
                int rolled = RollIntegerDamageInRange(damageRangeMin, damageRangeMax, additive);
                return rolled * GetCombinedDamageMultiplier();
            }

            int fallbackBase = Mathf.RoundToInt(normalDamage);
            return (fallbackBase + additive) * GetCombinedDamageMultiplier();
        }

        private void ShootNormalBullet(Vector2 shootDirection)
        {
            FunctionalBulletType bulletFunctionalType = activeFunctionalBullet;
            if (bulletFunctionalType != FunctionalBulletType.None && IsFunctionalBulletOnCooldown(bulletFunctionalType))
            {
                float remain = GetFunctionalBulletCooldownRemaining(bulletFunctionalType);
                Debug.Log($"<color=yellow>[功能彈冷卻] {bulletFunctionalType} 正在冷卻中，剩餘 {remain:F1} 秒，本次改以一般普攻發射！</color>");
                bulletFunctionalType = FunctionalBulletType.None;
            }

            comboCount++;
            lastComboHitTime = Time.time;

            playerController?.TriggerComboStepImpulse(shootDirection);

            bool isFinalComboHit = comboCount >= Mathf.Max(1, maxComboHits);
            float baseDmg = ComputeRolledBaseDamage();
            float basePoise = normalPoiseDamage * GetCombinedPoiseMultiplier();
            string attackId = NextAttackId($"PLY_{bulletFunctionalType}");

            if (bulletFunctionalType != FunctionalBulletType.None)
            {
                StartFunctionalBulletCooldown(bulletFunctionalType);
            }

            if (currentBulletType == BulletType.Normal && projectileBulletPrefab != null)
            {
                GameObject proj = Instantiate(projectileBulletPrefab, muzzlePoint.position, Quaternion.identity);
                Bullet bullet = proj.GetComponent<Bullet>();
                if (bullet != null)
                {
                    bullet.Initialize(shootDirection, playerCollider);
                    bullet.SetAttackContext(attackId);
                    bullet.ConfigureFunctionalBullet(
                        bulletFunctionalType,
                        baseDmg,
                        basePoise,
                        partnerController,
                        markedObj => markedTargets.Add(markedObj),
                        explosiveRadius,
                        explosiveDamageMultiplier,
                        triggerPursuitOnFinalHit: isFinalComboHit,
                        shootingRef: this
                    );
                    if (bulletFunctionalType == FunctionalBulletType.Homing)
                    {
                        bullet.EnableHoming(homingTurnSpeedDegPerSec, hitLayers);
                    }
                }
            }
            else
            {
                RaycastHit2D hit = Physics2D.Raycast(muzzlePoint.position, shootDirection, fireRange, hitLayers);
                Debug.DrawLine(muzzlePoint.position, muzzlePoint.position + (Vector3)shootDirection * fireRange, Color.red, 0.1f);

                if (hit.collider != null)
                {
                    Vector2 hitPoint = hit.point;
                    GameObject hitObj = hit.collider.gameObject;

                    switch (currentBulletType)
                    {
                        case BulletType.Normal:
                            ProcessNormalAndFunctionalBullet(
                                hitObj,
                                hitPoint,
                                shootDirection,
                                baseDmg,
                                basePoise,
                                attackId,
                                bulletFunctionalType,
                                isFinalComboHit
                            );
                            break;
                        case BulletType.Ground:
                            ProcessGroundBullet(hitObj, hitPoint);
                            break;
                    }
                }
            }

            if (isFinalComboHit)
            {
                ExpireComboAndStartCooldown();
            }

            if (currentBulletType != BulletType.Normal)
            {
                currentBulletType = BulletType.Normal;
            }
        }

        /// <summary>
        /// 僅在實際命中有效目標時評估並觸發追擊（支援收回後命中的最後一發與追擊彈）
        /// </summary>
        public void TryTriggerPursuitOnTargetHit(GameObject hitTarget, FunctionalBulletType bulletFunctionalType, bool isFinalComboHit)
        {
            if (partnerController == null || hitTarget == null) return;
            if (!IsValidPursuitTarget(hitTarget)) return;

            bool shouldPursuit = isFinalComboHit || bulletFunctionalType == FunctionalBulletType.Pursuit;
            if (shouldPursuit)
            {
                partnerController.TriggerCoopAttack();
            }
        }

        private bool IsValidPursuitTarget(GameObject obj)
        {
            if (obj == null) return false;
            if (obj.CompareTag("Enemy") || obj.CompareTag("Boss")) return true;
            return obj.GetComponentInParent<BossController>() != null;
        }

        private void ProcessNormalAndFunctionalBullet(
            GameObject target,
            Vector2 hitPoint,
            Vector2 shootDirection,
            float baseDmg,
            float basePoise,
            string attackId,
            FunctionalBulletType bulletFunctionalType,
            bool isFinalComboHit)
        {
            float dmg = baseDmg;
            float poise = basePoise;

            switch (bulletFunctionalType)
            {
                case FunctionalBulletType.Suppression:
                    poise *= 1.8f;
                    dmg *= 0.9f;
                    break;

                case FunctionalBulletType.Mark:
                    markedTargets.Add(target);
                    dmg *= 1.1f;
                    break;

                case FunctionalBulletType.Pursuit:
                    dmg *= 1.15f;
                    break;

                case FunctionalBulletType.Homing:
                    dmg *= 1.05f;
                    break;

                case FunctionalBulletType.Mourning:
                    StatusEffectSystem statusSys = target.GetComponent<StatusEffectSystem>();
                    if (statusSys == null) statusSys = target.GetComponentInParent<StatusEffectSystem>();
                    statusSys?.ApplyMourningMark("MourningBullet");
                    break;

                case FunctionalBulletType.Explosive:
                    ApplyExplosiveSplash(hitPoint, shootDirection, baseDmg, basePoise, attackId);
                    TryTriggerPursuitOnTargetHit(target, bulletFunctionalType, isFinalComboHit);
                    return;

                case FunctionalBulletType.None:
                default:
                    break;
            }

            if (markedTargets.Contains(target) && bulletFunctionalType != FunctionalBulletType.Mark)
            {
                dmg *= 1.25f;
            }

            CombatHitInfo hitInfo = new CombatHitInfo(
                damage: dmg,
                poiseDamage: poise,
                hitStunDuration: 0.15f,
                sourceType: DamageSourceType.PlayerBullet,
                attacker: gameObject,
                hitDirection: shootDirection,
                canBeParried: false,
                attackId: attackId,
                hitPosition: hitPoint
            );

            CombatHitUtility.SendHit(target, hitInfo);
            TryTriggerPursuitOnTargetHit(target, bulletFunctionalType, isFinalComboHit);
        }

        private void ApplyExplosiveSplash(Vector2 center, Vector2 direction, float baseDmg, float basePoise, string attackId)
        {
            Collider2D[] splashHits = Physics2D.OverlapCircleAll(center, explosiveRadius, hitLayers);
            foreach (var col in splashHits)
            {
                if (col == null) continue;
                Vector2 splashHitPos = col.ClosestPoint(center);
                CombatHitInfo splashInfo = new CombatHitInfo(
                    damage: baseDmg * explosiveDamageMultiplier,
                    poiseDamage: basePoise * 1.5f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.PlayerBullet,
                    attacker: gameObject,
                    hitDirection: direction,
                    canBeParried: false,
                    attackId: $"{attackId}_SPLASH",
                    hitPosition: splashHitPos
                );
                CombatHitUtility.SendHit(col.gameObject, splashInfo);
            }
        }

        private void ProcessGroundBullet(GameObject target, Vector2 hitPoint)
        {
            if (target.CompareTag("Ground"))
            {
                ClearExistingFormationImmediate();
                if (formationPrefab != null)
                {
                    currentFormationInstance = Instantiate(formationPrefab, hitPoint, Quaternion.identity);
                    FormationArea area = currentFormationInstance.GetComponent<FormationArea>();
                    if (area != null) area.EffectType = selectedFormationEffect;
                }
                isFormationActive = true;
            }
        }

        public void RecallFormation()
        {
            if (currentFormationInstance != null)
            {
                FormationArea area = currentFormationInstance.GetComponent<FormationArea>();
                if (area != null)
                {
                    area.RecallFormation();
                }
                else
                {
                    Destroy(currentFormationInstance);
                }
                currentFormationInstance = null;
            }

            isFormationActive = false;
            CooldownManager.Instance?.StartCooldown(FormationCooldownKey, formationCooldown);
        }
    }
}