using System.Collections.Generic;
using UnityEngine;
using Tether.Boss;

namespace Tether.Player
{
    public enum BulletType
    {
        Normal,  // 普攻射彈
        Ground,  // 陣勢射彈
        Heal     // 治療射彈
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

    public class PlayerShooting : MonoBehaviour
    {
        [Header("射擊點位與核心引用")]
        [SerializeField] private Transform muzzlePoint; // 槍口位置
        [SerializeField] private PartnerController partnerController;
        [SerializeField] private PlayerController playerController;

        [Header("普攻連段狀態機設定 (03 規格)")]
        [SerializeField] private int maxComboHits = 3;                 // 完整普攻連段段數
        [SerializeField] private float shotInterval = 0.16f;           // 射擊間隔（秒）
        [SerializeField] private float comboRetentionDuration = 0.5f;  // 連段保留時間（0.5s）
        [SerializeField] private float comboCooldownDuration = 0.6f;   // 連段冷卻時間（秒）

        [Header("射擊參數")]
        [SerializeField] private float fireRange = 50f;          // 射程
        [SerializeField] private float normalDamage = 15f;       // 普攻傷害
        [SerializeField] private float normalPoiseDamage = 8f;   // 普攻削韌
        [SerializeField] private float healAmount = 20f;         // 治療量
        [SerializeField] private LayerMask hitLayers;            // 檢測圖層

        [Header("6 種功能彈設定 (抑制/標記/追擊/追蹤/報喪/炸藥)")]
        [SerializeField] private FunctionalBulletType activeFunctionalBullet = FunctionalBulletType.None;
        [SerializeField] private GameObject projectileBulletPrefab; // 可選：若指定則生成實體 Bullet 物件
        [SerializeField] private float explosiveRadius = 2.5f;
        [SerializeField] private float explosiveDamageMultiplier = 1.4f;
        [SerializeField] private float homingTurnSpeedDegPerSec = 360f;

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

        private GameObject currentFormationInstance; // 場上唯一陣勢實例
        private bool isFormationActive = false;       // 是否已在場上觸發

        // 連段狀態機內部變數
        private int comboCount = 0;
        private float nextShotAllowedTime = 0f;
        private float lastComboHitTime = -999f;
        private readonly HashSet<GameObject> markedTargets = new HashSet<GameObject>();

        private Camera mainCamera;
        private Collider2D playerCollider;

        public float FormationCooldownTimer => CooldownManager.Instance != null
            ? CooldownManager.Instance.GetRemainingCooldown(FormationCooldownKey)
            : 0f;

        private bool IsFormationOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(FormationCooldownKey);

        private bool IsComboOnCooldown => CooldownManager.Instance != null
            && CooldownManager.Instance.IsOnCooldown(ComboCooldownKey);

        public bool IsFormationActive => isFormationActive;
        public FormationState CurrentFormationState => formationState;
        public FunctionalBulletType ActiveFunctionalBullet => activeFunctionalBullet;
        public int ComboCount => comboCount;

        private void Awake()
        {
            mainCamera = Camera.main;
            if (muzzlePoint == null) muzzlePoint = transform;
            playerCollider = GetComponent<Collider2D>();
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

            // 快捷切換 6 種功能彈（0: 一般普攻, 1~6: 6 種功能彈）
            HandleFunctionalBulletHotkeys();

            // 1. 按下 R 鍵切換「普通狀態」<->「陣勢彈準備狀態」或收回場上唯一陣勢
            HandleFormationToggleInput();

            // 2. 按下滑鼠左鍵發射
            if (Input.GetMouseButtonDown(0))
            {
                Shoot();
            }

            // 3. 檢查是否有冷卻結束後可消耗的緩衝指令
            TryConsumeBufferedShootingCommand();
        }

