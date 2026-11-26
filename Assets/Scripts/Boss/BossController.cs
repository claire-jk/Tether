using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// Boss 憤怒值階段枚舉 (GDD 4 Phase Cycle)
    /// </summary>
    public enum AngerPhase
    {
        Calm,       // 平靜 (暗紅)
        Berserk,    // 狂暴 (藍黑燃燒)
        Angry,      // 憤怒 (亮紅)
        Breakdown   // 爆條 / 破防狀態 (灰碎玻璃)
    }

    public class BossController : MonoBehaviour, IDamageable
    {
        [Header("核心組件引用")]
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform partnerTransform;
        [SerializeField] private SpriteRenderer spriteRenderer;

        [Header("血量與破防 (PBR) 機制")]
        [SerializeField] private float maxHealth = 10000f; // ★【企劃修改】：預設血量調整為 10000
        [SerializeField] private float maxPoise = 100f;    // 削韌上限
        private float currentHealth;
        private float currentPoise;
        private bool isDead = false;

        [Header("頭頂 UI 血條")]
        [SerializeField] private EnemyHealthBar healthBar; // ★【新增】：拖入 UI 血條組件

        [Header("憤怒值機制 (Anger System)")]
        [SerializeField] private float maxAnger = 100f;
        private float currentAnger = 0f;
        private AngerPhase currentAngerPhase = AngerPhase.Calm;

        [Header("招式Prefab與設定")]
        [SerializeField] private GameObject projectilePrefab;
        public GameObject ProjectilePrefab => projectilePrefab;

        // 招式 State 實例
        public BossChainsawSweepState LowSweepState { get; private set; }
        public BossChainsawSweepState HighSweepState { get; private set; }
        public BossThrowState ThrowState { get; private set; }
        public BossDashAttackState DashAttackState { get; private set; }
        public BossBackhandState BackhandState { get; private set; }
        public BossHarpoonPullState HarpoonPullState { get; private set; }

        // UI 事件（當血量、削韌、憤怒值或階段改變時通知 UI）
        public System.Action<float, float> OnHealthChanged;
        public System.Action<float, float> OnPoiseChanged;
        public System.Action<float, float, AngerPhase> OnAngerChanged;
        public System.Action OnPoiseBroken;

        // FSM 狀態機
        public BossStateMachine StateMachine { get; private set; }
        public BossIdleState IdleState { get; private set; }
        public BossChaseState ChaseState { get; private set; }
        public BossAttackState AttackState { get; private set; }

        public bool IsAlive => !isDead && currentHealth > 0f;
        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealth;
        public float CurrentPoise => currentPoise;
        public float MaxPoise => maxPoise;
        public float CurrentAnger => currentAnger;
        public float MaxAnger => maxAnger;
        public AngerPhase CurrentAngerPhase => currentAngerPhase;
        public Transform PlayerTransform => playerTransform;
        public Transform PartnerTransform => partnerTransform;

        private void Awake()
        {
            currentHealth = maxHealth;
            currentPoise = 0f;
            currentAnger = 0f;
            isDead = false;

            StateMachine = new BossStateMachine();
            IdleState = new BossIdleState(this);
            ChaseState = new BossChaseState(this);
            AttackState = new BossAttackState(this);

            // 階段 1 招式
            LowSweepState = new BossChainsawSweepState(this, SweepType.Low);
            HighSweepState = new BossChainsawSweepState(this, SweepType.High);
            ThrowState = new BossThrowState(this);

            // 階段 2 招式
            DashAttackState = new BossDashAttackState(this);
            BackhandState = new BossBackhandState(this);
            HarpoonPullState = new BossHarpoonPullState(this);
        }

        private void Start()
        {
            StateMachine.Initialize(IdleState);
            UpdateAngerPhase();

            // ★【新增】：初始化 UI 血條 (血量 10000，長度 1.5 倍敵人寬度)
            if (healthBar != null)
            {
                healthBar.Setup(transform, maxHealth, 1.5f);
                OnHealthChanged += healthBar.UpdateHealth; // 自動綁定血量變化事件
            }

            // 初始化 UI 顯示
            OnHealthChanged?.Invoke(currentHealth, maxHealth);
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);
        }

        private void OnDestroy()
        {
            // 良好習慣：物件銷毀時解除事件訂閱，防止記憶體洩漏
            if (healthBar != null)
            {
                OnHealthChanged -= healthBar.UpdateHealth;
            }
        }

        private void Update()
        {
            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.LogicUpdate();

            // ★【新增】：每一幀都進行轉向判定，讓 Boss 專心盯著玩家
            HandleFacing();

            // =================【階段 1 測試按鍵】=================
            if (Input.GetKeyDown(KeyCode.Alpha1)) StateMachine.ChangeState(LowSweepState);
            if (Input.GetKeyDown(KeyCode.Alpha2)) StateMachine.ChangeState(HighSweepState);
            if (Input.GetKeyDown(KeyCode.Alpha3)) StateMachine.ChangeState(ThrowState);

            // =================【階段 2 測試按鍵】=================
            if (Input.GetKeyDown(KeyCode.Alpha4)) StateMachine.ChangeState(DashAttackState);
            if (Input.GetKeyDown(KeyCode.Alpha5)) StateMachine.ChangeState(BackhandState);
            if (Input.GetKeyDown(KeyCode.Alpha6)) StateMachine.ChangeState(HarpoonPullState);
        }

        private void FixedUpdate()
        {
            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.PhysicsUpdate();
        }

        #region Boss 視覺與轉向控制

        private void HandleFacing()
        {
            // 如果沒抓到 playerTransform，就嘗試去場景中尋找一次
            if (playerTransform == null)
            {
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null)
                {
                    playerTransform = playerObj.transform;
                }
                return; // 如果還找不到就先跳過
            }

            // 如果有設定 spriteRenderer，就根據玩家在左邊還是右邊來翻轉圖片
            if (spriteRenderer != null)
            {
                // 如果玩家在 Boss 的右邊 -> 圖片不翻轉 (true)
                if (playerTransform.position.x > transform.position.x)
                {
                    spriteRenderer.flipX = true;
                }
                // 如果玩家在 Boss 的左邊 -> 圖片左右翻轉 (false)
                else
                {
                    spriteRenderer.flipX = false;
                }
            }
        }

        #endregion

        #region 憤怒值、削韌與血量控制

        public void AddAnger(float amount)
        {
            currentAnger = Mathf.Clamp(currentAnger + amount, 0f, maxAnger);
            UpdateAngerPhase();
        }

        public void ReduceAnger(float amount)
        {
            currentAnger = Mathf.Clamp(currentAnger - amount, 0f, maxAnger);
            UpdateAngerPhase();
        }

        private void UpdateAngerPhase()
        {
            float ratio = currentAnger / maxAnger;

            // 根據累積百分比判定 4 階段
            if (ratio >= 1.0f) currentAngerPhase = AngerPhase.Breakdown;
            else if (ratio >= 0.7f) currentAngerPhase = AngerPhase.Angry;
            else if (ratio >= 0.35f) currentAngerPhase = AngerPhase.Berserk;
            else currentAngerPhase = AngerPhase.Calm;

            // 廣播給 UI 更新
            OnAngerChanged?.Invoke(currentAnger, maxAnger, currentAngerPhase);
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (!IsAlive) return;

            TakeDamage(hitInfo.Damage);
            if (!IsAlive) return;

            if (hitInfo.PoiseDamage > 0f)
            {
                ApplyPoiseDamage(hitInfo.PoiseDamage);
            }
        }

        public void ApplyPoiseDamage(float poiseAmount)
        {
            if (!IsAlive || poiseAmount <= 0f || maxPoise <= 0f) return;

            currentPoise = Mathf.Min(maxPoise, currentPoise + poiseAmount);
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);

            Debug.Log($"<color=magenta>[Boss] 受到 {poiseAmount} 點削韌！當前削韌：{currentPoise}/{maxPoise}</color>");

            if (currentPoise >= maxPoise)
            {
                currentPoise = 0f;
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);
                OnPoiseBroken?.Invoke();
                Debug.Log("<color=yellow>[Boss] 削韌值達上限，觸發破防／失衡！</color>");
            }
        }

        /// <summary>
        /// Boss 受傷核心邏輯
        /// </summary>
        public void TakeDamage(float amount)
        {
            if (isDead || amount <= 0f) return;

            currentHealth = Mathf.Clamp(currentHealth - amount, 0f, maxHealth);

            // 企劃需求：造成傷害時同時增加 Boss 憤怒值
            AddAnger(amount);

            // 廣播給 UI 更新 HP (會自動觸發 healthBar.UpdateHealth)
            OnHealthChanged?.Invoke(currentHealth, maxHealth);

            Debug.Log($"<color=red>[Boss] 受到 {amount} 點傷害！剩餘 HP: {currentHealth}/{maxHealth}，當前憤怒值: {currentAnger}/{maxAnger}</color>");

            if (currentHealth <= 0f) Die();
        }

        private void Die()
        {
            if (isDead) return;
            isDead = true;

            StatusEffectSystem statusSystem = GetComponent<StatusEffectSystem>();
            if (statusSystem == null) statusSystem = GetComponentInParent<StatusEffectSystem>();
            if (statusSystem != null)
            {
                statusSystem.ClearAllEffectsOnDeath();
            }

            Debug.Log("<color=red>[Boss] 血量歸零，擊敗老卡爾！</color>");
        }

        #endregion
    }
}