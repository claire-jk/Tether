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

        private Camera mainCamera;
        private Collider2D playerCollider;

        public float FormationCooldownTimer => formationCooldownTimer;
        public bool IsFormationActive => isFormationActive;
        public FormationState CurrentFormationState => formationState;

        private void Awake()
        {
            mainCamera = Camera.main;
            if (muzzlePoint == null) muzzlePoint = transform;
            playerCollider = GetComponent<Collider2D>();
        }

        private void Update()
        {
            // 1. 冷卻倒數
            if (formationCooldownTimer > 0f)
            {
                formationCooldownTimer -= Time.deltaTime;
            }

            // 2. 切換子彈 (Q 鍵)
            HandleBulletSwitch();

            // 3. 按下 R 鍵切換「普通狀態」<->「陣勢彈準備狀態」
            HandleFormationToggleInput();

            // 4. 按下滑鼠左鍵發射
            if (Input.GetMouseButtonDown(0))
            {
                Shoot();
            }
        }

        private void HandleBulletSwitch()
        {
            if (Input.GetKeyDown(KeyCode.Q))
            {
                currentBulletType = (BulletType)(((int)currentBulletType + 1) % 3);
                Debug.Log($"<color=cyan>[射擊系統] 切換子彈類型為：{currentBulletType}</color>");
            }
        }

        /// <summary>
        /// 處理 R 鍵切換準備狀態 (流程圖：普通狀態 <-> 準備狀態)
        /// </summary>
        private void HandleFormationToggleInput()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                // 1. 如果正在冷卻中，按下 R 直接攔截
                if (formationCooldownTimer > 0f)
                {
                    Debug.Log($"<color=yellow>[陣勢彈] 正在冷卻中！剩餘 {formationCooldownTimer:F1} 秒，無法取出！</color>");
                    return;
                }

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
        }

        private void Shoot()
        {
            Vector3 mouseWorldPos = mainCamera.ScreenToWorldPoint(Input.mousePosition);
            mouseWorldPos.z = 0f;
            Vector2 shootDirection = (mouseWorldPos - muzzlePoint.position).normalized;

            // ★ 情況 A：處於「陣勢彈準備狀態」，點擊左鍵直接發射陣勢彈撞擊體！
            if (formationState == FormationState.Ready)
            {
                ShootFormationBullet(shootDirection);
                // 發射後回歸普通狀態 (符合流程圖)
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

            // 發射新陣勢彈前，若場上有舊圈圈則銷毀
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
                    // 再次防呆：生成新圈圈前若已有圈圈則刪除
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