        private void HandleFunctionalBulletHotkeys()
        {
            if (Input.GetKeyDown(KeyCode.Alpha0)) SetFunctionalBulletType(FunctionalBulletType.None);
            else if (Input.GetKeyDown(KeyCode.Alpha1)) SetFunctionalBulletType(FunctionalBulletType.Suppression);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) SetFunctionalBulletType(FunctionalBulletType.Mark);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) SetFunctionalBulletType(FunctionalBulletType.Pursuit);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) SetFunctionalBulletType(FunctionalBulletType.Homing);
            else if (Input.GetKeyDown(KeyCode.Alpha5)) SetFunctionalBulletType(FunctionalBulletType.Mourning);
            else if (Input.GetKeyDown(KeyCode.Alpha6)) SetFunctionalBulletType(FunctionalBulletType.Explosive);
        }

        public void SetFunctionalBulletType(FunctionalBulletType type)
        {
            activeFunctionalBullet = type;
            Debug.Log($"<color=cyan>[射擊系統] 切換功能彈為：{activeFunctionalBullet}</color>");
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
            // 00 行動中斷表：普攻連段被跳躍、滑步/衝刺、Q、E、R、右鍵、受擊中斷時，連段計數歸零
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

        private void TryConsumeBufferedShootingCommand()
        {
            if (CombatInputBuffer.Instance == null || !CombatInputBuffer.Instance.HasBufferedCommand) return;

            BufferedCommand buffered = CombatInputBuffer.Instance.CurrentBuffer;
            if (buffered.Type == CombatCommandType.FormationR && !IsFormationOnCooldown)
            {
                if (CombatInputBuffer.Instance.TryConsumeBuffer(out _))
                {
                    ToggleFormationState();
                }
            }
        }

        /// <summary>
        /// 處理 R 鍵切換準備狀態或收回陣勢（場上唯一陣地）
        /// </summary>
        private void HandleFormationToggleInput()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.FormationR);

                // 1. 如果正在冷卻中，存入冷卻保留緩衝（0.15s）
                if (IsFormationOnCooldown)
                {
                    float remaining = FormationCooldownTimer;
                    CombatInputBuffer.Instance?.StoreBuffer(
                        new BufferedCommand(CombatCommandType.FormationR, Time.time),
                        isCooldownBuffer: true
                    );
                    Debug.Log($"<color=yellow>[陣勢彈] 正在冷卻中！剩餘 {remaining:F1} 秒，已保留指令！</color>");
                    return;
                }

                ToggleFormationState();
            }
        }

        private void ToggleFormationState()
        {
            // 2. 如果場上已經有陣勢，按下 R 執行收回並進入冷卻
            if (isFormationActive || currentFormationInstance != null)
            {
                RecallFormation();
                formationState = FormationState.Normal;
                return;
            }

            // 3. 切換準備狀態 <-> 普通狀態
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

        private void Shoot()
        {
            CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.LeftClick);

            if (mainCamera == null) mainCamera = Camera.main;
            if (mainCamera == null) return;

            Vector3 mouseWorldPos = mainCamera.ScreenToWorldPoint(Input.mousePosition);
            mouseWorldPos.z = 0f;
            Vector2 shootDirection = (mouseWorldPos - muzzlePoint.position).normalized;

            // 情況 A：處於「陣勢彈準備狀態」，點擊左鍵射出部署（場上唯一陣地）
            if (formationState == FormationState.Ready)
            {
                ShootFormationBullet(shootDirection);
                formationState = FormationState.Normal;
                return;
            }

            // 檢查射擊間隔與連段冷卻
            if (Time.time < nextShotAllowedTime || IsComboOnCooldown)
            {
                return;
            }

            nextShotAllowedTime = Time.time + shotInterval;

            // 情況 B：普通狀態，執行連段與功能彈射擊
            ShootNormalBullet(shootDirection);
        }

        private void ShootFormationBullet(Vector2 direction)
        {
            if (formationBulletPrefab == null)
            {
                Debug.LogError("<color=red>[射擊系統] 未設定 formationBulletPrefab！</color>");
                return;
            }

            // 確保場上唯一陣地：發射新陣勢前先清除既有陣勢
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

        private void ShootNormalBullet(Vector2 shootDirection)
        {
            comboCount++;
            lastComboHitTime = Time.time;

            // 03 規格：連段小位移 0.5 unit 且不斷連段
            playerController?.TriggerComboStepImpulse(shootDirection);

            bool isFinalComboHit = comboCount >= Mathf.Max(1, maxComboHits);
            bool hitAnyTarget = false;

            if (currentBulletType == BulletType.Normal && projectileBulletPrefab != null)
            {
                GameObject proj = Instantiate(projectileBulletPrefab, muzzlePoint.position, Quaternion.identity);
                Bullet bullet = proj.GetComponent<Bullet>();
                if (bullet != null)
                {
                    float dmgMultiplier = markedTargets.Count > 0 ? 1.0f : 1.0f;
                    bullet.Initialize(shootDirection, playerCollider);
                    bullet.ConfigureFunctionalBullet(
                        activeFunctionalBullet,
                        normalDamage * dmgMultiplier,
                        normalPoiseDamage,
                        partnerController,
                        markedObj => markedTargets.Add(markedObj),
                        explosiveRadius,
                        explosiveDamageMultiplier
                    );
                    if (activeFunctionalBullet == FunctionalBulletType.Homing)
                    {
                        bullet.EnableHoming(homingTurnSpeedDegPerSec, hitLayers);
                    }
                    hitAnyTarget = true;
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
                    hitAnyTarget = true;

                    switch (currentBulletType)
                    {
                        case BulletType.Normal:
                            ProcessNormalAndFunctionalBullet(hitObj, hitPoint, shootDirection);
                            break;
                        case BulletType.Ground:
                            ProcessGroundBullet(hitObj, hitPoint);
                            break;
                        case BulletType.Heal:
                            ProcessHealBullet(hitObj, hitPoint);
                            break;
                    }
                }
            }

            // 最後一發連段命中時，觸發夥伴協同追擊並進入連段冷卻
            if (isFinalComboHit)
            {
                if (hitAnyTarget && partnerController != null)
                {
                    partnerController.TriggerCoopAttack();
                }
                ExpireComboAndStartCooldown();
            }

            if (currentBulletType != BulletType.Normal)
            {
                currentBulletType = BulletType.Normal;
            }
        }

        private void ProcessNormalAndFunctionalBullet(GameObject target, Vector2 hitPoint, Vector2 shootDirection)
        {
            float dmg = normalDamage;
            float poise = normalPoiseDamage;

            switch (activeFunctionalBullet)
            {
                case FunctionalBulletType.Suppression:
                    // 抑制彈：強化削韌壓制
                    poise *= 1.8f;
                    dmg *= 0.9f;
                    break;

                case FunctionalBulletType.Mark:
                    // 標記彈：標記目標，後續命中增傷
                    markedTargets.Add(target);
                    dmg *= 1.1f;
                    break;

                case FunctionalBulletType.Pursuit:
                    // 追擊彈：命中直接召喚夥伴協同追擊
                    dmg *= 1.15f;
                    partnerController?.TriggerCoopAttack();
                    break;

                case FunctionalBulletType.Homing:
                    // 追蹤彈：額外精準度加成
                    dmg *= 1.05f;
                    break;

                case FunctionalBulletType.Mourning:
                    // 報喪彈：疊加報喪彈 DOT
                    StatusEffectSystem statusSys = target.GetComponent<StatusEffectSystem>();
                    if (statusSys == null) statusSys = target.GetComponentInParent<StatusEffectSystem>();
                    statusSys?.ApplyMourningMark("MourningBullet");
                    break;

                case FunctionalBulletType.Explosive:
                    // 炸藥彈：以命中點為圓心造成範圍爆炸傷害與削韌
                    ApplyExplosiveSplash(hitPoint, shootDirection);
                    return;

                case FunctionalBulletType.None:
                default:
                    break;
            }

            if (markedTargets.Contains(target) && activeFunctionalBullet != FunctionalBulletType.Mark)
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
                canBeParried: false
            );

            CombatHitUtility.SendHit(target, hitInfo);
        }

        private void ApplyExplosiveSplash(Vector2 center, Vector2 direction)
        {
            Collider2D[] splashHits = Physics2D.OverlapCircleAll(center, explosiveRadius, hitLayers);
            foreach (var col in splashHits)
            {
                if (col == null) continue;
                CombatHitInfo splashInfo = new CombatHitInfo(
                    damage: normalDamage * explosiveDamageMultiplier,
                    poiseDamage: normalPoiseDamage * 1.5f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.PlayerBullet,
                    attacker: gameObject,
                    hitDirection: direction,
                    canBeParried: false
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

        private void ProcessHealBullet(GameObject target, Vector2 hitPoint)
        {
            if (target.CompareTag("Partner"))
            {
                var partner = target.GetComponent<PartnerController>();
                if (partner == null) partner = target.GetComponentInParent<PartnerController>();
                if (partner != null) partner.RepairHealth(healAmount);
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