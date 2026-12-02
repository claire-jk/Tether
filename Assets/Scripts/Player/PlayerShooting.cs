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
        None,        // 無
        Suppression, // 1. 抑制彈（命中直接削 170 韌性，冷卻 30s）
        Mark,        // 2. 標記彈（10s 內 +5 傷，限佩妮洛普普攻／諾拉普攻／追擊，冷卻 15s）
        Pursuit,     // 3. 追擊彈（命中立即觸發一次追擊，冷卻 20s）
        Homing,      // 4. 追蹤彈（命中後 5s 內讓普攻彈追蹤指定目標，冷卻 15s）
        Mourning,    // 5. 報喪彈（功能彈命中觸發報喪狀態，冷卻 15s）
        Explosive    // 6. 炸藥彈（直線飛行，破壞可被炸藥彈破壞的機制物件，無 AOE，冷卻 20s）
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
        private const float BaseShotInterval = 0.3f;
        private const float BaseComboCooldownDuration = 0.7f;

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

        [Header("普攻連段狀態機設定 (03 / 3.3 規格)")]
        [SerializeField] private int maxComboHits = 3;                 // 完整普攻連段段數
        [SerializeField] private float shotInterval = BaseShotInterval; // 基準射擊間隔（0.3s）
        [SerializeField] private float comboRetentionDuration = 0.5f;  // 連段保留時間（0.5s）
        [SerializeField] private float comboCooldownDuration = BaseComboCooldownDuration; // 基準連段冷卻時間（0.7s）

        [Header("射擊參數與區間隨機整數傷害 (1.2 規格)")]
        [SerializeField] private float fireRange = 50f;          // 射程
        [SerializeField] private float normalDamage = 15f;       // 普攻基準傷害（未設定區間時備用）
        [SerializeField] private float normalPoiseDamage = 8f;   // 普攻削韌
        [SerializeField] private bool useIntegerDamageRange = true;
        [SerializeField] private int damageRangeMin = 25;        // 傷害隨機區間下限（含）
        [SerializeField] private int damageRangeMax = 35;        // 傷害隨機區間上限（含）
        [SerializeField] private LayerMask hitLayers;            // 檢測圖層

        [Header("3.4 功能彈設定與冷卻")]
        [SerializeField] private FunctionalBulletType activeFunctionalBullet = FunctionalBulletType.Suppression;
        [SerializeField] private GameObject projectileBulletPrefab; // 普攻實體 Bullet 物件 Prefab
        [SerializeField] private GameObject functionalBulletPrefab; // 功能彈實體 Bullet Prefab（未指定時 fallback 用 projectileBulletPrefab）
        [SerializeField] private float markDuration = 10f;          // 標記持續時間 10s
        [SerializeField] private float markDamageBonus = 5f;        // 標記固定加傷 +5
        [SerializeField] private float homingFollowDuration = 5f;   // 追蹤彈命中後普攻追蹤持續 5s
        [SerializeField] private float homingTurnSpeedDegPerSec = 360f;
        [SerializeField]
        private List<FunctionalBulletCooldownEntry> functionalBulletCooldowns = new List<FunctionalBulletCooldownEntry>
        {
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Suppression, cooldownDuration = 30f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Mark, cooldownDuration = 15f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Pursuit, cooldownDuration = 20f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Homing, cooldownDuration = 15f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Mourning, cooldownDuration = 15f },
            new FunctionalBulletCooldownEntry { bulletType = FunctionalBulletType.Explosive, cooldownDuration = 20f }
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
        private float lastBlockedLogTime = -999f;

        // 標記彈：目標 -> 標記到期時間
        private readonly Dictionary<GameObject, float> markedTargetExpireTimes = new Dictionary<GameObject, float>();
        private readonly List<GameObject> expiredMarkKeys = new List<GameObject>();

        // 追蹤彈：命中後 5 秒內讓普攻彈追蹤的指定目標
        private Transform activeHomingTarget;
        private float activeHomingExpireTime = -999f;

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
        public bool IsComboActiveOrInRetention => comboCount > 0 && (Time.time - lastComboHitTime) <= comboRetentionDuration;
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
            if (type == FunctionalBulletType.None) return 0f;

            if (abToolConfig != null && abToolConfig.functionalBulletType == type && abToolConfig.functionalCooldown > 0f)
            {
                return abToolConfig.functionalCooldown;
            }

            if (functionalBulletCooldowns != null)
            {
                for (int i = 0; i < functionalBulletCooldowns.Count; i++)
                {
                    if (functionalBulletCooldowns[i].bulletType == type)
                    {
                        return Mathf.Max(0f, functionalBulletCooldowns[i].cooldownDuration);
                    }
                }
            }

            switch (type)
            {
                case FunctionalBulletType.Suppression: return 30f;
                case FunctionalBulletType.Mark: return 15f;
                case FunctionalBulletType.Pursuit: return 20f;
                case FunctionalBulletType.Homing: return 15f;
                case FunctionalBulletType.Mourning: return 15f;
                case FunctionalBulletType.Explosive: return 20f;
                default: return 0f;
            }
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

        private float GetActiveFunctionalParam(FunctionalBulletType type)
        {
            if (abToolConfig != null && abToolConfig.functionalBulletType == type && abToolConfig.functionalParam > 0f)
            {
                return abToolConfig.functionalParam;
            }

            switch (type)
            {
                case FunctionalBulletType.Suppression: return 170f;
                case FunctionalBulletType.Mark: return markDuration;
                case FunctionalBulletType.Homing: return homingFollowDuration;
                default: return 0f;
            }
        }

        /// <summary>
        /// 標記加傷查詢（10 秒內 +5 傷害）：
        /// 僅對佩妮洛普普攻（PlayerBullet）、諾拉普攻與追擊（PartnerAttack）生效，不含持續傷害
        /// </summary>
        public float GetMarkDamageBonus(GameObject target, DamageSourceType sourceType, bool isContinuousDamage = false)
        {
            if (isContinuousDamage || target == null) return 0f;
            if (sourceType == DamageSourceType.StatusEffect) return 0f;
            if (sourceType != DamageSourceType.PlayerBullet && sourceType != DamageSourceType.PartnerAttack) return 0f;

            CleanupExpiredMarks();
            if (markedTargetExpireTimes.TryGetValue(target, out float expireTime) && Time.time <= expireTime)
            {
                float bonus = (abToolConfig != null && abToolConfig.functionalBulletType == FunctionalBulletType.Mark && abToolConfig.functionalParam > 0f)
                    ? abToolConfig.functionalParam
                    : markDamageBonus;
                return bonus;
            }

            return 0f;
        }

        private void ApplyMarkToTarget(GameObject target, float duration)
        {
            if (target == null) return;
            float validDuration = duration > 0f ? duration : markDuration;
            markedTargetExpireTimes[target] = Time.time + validDuration;
        }

        private void CleanupExpiredMarks()
        {
            if (markedTargetExpireTimes.Count == 0) return;
            expiredMarkKeys.Clear();
            foreach (var kv in markedTargetExpireTimes)
            {
                if (kv.Key == null || Time.time > kv.Value)
                {
                    expiredMarkKeys.Add(kv.Key);
                }
            }
            for (int i = 0; i < expiredMarkKeys.Count; i++)
            {
                markedTargetExpireTimes.Remove(expiredMarkKeys[i]);
            }
        }

        private void SetHomingTargetForDuration(Transform target, float duration)
        {
            if (target == null || !target.gameObject.activeInHierarchy) return;
            float validDuration = duration > 0f ? duration : homingFollowDuration;
            activeHomingTarget = target;
            activeHomingExpireTime = Time.time + validDuration;
        }

        private bool TryGetActiveHomingTarget(out Transform target)
        {
            if (activeHomingTarget != null && activeHomingTarget.gameObject.activeInHierarchy && Time.time <= activeHomingExpireTime)
            {
                target = activeHomingTarget;
                return true;
            }

            activeHomingTarget = null;
            target = null;
            return false;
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

            ApplyNormalBulletConfig(nbToolConfig);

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

        private void ApplyNormalBulletConfig(WeaponConfig nbConfig)
        {
            if (nbConfig == null)
            {
                shotInterval = BaseShotInterval;
                comboCooldownDuration = BaseComboCooldownDuration;
                return;
            }

            if (nbConfig.bulletPrefab != null)
            {
                projectileBulletPrefab = nbConfig.bulletPrefab;
            }

            float fireRateMult = Mathf.Max(0.01f, nbConfig.fireRateMultiplier);
            shotInterval = BaseShotInterval / fireRateMult;

            maxComboHits = Mathf.Max(1, nbConfig.comboHits);

            float comboCdMult = Mathf.Max(0f, nbConfig.comboCooldownMultiplier);
            comboCooldownDuration = BaseComboCooldownDuration * comboCdMult;

            if (nbConfig.maxDamage >= nbConfig.minDamage && nbConfig.maxDamage > 0)
            {
                damageRangeMin = nbConfig.minDamage;
                damageRangeMax = nbConfig.maxDamage;
            }
        }

        /// <summary>
        /// 3.4 規格：優先使用 WeaponConfig 的 functionalBulletType 欄位，避免靠字串猜測誤判 AB_Tranq
        /// </summary>
        private void SyncFunctionalBulletFromConfig(WeaponConfig abConfig)
        {
            if (abConfig == null) return;

            activeFunctionalBullet = abConfig.functionalBulletType;
            if (abConfig.bulletPrefab != null)
            {
                functionalBulletPrefab = abConfig.bulletPrefab;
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

        private void LogBlockedReasonOncePerSecond(string reason)
        {
            if (Time.time - lastBlockedLogTime >= 1f)
            {
                lastBlockedLogTime = Time.time;
                Debug.Log($"<color=yellow>[PlayerShooting Debug] 無法生出子彈：{reason}</color>");
            }
        }

        private void Update()
        {
            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            CleanupExpiredMarks();

            // 連段保留 0.5s 檢查：超過 0.5s 未繼續連段僅歸零回待機，不啟動連段冷卻
            if (comboCount > 0 && (Time.time - lastComboHitTime) > comboRetentionDuration)
            {
                ResetCombo();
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

            // 3. 統一由 PlayerShooting 處理 Deployed 下的左鍵長按／點擊射擊與右鍵獨立功能彈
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

        /// <summary>
        /// 3.4 規格：右鍵獨立射出功能彈，冷卻從射出時開始，並中斷連段
        /// </summary>
        private void HandleDeployedRightClick()
        {
            Debug.Log("RightClick triggered");
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.RightClick);
            ResetCombo();

            if (formationState == FormationState.Ready)
            {
                formationState = FormationState.Normal;
                return;
            }

            if (mainCamera == null) mainCamera = Camera.main;
            if (muzzlePoint == null) muzzlePoint = transform;
            if (mainCamera == null) return;

            Vector3 mouseWorldPos = mainCamera.ScreenToWorldPoint(Input.mousePosition);
            mouseWorldPos.z = 0f;
            Vector2 shootDirection = ((Vector2)mouseWorldPos - (Vector2)muzzlePoint.position).normalized;
            if (shootDirection.sqrMagnitude < 0.0001f)
            {
                shootDirection = Vector2.right;
            }

            ShootFunctionalBullet(shootDirection);
        }

        private void ShootFunctionalBullet(Vector2 shootDirection)
        {
            if (activeFunctionalBullet == FunctionalBulletType.None)
            {
                Debug.LogWarning("<color=yellow>[功能彈] 目前未設定功能彈類型（ActiveFunctionalBullet = None）！</color>");
                return;
            }

            if (IsFunctionalBulletOnCooldown(activeFunctionalBullet))
            {
                float remain = GetFunctionalBulletCooldownRemaining(activeFunctionalBullet);
                Debug.Log($"<color=yellow>[功能彈冷卻] {activeFunctionalBullet} 正在冷卻中，剩餘 {remain:F1} 秒！</color>");
                return;
            }

            GameObject prefabToSpawn = functionalBulletPrefab != null ? functionalBulletPrefab : projectileBulletPrefab;
            if (prefabToSpawn == null && nbToolConfig != null && nbToolConfig.bulletPrefab != null)
            {
                prefabToSpawn = nbToolConfig.bulletPrefab;
            }

            if (prefabToSpawn == null)
            {
                LogBlockedReasonOncePerSecond("未指定功能彈 Prefab，無法射出功能彈");
                return;
            }

            // 冷卻從射出時開始
            StartFunctionalBulletCooldown(activeFunctionalBullet);

            string attackId = NextAttackId($"FUNC_{activeFunctionalBullet}");
            float param = GetActiveFunctionalParam(activeFunctionalBullet);

            GameObject proj = Instantiate(prefabToSpawn, muzzlePoint.position, Quaternion.identity);
            Bullet bullet = proj.GetComponent<Bullet>();
            if (bullet != null)
            {
                bullet.Initialize(shootDirection, playerCollider);
                bullet.SetAttackContext(attackId);
                bullet.ConfigureFunctionalBullet(
                    type: activeFunctionalBullet,
                    baseDmg: 0f,
                    basePoise: 0f,
                    partner: partnerController,
                    markWithDurationCallback: (markedObj, dur) => ApplyMarkToTarget(markedObj, dur),
                    triggerPursuitOnFinalHit: false,
                    shootingRef: this,
                    isFunctionalShot: true,
                    customParam: param,
                    homingAcquiredCallback: (targetTr, dur) => SetHomingTargetForDuration(targetTr, dur)
                );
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

            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            if (IsFormationOnCooldown)
            {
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

        private int RollIntegerDamageInRange(int minInclusive, int maxInclusive, int additiveBonus = 0)
        {
            int low = Mathf.Min(minInclusive, maxInclusive);
            int high = Mathf.Max(minInclusive, maxInclusive);
            int rolled = UnityEngine.Random.Range(low, high + 1);
            return rolled + additiveBonus;
        }

        private void Shoot(bool isFromBuffer = false)
        {
            if (muzzlePoint == null) muzzlePoint = transform;
            if (mainCamera == null) mainCamera = Camera.main;

            if (!IsInDeployedMode())
            {
                LogBlockedReasonOncePerSecond($"目前非 Deployed 模式（state={switchManager?.currentState}）");
                return;
            }

            if (IsPartnerDeployingOrExpanding())
            {
                LogBlockedReasonOncePerSecond("夥伴正在放出或展開中");
                return;
            }

            if (mainCamera == null)
            {
                LogBlockedReasonOncePerSecond("找不到 Camera.main");
                return;
            }

            Vector3 mouseWorldPos = mainCamera.ScreenToWorldPoint(Input.mousePosition);
            mouseWorldPos.z = 0f;
            Vector2 shootDirection = ((Vector2)mouseWorldPos - (Vector2)muzzlePoint.position).normalized;
            if (shootDirection.sqrMagnitude < 0.0001f)
            {
                shootDirection = Vector2.right;
            }

            if (formationState == FormationState.Ready)
            {
                if (isFromBuffer || Input.GetMouseButtonDown(0))
                {
                    CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.LeftClick);
                    ShootFormationBullet(shootDirection);
                    formationState = FormationState.Normal;
                }
                else
                {
                    LogBlockedReasonOncePerSecond("處於陣勢彈準備狀態（Ready），請點擊左鍵發射或按 R 取消");
                }
                return;
            }

            if (!CanShootNow)
            {
                if (!isFromBuffer && Input.GetMouseButtonDown(0))
                {
                    CombatInputBuffer.Instance?.StoreBuffer(
                        new BufferedCommand(CombatCommandType.LeftClick, Time.time),
                        isCooldownBuffer: false
                    );
                }
                LogBlockedReasonOncePerSecond($"冷卻或間隔未到（IsComboOnCooldown={IsComboOnCooldown}, nextShotAllowedTime={nextShotAllowedTime:F2}, Time.time={Time.time:F2}）");
                return;
            }

            DevToolsGMAndCsvLogger.Instance?.LogInput($"Shoot Normal (combo:{comboCount}, fromBuffer:{isFromBuffer})");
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
            if (useIntegerDamageRange)
            {
                int rolled = RollIntegerDamageInRange(damageRangeMin, damageRangeMax, 0);
                return rolled * GetCombinedDamageMultiplier();
            }

            int fallbackBase = Mathf.RoundToInt(normalDamage);
            return fallbackBase * GetCombinedDamageMultiplier();
        }

        private void ShootNormalBullet(Vector2 shootDirection)
        {
            comboCount++;
            lastComboHitTime = Time.time;

            bool isFinalComboHit = comboCount >= Mathf.Max(1, maxComboHits);
            float baseDmg = ComputeRolledBaseDamage();
            float basePoise = normalPoiseDamage * GetCombinedPoiseMultiplier();
            string attackId = NextAttackId($"PLY_NORMAL");

            if (projectileBulletPrefab == null && nbToolConfig != null && nbToolConfig.bulletPrefab != null)
            {
                projectileBulletPrefab = nbToolConfig.bulletPrefab;
            }

            if (projectileBulletPrefab != null)
            {
                GameObject proj = Instantiate(projectileBulletPrefab, muzzlePoint.position, Quaternion.identity);
                Bullet bullet = proj.GetComponent<Bullet>();
                if (bullet != null)
                {
                    bullet.Initialize(shootDirection, playerCollider);
                    bullet.SetAttackContext(attackId);
                    bullet.ConfigureFunctionalBullet(
                        type: FunctionalBulletType.None,
                        baseDmg: baseDmg,
                        basePoise: basePoise,
                        partner: partnerController,
                        markWithDurationCallback: null,
                        triggerPursuitOnFinalHit: isFinalComboHit,
                        shootingRef: this,
                        isFunctionalShot: false
                    );

                    if (TryGetActiveHomingTarget(out Transform homingTarget))
                    {
                        bullet.EnableHoming(homingTurnSpeedDegPerSec, hitLayers, forcedTarget: homingTarget);
                    }
                }
            }
            else
            {
                LogBlockedReasonOncePerSecond("未指定子彈 Prefab，略過即時射線命中以符合子彈規則");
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
        /// 僅在實際命中有效目標且夥伴未處於收回狀態時，帶被命中目標觸發追擊
        /// </summary>
        public void TryTriggerPursuitOnTargetHit(GameObject hitTarget, FunctionalBulletType bulletFunctionalType, bool isFinalComboHit)
        {
            if (partnerController == null || hitTarget == null) return;
            if (partnerController.IsRecalledOrRecalling) return;
            if (!IsValidPursuitTarget(hitTarget)) return;

            bool shouldPursuit = isFinalComboHit || bulletFunctionalType == FunctionalBulletType.Pursuit;
            if (shouldPursuit)
            {
                partnerController.TriggerCoopAttack(hitTarget);
            }
        }

        private bool IsValidPursuitTarget(GameObject obj)
        {
            if (obj == null) return false;
            if (obj.CompareTag("Enemy") || obj.CompareTag("Boss")) return true;
            return obj.GetComponentInParent<BossController>() != null;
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