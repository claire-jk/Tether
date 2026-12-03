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

    public enum BossEncounterType
    {
        OldCarl,        // 老卡爾
        RebelLeader,    // 反叛組織首領
        Other           // 其他首領
    }

    public class BossController : MonoBehaviour, IDamageable
    {
        [Header("核心組件引用")]
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform partnerTransform;
        [SerializeField] private SpriteRenderer spriteRenderer;
        [SerializeField] private InventoryData inventoryData;

        [Header("06 首領身分與擊敗解鎖")]
        [SerializeField] private BossEncounterType encounterType = BossEncounterType.OldCarl;
        [SerializeField] private string bossId = "";
        [SerializeField] private string bossDisplayName = "OldCarl";

        [Header("血量與破防 (PBR) 機制")]
        [SerializeField] private float maxHealth = 10000f; // ★【企劃修改】：預設血量調整為 10000
        [SerializeField] private float maxPoise = 100f;    // 削韌上限
        private float currentHealth;
        private float currentPoise;
        private bool isDead = false;
        private bool battleStartedLogged = false;
        private bool battleEndedLogged = false;
        private float battleStartTime = -1f;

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
            battleStartedLogged = false;
            battleEndedLogged = false;
            battleStartTime = -1f;

            if (inventoryData == null)
            {
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) inventoryData = pc.Inventory;
            }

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
            if (healthBar != null)
            {
                OnHealthChanged -= healthBar.UpdateHealth;
            }

            if (battleStartedLogged && !battleEndedLogged)
            {
                NotifyBossBattleEnded("DestroyedOrUnloaded");
            }
        }

        private void Update()
        {
            if (!IsAlive) return;

            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.LogicUpdate();

            if (!battleStartedLogged && IsAlive && StateMachine.CurrentState != null && StateMachine.CurrentState != IdleState)
            {
                LogBossBattleStart();
            }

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
            if (!IsAlive) return;

            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.PhysicsUpdate();
        }

        private string GetEffectiveBossId()
        {
            if (!string.IsNullOrWhiteSpace(bossId)) return bossId.Trim();
            if (!string.IsNullOrWhiteSpace(bossDisplayName)) return bossDisplayName.Trim();
            if (encounterType != BossEncounterType.Other) return encounterType.ToString();
            return gameObject.name;
        }

        private string GetEffectiveBossName()
        {
            if (!string.IsNullOrWhiteSpace(bossDisplayName)) return bossDisplayName;
            return gameObject.name;
        }

        private string BuildLoadoutSnapshotDetail()
        {
            PlayerController pc = FindAnyObjectByType<PlayerController>();
            Tether.Player.PlayerShooting shooting = pc != null
                ? pc.GetComponent<Tether.Player.PlayerShooting>()
                : FindAnyObjectByType<Tether.Player.PlayerShooting>();
            LoadoutConfig loadout = pc != null ? pc.ActiveLoadout : null;

            string nbName = loadout != null && loadout.GetToolByIndex(0) != null
                ? loadout.GetToolByIndex(0).name
                : "None";
            string abName = loadout != null && loadout.GetToolByIndex(1) != null
                ? loadout.GetToolByIndex(1).name
                : (shooting != null ? shooting.ActiveFunctionalBullet.ToString() : "None");
            string fbName = loadout != null && loadout.GetToolByIndex(2) != null
                ? loadout.GetToolByIndex(2).name
                : (shooting != null ? shooting.SelectedFormationEffect.ToString() : "None");

            RemembranceConfig rem = loadout != null ? loadout.GetEquippedRemembrance() : null;
            string remName = rem != null
                ? (!string.IsNullOrWhiteSpace(rem.remembranceId) ? rem.remembranceId : rem.name)
                : "None";

            return $"NormalBullet={nbName},FunctionalBullet={abName},FormationBullet={fbName},Remembrance={remName}";
        }

        private void LogBossBattleStart()
        {
            if (battleStartedLogged) return;
            battleStartedLogged = true;
            battleEndedLogged = false;
            battleStartTime = Time.time;

            string effectiveId = GetEffectiveBossId();
            DevToolsGMAndCsvLogger.Instance?.BeginBossBattle(effectiveId);

            string detail = $"BossId={effectiveId},Boss={GetEffectiveBossName()},Type={encounterType},MaxHp={maxHealth},{BuildLoadoutSnapshotDetail()}";
            DevToolsGMAndCsvLogger.Instance?.LogEvent("06_Boss", "BossBattleStart", detail);
            Debug.Log($"<color=orange>[06_Boss][BossBattleStart] {detail}</color>");
        }

        public void NotifyBossBattleEnded(string reason)
        {
            if (battleEndedLogged) return;
            battleEndedLogged = true;

            float durationSec = battleStartTime >= 0f ? Mathf.Max(0f, Time.time - battleStartTime) : 0f;
            string effectiveId = GetEffectiveBossId();
            string detail = $"BossId={effectiveId},Boss={GetEffectiveBossName()},Type={encounterType},Result={reason},DurationSec={durationSec:F2},Hp={currentHealth}/{maxHealth}";
            DevToolsGMAndCsvLogger.Instance?.LogEvent("06_Boss", "BossBattleEnd", detail);
            DevToolsGMAndCsvLogger.Instance?.EndBossBattle(reason, autoExport: true);
            Debug.Log($"<color=orange>[06_Boss][BossBattleEnd] {detail}</color>");
        }

        private void UnlockRewardsForEncounter()
        {
            InventoryData targetInventory = inventoryData;
            if (targetInventory == null)
            {
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) targetInventory = pc.Inventory;
            }

            if (targetInventory == null)
            {
                Debug.LogWarning("[06_Boss] 找不到 InventoryData，無法寫入擊敗解鎖！");
                return;
            }

            string nameLower = $"{GetEffectiveBossName()}_{gameObject.name}".ToLowerInvariant();
            if (encounterType == BossEncounterType.OldCarl || nameLower.Contains("carl") || nameLower.Contains("卡爾"))
            {
                targetInventory.OnDefeatedOldCarl();
            }
            else if (encounterType == BossEncounterType.RebelLeader || nameLower.Contains("rebel") || nameLower.Contains("反叛"))
            {
                targetInventory.OnDefeatedRebelLeader();
            }
        }

        #region Boss 視覺與轉向控制

        private void HandleFacing()
        {
            if (playerTransform == null)
            {
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null)
                {
                    playerTransform = playerObj.transform;
                }
                return;
            }

            if (spriteRenderer != null)
            {
                if (playerTransform.position.x > transform.position.x)
                {
                    spriteRenderer.flipX = true;
                }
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

            if (ratio >= 1.0f) currentAngerPhase = AngerPhase.Breakdown;
            else if (ratio >= 0.7f) currentAngerPhase = AngerPhase.Angry;
            else if (ratio >= 0.35f) currentAngerPhase = AngerPhase.Berserk;
            else currentAngerPhase = AngerPhase.Calm;

            OnAngerChanged?.Invoke(currentAnger, maxAnger, currentAngerPhase);
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (!IsAlive) return;

            LogBossBattleStart();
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

            LogBossBattleStart();
            currentHealth = Mathf.Clamp(currentHealth - amount, 0f, maxHealth);

            AddAnger(amount);

            OnHealthChanged?.Invoke(currentHealth, maxHealth);

            Debug.Log($"<color=red>[Boss] 受到 {amount} 點傷害！剩餘 HP: {currentHealth}/{maxHealth}，當前憤怒值: {currentAnger}/{maxAnger}</color>");

            if (currentHealth <= 0f) Die();
        }

        private void Die()
        {
            if (isDead) return;
            isDead = true;
            currentHealth = 0f;

            // 停止物理移動與慣性
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb == null) rb = GetComponentInParent<Rigidbody2D>();
            if (rb != null)
            {
                rb.linearVelocity = Vector2.zero;
                rb.angularVelocity = 0f;
                rb.bodyType = RigidbodyType2D.Kinematic;
            }

            // 關閉碰撞器避免死亡後仍阻擋或造成傷害
            Collider2D[] cols = GetComponentsInChildren<Collider2D>();
            foreach (var col in cols)
            {
                col.enabled = false;
            }

            StatusEffectSystem statusSystem = GetComponent<StatusEffectSystem>();
            if (statusSystem == null) statusSystem = GetComponentInParent<StatusEffectSystem>();
            if (statusSystem != null)
            {
                statusSystem.ClearAllEffectsOnDeath();
            }

            UnlockRewardsForEncounter();
            NotifyBossBattleEnded("Defeated");

            Debug.Log($"<color=red>[Boss] 血量歸零，擊敗 {GetEffectiveBossName()}（{encounterType}）！</color>");
        }

        [ContextMenu("測試：對 Boss 造成 100 傷害")]
        private void TestDeal100Damage()
        {
            TakeDamage(100f);
        }

        [ContextMenu("測試：直接擊敗 Boss（觸發解鎖與 BossBattleEnd）")]
        private void TestKillBoss()
        {
            LogBossBattleStart();
            TakeDamage(currentHealth);
        }

        #endregion
    }
}