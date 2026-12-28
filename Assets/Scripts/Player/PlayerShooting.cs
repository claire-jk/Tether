using System;
using System.Collections.Generic;
using Tether.Boss;
using Tether.Player;
using Unity.VisualScripting;
using UnityEngine;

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

        [Header("切換硬直與放出期間限制 (17 規格對齊)")]
        [SerializeField] private float deploySwitchStiffDuration = 0.1f; // 模式切換硬直 0.1s
        [SerializeField] private bool useLegacyFullDeployLock = false;   // 保留相容開關：若企劃確認需全程鎖定可勾選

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
        [SerializeField] private GameObject functionalBulletPrefab; // 功能彈實體 Bullet 物件 Prefab（未指定時 fallback 用 projectileBulletPrefab）
        [SerializeField] private float functionalBulletHomingDetectRadius = 15f; // 功能彈追蹤索敵半徑（<=0 時用 fireRange）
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

        [Header("3.5 陣勢彈 (Ground Formation) 設定")]
        [SerializeField] private GameObject formationPrefab;       // 陣地範圍 Prefab（需掛載 FormationArea.cs）
        [SerializeField] private GameObject formationBulletPrefab; // 飛行的陣勢彈子彈 Prefab（需掛載 Bullet.cs）
        [SerializeField] private FormationEffectType selectedFormationEffect = FormationEffectType.FB_Normal;
        [SerializeField] private float formationCooldown = 10f;    // 冷卻時間（FB_Normal=10, FB_Haste=30, FB_Heal=60）

        [Header("當前狀態")]
        [SerializeField] private BulletType currentBulletType = BulletType.Normal;
        [SerializeField] private FormationState formationState = FormationState.Normal;

        private const string FormationCooldownKey = "Player_Formation";
        private const string ComboCooldownKey = "Player_ComboCooldown";
        private const string FunctionalBulletCooldownKeyPrefix = "Player_FuncBullet_";

        private GameObject currentFormationInstance; // 場上唯一陣勢實例
        private FormationArea currentFormationArea;
        private bool isFormationActive = false;       // 是否已在場上存在

        // 連段狀態機內部變數
        private int comboCount = 0;
        private int shotSequenceCounter = 0;
        private float nextShotAllowedTime = 0f;
        private float lastComboHitTime = -999f;
        private float lastBlockedLogTime = -999f;
        private float deployLockUntilTime = -999f;
        private bool wasInDeployedModeLastFrame = true;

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

        public float FormationCooldownDuration => ResolveFormationCooldownDuration();

        public float ActiveFunctionalBulletCooldownRemaining =>
            GetFunctionalBulletCooldownRemaining(activeFunctionalBullet);

        private bool IsFormationOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(FormationCooldownKey);

        private bool IsComboOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(ComboCooldownKey);

        private bool CanShootNow => Time.time >= nextShotAllowedTime && !IsComboOnCooldown;

        /// <summary>射出子彈時觸發，供角色外觀播放後座力；true 為重後座力（最後一發、功能彈、陣勢彈）。</summary>
        public event Action<bool> OnShotFired;
        public Transform MuzzlePoint => muzzlePoint;

        public bool IsFormationActive => currentFormationInstance != null && isFormationActive;
        public FormationState CurrentFormationState => formationState;
        public FunctionalBulletType ActiveFunctionalBullet => activeFunctionalBullet;
        public FormationEffectType SelectedFormationEffect => selectedFormationEffect;
        /// <summary>目前普攻彈的屍鍛工具編號（NB_…），沒有裝備時為 null。</summary>
        public string NormalBulletId => nbToolConfig != null ? nbToolConfig.weaponId : null;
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
            wasInDeployedModeLastFrame = IsInDeployedMode();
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

        private float GetHasteDivisor()
        {
            if (currentFormationInstance == null || currentFormationArea == null) return 1f;
            Transform playerTr = playerController != null ? playerController.transform : transform;
            return currentFormationArea.GetActiveHasteDivisorForPlayer(playerTr);
        }

        private float GetEffectiveShotInterval()
        {
            return shotInterval / GetHasteDivisor();
        }

        private float GetEffectiveComboCooldownDuration()
        {
            return comboCooldownDuration / GetHasteDivisor();
        }

        private float GetDefaultFormationCooldown(FormationEffectType type)
        {
            switch (type)
            {
                case FormationEffectType.FB_Haste: return 30f;
                case FormationEffectType.FB_Heal: return 60f;
                case FormationEffectType.FB_Normal:
                default: return 10f;
            }
        }

        private float ResolveFormationCooldownDuration()
        {
            if (fbToolConfig != null && fbToolConfig.formationEffectType == selectedFormationEffect && fbToolConfig.formationCooldown > 0f)
            {
                return fbToolConfig.formationCooldown;
            }
            return formationCooldown > 0f ? formationCooldown : GetDefaultFormationCooldown(selectedFormationEffect);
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
            if (type == FunctionalBulletType.Mark)
            {
                if (abToolConfig != null && abToolConfig.functionalBulletType == FunctionalBulletType.Mark && abToolConfig.markDuration > 0f)
                {
                    return abToolConfig.markDuration;
                }
                return markDuration;
            }

            if (abToolConfig != null && abToolConfig.functionalBulletType == type && abToolConfig.functionalParam > 0f)
            {
                return abToolConfig.functionalParam;
            }

            switch (type)
            {
                case FunctionalBulletType.Suppression: return 170f;
                case FunctionalBulletType.Homing: return homingFollowDuration;
                default: return 0f;
            }
        }

        public float GetMarkDamageBonus(GameObject target, DamageSourceType sourceType, bool isContinuousDamage = false)
        {
            if (isContinuousDamage || target == null) return 0f;
            if (sourceType == DamageSourceType.StatusEffect) return 0f;
            if (sourceType != DamageSourceType.PlayerBullet && sourceType != DamageSourceType.PartnerAttack) return 0f;

            CleanupExpiredMarks();
            if (markedTargetExpireTimes.TryGetValue(target, out float expireTime) && Time.time <= expireTime)
            {
                if (abToolConfig != null && abToolConfig.functionalBulletType == FunctionalBulletType.Mark && abToolConfig.markDamageBonus > 0f)
                {
                    return abToolConfig.markDamageBonus;
                }
                return markDamageBonus;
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

            if (fbToolConfig != null)
            {
                selectedFormationEffect = fbToolConfig.formationEffectType;
                formationCooldown = fbToolConfig.formationCooldown > 0f
                    ? fbToolConfig.formationCooldown
                    : GetDefaultFormationCooldown(selectedFormationEffect);
                if (fbToolConfig.bulletPrefab != null)
                {
                    formationBulletPrefab = fbToolConfig.bulletPrefab;
                }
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
            if (Time.time < deployLockUntilTime)
            {
                return true;
            }

            if (!useLegacyFullDeployLock)
            {
                return false;
            }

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

            if (currentFormationInstance == null)
            {
                isFormationActive = false;
                currentFormationArea = null;
            }

            if (comboCount > 0 && (Time.time - lastComboHitTime) > comboRetentionDuration)
            {
                ResetCombo("RetentionExpired");
            }

            bool inDeployedMode = IsInDeployedMode();
            if (inDeployedMode && !wasInDeployedModeLastFrame)
            {
                deployLockUntilTime = Time.time + Mathf.Max(0f, deploySwitchStiffDuration);
            }
            wasInDeployedModeLastFrame = inDeployedMode;

            if (!inDeployedMode)
            {
                // 依 2.2 規格：切到防禦模式時保留陣勢彈取出（Ready）狀態
                return;
            }

            if (IsPartnerDeployingOrExpanding())
            {
                return;
            }

            TryConsumeBufferedLeftClick();
            HandleFormationToggleInput();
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
            if (!IsInDeployedMode() || IsPartnerDeployingOrExpanding())
            {
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.RightClick);
            ResetCombo("RightClick");

            // 依規格：陣勢彈取出狀態只影響左鍵，右鍵仍射擊功能彈且不退出取出狀態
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
                Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_Deny);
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

            StartFunctionalBulletCooldown(activeFunctionalBullet);

            string attackId = NextAttackId($"FUNC_{activeFunctionalBullet}");
            float param = GetActiveFunctionalParam(activeFunctionalBullet);
            float cdDuration = GetFunctionalBulletCooldownDuration(activeFunctionalBullet);

            DevToolsGMAndCsvLogger.Instance?.LogInput($"Use FuncBullet -> {activeFunctionalBullet}");
            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "03_Combat",
                "FunctionalBulletUsed",
                $"Type={activeFunctionalBullet},Cooldown={cdDuration:F1}s,Param={param:F1},AttackId={attackId}"
            );

            GameObject proj = Instantiate(prefabToSpawn, muzzlePoint.position, Quaternion.identity);
            OnShotFired?.Invoke(true);
            Tether.Audio.CombatAudio.SpecialShot(muzzlePoint.position);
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

                // 依 3.4 規格：目標是敵人的功能彈以追蹤子彈飛行；炸藥彈維持直線飛行
                if (activeFunctionalBullet != FunctionalBulletType.Explosive)
                {
                    float detectRadius = functionalBulletHomingDetectRadius > 0f
                        ? functionalBulletHomingDetectRadius
                        : fireRange;
                    bullet.EnableHoming(homingTurnSpeedDegPerSec, hitLayers, detectRadius);
                }
            }
        }

        public bool SetBulletType(BulletType type, bool isAtRestPoint = false)
        {
            if (!isAtRestPoint)
            {
                Debug.LogWarning("<color=yellow>[PlayerShooting] 只能在休息點切換基礎彈種，戰鬥中禁止切換！</color>");
                return false;
            }

            currentBulletType = type;
            Debug.Log($"<color=cyan>[射擊系統]（休息點）設定基礎彈種為：{currentBulletType}</color>");
            return true;
        }

        public bool SetFunctionalBulletType(FunctionalBulletType type, bool isAtRestPoint = false)
        {
            if (!isAtRestPoint)
            {
                Debug.LogWarning("<color=yellow>[PlayerShooting] 只能在休息點切換功能彈，戰鬥中禁止切換！</color>");
                return false;
            }

            activeFunctionalBullet = type;
            Debug.Log($"<color=cyan>[射擊系統]（休息點）設定功能彈為：{activeFunctionalBullet}</color>");
            return true;
        }

        public bool SetFormationEffectType(FormationEffectType effectType, bool isAtRestPoint = false)
        {
            if (!isAtRestPoint)
            {
                Debug.LogWarning("<color=yellow>[PlayerShooting] 只能在休息點切換陣勢效果，戰鬥中禁止切換！</color>");
                return false;
            }

            selectedFormationEffect = effectType;
            Debug.Log($"<color=cyan>[射擊系統]（休息點）設定陣勢效果為：{selectedFormationEffect}</color>");
            return true;
        }

        private void ExpireComboAndStartCooldown()
        {
            comboCount = 0;
            CooldownManager.Instance?.StartCooldown(ComboCooldownKey, GetEffectiveComboCooldownDuration());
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
                    ResetCombo($"Interrupt:{cause}");
                    break;
            }
        }

        public void ResetCombo(string reason = "ManualOrComboComplete")
        {
            if (comboCount > 0 && reason != "ComboComplete")
            {
                DevToolsGMAndCsvLogger.Instance?.LogEvent(
                    "03_Combat",
                    "ComboInterrupted",
                    $"PrevCombo={comboCount},Reason={reason}"
                );
            }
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
                Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_Deny);
                Debug.Log($"<color=yellow>[陣勢彈] 正在冷卻中！剩餘 {FormationCooldownTimer:F1} 秒（R 鍵無效且不保留冷卻緩衝）</color>");
                return;
            }

            ToggleFormationState();
        }

        private void ToggleFormationState()
        {
            if (formationState == FormationState.Ready)
            {
                formationState = FormationState.Normal;
                Debug.Log("<color=gray>[射擊系統] 退出陣勢彈準備狀態，回到【普通狀態】（不進冷卻）</color>");
                return;
            }

            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.FormationR);
            formationState = FormationState.Ready;
            Debug.Log("<color=yellow>[射擊系統] 按下 R：進入【陣勢彈準備狀態】，請點擊左鍵發射！</color>");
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
                LogBlockedReasonOncePerSecond("切換硬直或放出限制中，暫時無法射擊");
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
            nextShotAllowedTime = Time.time + GetEffectiveShotInterval();
            ShootNormalBullet(shootDirection);
        }

        private void ShootFormationBullet(Vector2 direction)
        {
            if (formationBulletPrefab == null)
            {
                Debug.LogError("<color=red>[射擊系統] 未設定 formationBulletPrefab！</color>");
                return;
            }

            float cdDuration = ResolveFormationCooldownDuration();
            if (cdDuration > 0f)
            {
                CooldownManager.Instance?.StartCooldown(FormationCooldownKey, cdDuration);
            }

            GameObject bulletObj = Instantiate(formationBulletPrefab, muzzlePoint.position, Quaternion.identity);
            OnShotFired?.Invoke(true);
            Tether.Audio.CombatAudio.SpecialShot(muzzlePoint.position);
            Bullet bulletScript = bulletObj.GetComponent<Bullet>();

            if (bulletScript != null)
            {
                bulletScript.InitializeAsFormationBullet(direction, playerCollider, formationPrefab, (createdFormation) =>
                {
                    FormationEffectType deployedEffect = selectedFormationEffect;
                    float deployedRadius = 0f;

                    if (createdFormation != null)
                    {
                        FormationArea area = createdFormation.GetComponent<FormationArea>();
                        if (area != null)
                        {
                            area.ConfigureFromWeaponConfig(fbToolConfig, this);
                            if (fbToolConfig == null)
                            {
                                area.EffectType = selectedFormationEffect;
                            }
                            deployedEffect = area.EffectType;
                            deployedRadius = area.Radius;
                            currentFormationArea = area;
                        }
                        else
                        {
                            currentFormationArea = null;
                        }
                    }

                    ReplaceExistingFormationWithNew(createdFormation);

                    Vector3 pos = createdFormation != null ? createdFormation.transform.position : Vector3.zero;
                    DevToolsGMAndCsvLogger.Instance?.LogInput($"Deploy Formation -> {deployedEffect}");
                    DevToolsGMAndCsvLogger.Instance?.LogEvent(
                        "03_Combat",
                        "FormationDeployed",
                        $"Effect={deployedEffect},Radius={deployedRadius:F1},Pos=({pos.x:F2},{pos.y:F2})"
                    );
                    Debug.Log($"<color=yellow>[陣勢彈] 新陣地已部署（{deployedEffect}），已替換舊陣地！</color>");
                });
            }

            formationState = FormationState.Normal;
        }

        private void ReplaceExistingFormationWithNew(GameObject newFormation)
        {
            if (currentFormationInstance != null && currentFormationInstance != newFormation)
            {
                Destroy(currentFormationInstance);
            }

            currentFormationInstance = newFormation;
            isFormationActive = currentFormationInstance != null;
            if (isFormationActive && currentFormationArea == null)
            {
                currentFormationArea = currentFormationInstance.GetComponent<FormationArea>();
            }
        }

        private float GetCombinedDamageMultiplier()
        {
            float mult = 1f;
            if (nbToolConfig != null && nbToolConfig.damageMultiplier > 0f) mult *= nbToolConfig.damageMultiplier;
            return mult;
        }

        private float GetCombinedPoiseMultiplier()
        {
            float mult = 1f;
            if (nbToolConfig != null && nbToolConfig.poiseMultiplier > 0f) mult *= nbToolConfig.poiseMultiplier;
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
            float poiseMult = (nbToolConfig != null && nbToolConfig.poiseMultiplier > 0f) ? nbToolConfig.poiseMultiplier : 1f;
            float basePoise = PoiseRatioSettings.CalculatePoise(baseDmg) * poiseMult;
            string attackId = NextAttackId($"PLY_NORMAL");

            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "03_Combat",
                "NormalBulletShot",
                $"Combo={comboCount}/{Mathf.Max(1, maxComboHits)},IsFinal={isFinalComboHit},Dmg={baseDmg:F1},Poise={basePoise:F1},AttackId={attackId}"
            );

            if (projectileBulletPrefab == null && nbToolConfig != null && nbToolConfig.bulletPrefab != null)
            {
                projectileBulletPrefab = nbToolConfig.bulletPrefab;
            }

            if (projectileBulletPrefab != null)
            {
                GameObject proj = Instantiate(projectileBulletPrefab, muzzlePoint.position, Quaternion.identity);
                OnShotFired?.Invoke(isFinalComboHit);
                Tether.Audio.CombatAudio.NormalShot(nbToolConfig, isFinalComboHit, muzzlePoint.position);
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

        public void TryTriggerPursuitOnTargetHit(GameObject hitTarget, FunctionalBulletType bulletFunctionalType, bool isFinalComboHit)
        {
            if (partnerController == null || hitTarget == null) return;
            if (partnerController.IsRecalledOrRecalling) return;
            if (!IsValidPursuitTarget(hitTarget)) return;

            if (bulletFunctionalType == FunctionalBulletType.Pursuit)
            {
                partnerController.TriggerCoopAttack(hitTarget, PursuitTriggerSource.PursuitBullet);
            }
            else if (isFinalComboHit)
            {
                partnerController.TriggerCoopAttack(hitTarget, PursuitTriggerSource.FinalComboHit);
            }
        }

        private bool IsValidPursuitTarget(GameObject obj)
        {
            if (obj == null) return false;
            if (obj.CompareTag("Enemy") || obj.CompareTag("Boss")) return true;
            return obj.GetComponentInParent<BossController>() != null
                || obj.GetComponentInParent<MinionController>() != null;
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
                currentFormationArea = null;
            }

            isFormationActive = false;
        }
    }
}