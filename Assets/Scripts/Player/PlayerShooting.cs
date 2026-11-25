using UnityEngine;

namespace Tether.Player
{
    public enum BulletType
    {
        Normal,  // 普攻射彈
        Ground,  // 陣勢射彈
        Heal     // 治療射彈
    }

    public enum FormationState
    {
        Normal,  // 普通狀態 (未取出陣勢彈)
        Ready    // 陣勢彈準備狀態 (按下 R 後)
    }

    public class PlayerShooting : MonoBehaviour
    {
        [Header("射擊點位設定")]
        [SerializeField] private Transform muzzlePoint; // 槍口位置

        [Header("射擊參數")]
        [SerializeField] private float fireRange = 50f;     // 射程
        [SerializeField] private float normalDamage = 15f;  // 普攻傷害
        [SerializeField] private float healAmount = 20f;    // 治療量
        [SerializeField] private LayerMask hitLayers;       // 檢測圖層

        [Header("陣勢彈 (Ground Formation) 設定")]
        [SerializeField] private GameObject formationPrefab;       // 陣勢彈 / 陣地範圍 Prefab
        [SerializeField] private GameObject formationBulletPrefab; // 飛行的陣勢彈子彈 Prefab (需掛載 Bullet.cs)
        [SerializeField] private float formationCooldown = 5f;     // 冷卻時間 (秒)

        [Header("當前狀態")]
        [SerializeField] private BulletType currentBulletType = BulletType.Normal;
        [SerializeField] private FormationState formationState = FormationState.Normal;

        private GameObject currentFormationInstance; // 場上當前存在的陣勢彈實例
        private float formationCooldownTimer = 0f;    // 冷卻計時器
        private bool isFormationActive = false;       // 是否已在場上觸發

        // 00 總覽：連段計數（被跳躍、滑步/衝刺、Q、E、R、右鍵、受擊中斷時歸零）
        private int comboCount = 0;

        private Camera mainCamera;
        private Collider2D playerCollider;

        public float FormationCooldownTimer => formationCooldownTimer;
        public bool IsFormationActive => isFormationActive;
        public FormationState CurrentFormationState => formationState;
        public int ComboCount => comboCount;

        private void Awake()
        {
            mainCamera = Camera.main;
            if (muzzlePoint == null) muzzlePoint = transform;
            playerCollider = GetComponent<Collider2D>();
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

            // 1. 冷卻倒數
            if (formationCooldownTimer > 0f)
            {
                formationCooldownTimer -= Time.deltaTime;
                if (formationCooldownTimer < 0f) formationCooldownTimer = 0f;
            }

            // 2. 按下 R 鍵切換「普通狀態」<->「陣勢彈準備狀態」
            HandleFormationToggleInput();

            // 3. 按下滑鼠左鍵發射
            if (Input.GetMouseButtonDown(0))
            {
                Shoot();
            }

            // 4. 檢查是否有冷卻結束後可消耗的緩衝指令
            TryConsumeBufferedShootingCommand();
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
            if (buffered.Type == CombatCommandType.FormationR && formationCooldownTimer <= 0f)
            {
                if (CombatInputBuffer.Instance.TryConsumeBuffer(out _))
                {
                    ToggleFormationState();
                }
            }
        }

        /// <summary>
        /// 處理 R 鍵切換準備狀態 (流程圖：普通狀態 <-> 準備狀態)
        /// </summary>
        private void HandleFormationToggleInput()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                CombatInputBuffer.Instance?.NotifyInterrupt(InterruptCause.FormationR);

                // 1. 如果正在冷卻中，存入冷卻保留緩衝（0.15s）
                if (formationCooldownTimer > 0f)
                {
                    CombatInputBuffer.Instance?.StoreBuffer(
                        new BufferedCommand(CombatCommandType.FormationR, Time.time),
                        isCooldownBuffer: true
                    );
                    Debug.Log($"<color=yellow>[陣勢彈] 正在冷卻中！剩餘 {formationCooldownTimer:F1} 秒，已保留指令！</color>");
                    return;
                }

                ToggleFormationState();
            }
        }

        private void ToggleFormationState()
        {
            // 2. 如果場上已經有陣勢（圈圈），按下 R 執行收回並進入冷卻
            if (isFormationActive)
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

            // ★ 情況 A：處於「陣勢彈準備狀態」，點擊左鍵直接發射陣勢彈撞擊體！
            if (formationState == FormationState.Ready)
            {
                ShootFormationBullet(shootDirection);
                formationState = FormationState.Normal;
                return;
            }

            // ★ 情況 B：普通狀態，執行一般的射擊 (普攻/治療/地面)
            ShootNormalBullet(shootDirection);
        }

        private void ShootFormationBullet(Vector2 direction)
        {
            if (formationBulletPrefab == null)
            {
                Debug.LogError("<color=red>[射擊系統] 未設定 formationBulletPrefab！</color>");
                return;
            }

            if (currentFormationInstance != null)
            {
                Destroy(currentFormationInstance);
                currentFormationInstance = null;
            }

            GameObject bulletObj = Instantiate(formationBulletPrefab, muzzlePoint.position, Quaternion.identity);
            Bullet bulletScript = bulletObj.GetComponent<Bullet>();

            if (bulletScript != null)
            {
                bulletScript.InitializeAsFormationBullet(direction, playerCollider, formationPrefab, (createdFormation) =>
                {
                    if (currentFormationInstance != null)
                    {
                        Destroy(currentFormationInstance);
                    }

                    currentFormationInstance = createdFormation;
                    isFormationActive = true;

                    formationCooldownTimer = formationCooldown;
                    Debug.Log($"<color=yellow>[陣勢彈] 陣勢已展開，開始進入 {formationCooldown} 秒冷卻！</color>");
                });
            }

            formationState = FormationState.Normal;
        }

        private void ShootNormalBullet(Vector2 shootDirection)
        {
            comboCount++;

            RaycastHit2D hit = Physics2D.Raycast(muzzlePoint.position, shootDirection, fireRange, hitLayers);
            Debug.DrawLine(muzzlePoint.position, muzzlePoint.position + (Vector3)shootDirection * fireRange, Color.red, 0.1f);

            if (hit.collider != null)
            {
                Vector2 hitPoint = hit.point;
                GameObject hitObj = hit.collider.gameObject;

                switch (currentBulletType)
                {
                    case BulletType.Normal:
                        ProcessNormalBullet(hitObj, hitPoint);
                        break;
                    case BulletType.Ground:
                        ProcessGroundBullet(hitObj, hitPoint);
                        break;
                    case BulletType.Heal:
                        ProcessHealBullet(hitObj, hitPoint);
                        break;
                }
            }

            if (currentBulletType != BulletType.Normal)
            {
                currentBulletType = BulletType.Normal;
            }
        }

        private void ProcessNormalBullet(GameObject target, Vector2 hitPoint)
        {
            if (target.CompareTag("Boss") || target.CompareTag("Enemy"))
            {
                var boss = target.GetComponentInParent<Boss.BossController>();
                if (boss != null) boss.TakeDamage(normalDamage);
            }
        }

        private void ProcessGroundBullet(GameObject target, Vector2 hitPoint)
        {
            if (target.CompareTag("Ground"))
            {
                if (currentFormationInstance != null) Destroy(currentFormationInstance);
                if (formationPrefab != null) currentFormationInstance = Instantiate(formationPrefab, hitPoint, Quaternion.identity);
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
            if (currentFormationInstance != null) Destroy(currentFormationInstance);
            isFormationActive = false;
            formationCooldownTimer = formationCooldown;
        }
    }
}