using System.Collections.Generic;
using UnityEditor.Search;
using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// Boss 型態枚舉（由戰鬥時間軸、階段與韌性破防驅動）
    /// </summary>
    public enum BossFormType
    {
        Calm,       // 常態／平靜型態（僅一階段使用）
        Berserk,    // 進階型態 I（僅一階段使用）
        Angry,      // 進階型態 II / 二階段主型態
        Breakdown   // 破防／爆條型態（韌性歸 0 觸發）
    }

    public enum BossEncounterType
    {
        OldCarl,        // 老卡爾
        RebelLeader,    // 反叛組織首領
        Other           // 其他首領
    }

    public enum BossSequenceSkill
    {
        DashAttack,
        Backhand,
        HarpoonPull,
        Butcher,
        BloodSeek,
        Harvest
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

        [Header("血量、階段與破防 (PBR) 機制")]
        [SerializeField] private float maxHealth = 15000f;               // 預設最大血量 15000
        [SerializeField] private float phase1HealthLock = 7500f;         // 一階段鎖血門檻 7500
        [SerializeField] private float maxPoise = 1000f;                 // 韌性上限 1000（滿值往下扣，歸 0 破防）
        [SerializeField] private float phaseTransitionDuration = 2.5f;     // 轉場無敵／怒吼／清場秒數

        private float currentHealth;
        private float currentPoise;
        private bool isDead = false;
        private bool isPhase2 = false;
        private bool pendingPhaseTransition = false;
        private bool isTransitionInvulnerable = false;
        private bool isFacingLocked = false;
        private bool battleStartedLogged = false;
        private bool battleEndedLogged = false;
        private float battleStartTime = -1f;

        private bool isCompletingBreakdown = false;

        [Header("開場連招設定（OC_Charge -> OC_Bolt -> OC_Backhand）")]
        [SerializeField] private bool playOpeningComboOnBattleStart = false;
        private bool isRunningOpeningCombo = false;

        [Header("固定招式循環設定（間隔 1s，以 2 unit/s 走向玩家）")]
        [SerializeField]
        private List<BossSequenceSkill> phase1Sequence = new List<BossSequenceSkill>
        {
            BossSequenceSkill.Butcher,
            BossSequenceSkill.Harvest,
            BossSequenceSkill.DashAttack
        };

        [SerializeField]
        private List<BossSequenceSkill> phase2Sequence = new List<BossSequenceSkill>
        {
            BossSequenceSkill.BloodSeek,
            BossSequenceSkill.DashAttack,
            BossSequenceSkill.Backhand,
            BossSequenceSkill.HarpoonPull
        };

        private int currentSequenceIndex = 0;
        private int interruptedNextSequenceIndex = 0;
        private BossState activeSequenceAttackState = null;

        [Header("頭頂 UI 血條")]
        [SerializeField] private EnemyHealthBar healthBar; // 拖入 UI 血條組件

        [Header("型態狀態機（平靜 + 時間軸 + 爆條破防）")]
        [Tooltip("平靜型態持續秒數（含開場連招）")]
        [SerializeField] private float calmDurationSec = 10f;
        [Tooltip("平靜型態每秒韌性回復量")]
        [SerializeField] private float calmPoiseRegenPerSec = 200f;
        [Tooltip("一階段進入進階型態 I 的戰鬥經過秒數")]
        [SerializeField] private float phase1TimelineSec = 25f;
        [Tooltip("一階段進入進階型態 II 的戰鬥經過秒數")]
        [SerializeField] private float phase2TimelineSec = 55f;
        [Tooltip("韌性歸 0 進入破防／爆條跪下秒數")]
        [SerializeField] private float breakdownDurationSec = 5f;
        [Tooltip("爆條結束起身震退半徑")]
        [SerializeField] private float breakdownShockwaveRadius = 3f;
        [Tooltip("爆條結束起身震退距離（不造成傷害）")]
        [SerializeField] private float breakdownShockwavePush = 4f;

        private BossFormType currentForm = BossFormType.Calm;
        private bool isBreakdownActive = false;
        private bool pendingBerserkAfterAttack = false;

        [Header("招式Prefab與設定")]
        [SerializeField] private GameObject projectilePrefab;
        public GameObject ProjectilePrefab => projectilePrefab;

        // 招式 State 實例
        public BossDashAttackState DashAttackState { get; private set; }
        public BossBoltState BoltState { get; private set; }
        public BossBackhandState BackhandState { get; private set; }
        public BossHarpoonPullState HarpoonPullState { get; private set; }
        public BossButcherState ButcherState { get; private set; }
        public BossBloodSeekState BloodSeekState { get; private set; }
        public BossHarvestState HarvestState { get; private set; }
        public BossPhaseTransitionState PhaseTransitionState { get; private set; }
        public BossBreakdownState BreakdownState { get; private set; }

        // 事件（當血量、韌性、型態改變或破防時通知外部／UI）
        public System.Action<float, float> OnHealthChanged;
        public System.Action<float, float> OnPoiseChanged;
        public System.Action<BossFormType, BossFormType> OnFormChanged;
        public System.Action<bool> OnPhaseChanged;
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
        public BossFormType CurrentForm => currentForm;
        public bool IsPhase2 => isPhase2;
        public bool IsInvulnerable => isTransitionInvulnerable;
        public bool IsFacingLocked => isFacingLocked;
        public bool HasPendingPhaseTransition => pendingPhaseTransition;
        public bool IsInBreakdown => isBreakdownActive || currentForm == BossFormType.Breakdown;
        public float BattleElapsedSec => battleStartTime >= 0f ? Mathf.Max(0f, Time.time - battleStartTime) : 0f;
        public Transform PlayerTransform => playerTransform;
        public Transform PartnerTransform => partnerTransform;
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        private void Awake()
        {
            currentHealth = maxHealth;
            currentPoise = Mathf.Max(0f, maxPoise);
            currentForm = BossFormType.Calm;
            isBreakdownActive = false;
            pendingBerserkAfterAttack = false;
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            currentSequenceIndex = 0;
            interruptedNextSequenceIndex = 0;
            activeSequenceAttackState = null;
            isDead = false;
            isPhase2 = false;
            pendingPhaseTransition = false;
            isTransitionInvulnerable = false;
            battleStartedLogged = false;
            battleEndedLogged = false;
            battleStartTime = -1f;

            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>();
            }

            if (inventoryData == null)
            {
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) inventoryData = pc.Inventory;
            }

            StateMachine = new BossStateMachine();
            IdleState = new BossIdleState(this);
            ChaseState = new BossChaseState(this);
            AttackState = new BossAttackState(this);
            PhaseTransitionState = new BossPhaseTransitionState(this, phaseTransitionDuration);
            BreakdownState = new BossBreakdownState(
                this,
                breakdownDurationSec,
                breakdownShockwaveRadius,
                breakdownShockwavePush);

            // 規格招式、新招式與開場連招狀態
            DashAttackState = new BossDashAttackState(this);
            BoltState = new BossBoltState(this);
            BackhandState = new BossBackhandState(this);
            HarpoonPullState = new BossHarpoonPullState(this);
            ButcherState = new BossButcherState(this);
            BloodSeekState = new BossBloodSeekState(this);
            HarvestState = new BossHarvestState(this);
        }

        private void Start()
        {
            StateMachine.Initialize(IdleState);
            SetForm(BossFormType.Calm, forceNotify: true);

            if (healthBar != null)
            {
                healthBar.Setup(transform, maxHealth, 1.5f);
                OnHealthChanged += healthBar.UpdateHealth;
            }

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

            UpdateFormStateMachine();
            TryEnterPendingPhaseTransition();

            HandleFacing();

            // =================【新招式、既有招式與開場連招測試按鍵】=================
            if (Input.GetKeyDown(KeyCode.Alpha1)) StartSequenceSkill(ButcherState);
            if (Input.GetKeyDown(KeyCode.Alpha2)) StartSequenceSkill(HarvestState);
            if (Input.GetKeyDown(KeyCode.Alpha3) && isPhase2) StartSequenceSkill(BloodSeekState);
            if (Input.GetKeyDown(KeyCode.Alpha4)) StartSequenceSkill(DashAttackState);
            if (Input.GetKeyDown(KeyCode.Alpha5)) StartSequenceSkill(BackhandState);
            if (Input.GetKeyDown(KeyCode.Alpha6)) StartSequenceSkill(HarpoonPullState);
            if (Input.GetKeyDown(KeyCode.Alpha7)) StartOpeningCombo();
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

        #region 開場連招與階段固定招式循環控制

        public void StartOpeningCombo()
        {
            if (!IsAlive || isBreakdownActive) return;

            isRunningOpeningCombo = true;
            BoltState.SetChainToBackhand(true);
            activeSequenceAttackState = DashAttackState;
            Debug.Log("<color=yellow>[Boss 開場連招] 啟動：OC_Charge -> OC_Bolt -> OC_Backhand</color>");
            StateMachine.ChangeState(DashAttackState);
        }

        public void ChainIntoBackhandFromOpeningCombo()
        {
            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            activeSequenceAttackState = BackhandState;
            Debug.Log("<color=yellow>[Boss 開場連招] OC_Bolt 完成，固定接出 OC_Backhand</color>");
            StateMachine.ChangeState(BackhandState);
        }

        private List<BossSequenceSkill> GetCurrentPhaseSequence()
        {
            List<BossSequenceSkill> seq = isPhase2 ? phase2Sequence : phase1Sequence;
            if (seq == null || seq.Count == 0)
            {
                return isPhase2
                    ? new List<BossSequenceSkill> { BossSequenceSkill.BloodSeek, BossSequenceSkill.DashAttack, BossSequenceSkill.Backhand, BossSequenceSkill.HarpoonPull }
                    : new List<BossSequenceSkill> { BossSequenceSkill.Butcher, BossSequenceSkill.Harvest, BossSequenceSkill.DashAttack };
            }
            return seq;
        }

        private BossState ResolveSkillState(BossSequenceSkill skill)
        {
            switch (skill)
            {
                case BossSequenceSkill.Butcher: return ButcherState;
                case BossSequenceSkill.BloodSeek: return isPhase2 ? BloodSeekState : ButcherState;
                case BossSequenceSkill.Harvest: return HarvestState;
                case BossSequenceSkill.DashAttack: return DashAttackState;
                case BossSequenceSkill.Backhand: return BackhandState;
                case BossSequenceSkill.HarpoonPull: return HarpoonPullState;
                default: return ButcherState;
            }
        }

        private int FindSequenceIndexForState(BossState state, List<BossSequenceSkill> seq)
        {
            if (state == null || seq == null || seq.Count == 0) return -1;
            for (int i = 0; i < seq.Count; i++)
            {
                if (ResolveSkillState(seq[i]) == state)
                {
                    return i;
                }
            }
            return -1;
        }

        public void StartSequenceSkill(BossState skillState)
        {
            if (skillState == null || !IsAlive || isBreakdownActive) return;
            if (skillState == BloodSeekState && !isPhase2) return;

            LogBossBattleStart();

            if (skillState != DashAttackState && skillState != BoltState)
            {
                isRunningOpeningCombo = false;
                BoltState.SetChainToBackhand(false);
            }

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            int idx = FindSequenceIndexForState(skillState, seq);
            if (idx >= 0)
            {
                currentSequenceIndex = idx;
            }

            activeSequenceAttackState = skillState;
            StateMachine.ChangeState(skillState);
        }

        public void NotifyAttackCompleted(BossState completedState)
        {
            if (completedState == DashAttackState && isRunningOpeningCombo && IsAlive && !isBreakdownActive && !pendingPhaseTransition)
            {
                activeSequenceAttackState = BoltState;
                Debug.Log("<color=yellow>[Boss 開場連招] OC_Charge 完成，接續 OC_Bolt</color>");
                StateMachine.ChangeState(BoltState);
                return;
            }

            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);

            if (activeSequenceAttackState == completedState)
            {
                activeSequenceAttackState = null;
                List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
                currentSequenceIndex = (currentSequenceIndex + 1) % seq.Count;
            }

            if (pendingBerserkAfterAttack && !isPhase2 && !isBreakdownActive && currentForm == BossFormType.Calm)
            {
                pendingBerserkAfterAttack = false;
                SetForm(BossFormType.Berserk, forceNotify: false);
            }
        }

        public void ExecuteNextSequenceAttack()
        {
            if (!IsAlive || pendingPhaseTransition || isTransitionInvulnerable || isBreakdownActive) return;
            if (StateMachine.CurrentState == PhaseTransitionState || StateMachine.CurrentState == BreakdownState) return;

            bool isFirstActionOfBattle = !battleStartedLogged;
            LogBossBattleStart();

            if (isFirstActionOfBattle && playOpeningComboOnBattleStart)
            {
                StartOpeningCombo();
                return;
            }

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            if (currentSequenceIndex < 0 || currentSequenceIndex >= seq.Count)
            {
                currentSequenceIndex = 0;
            }

            BossSequenceSkill nextSkill = seq[currentSequenceIndex];
            BossState targetState = ResolveSkillState(nextSkill);
            activeSequenceAttackState = targetState;
            Debug.Log($"<color=green>[Boss 循環] 階段 {(isPhase2 ? 2 : 1)} 第 {currentSequenceIndex + 1}/{seq.Count} 招：{nextSkill}</color>");
            StateMachine.ChangeState(targetState);
        }

        #endregion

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

            if (currentForm == BossFormType.Calm && maxPoise > 0f)
            {
                currentPoise = maxPoise;
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);
            }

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

        public void SetFacingLocked(bool locked)
        {
            isFacingLocked = locked;
        }

        public float GetFacingSignX()
        {
            if (spriteRenderer != null)
            {
                return spriteRenderer.flipX ? 1f : -1f;
            }

            return transform.localScale.x >= 0f ? 1f : -1f;
        }

        private void HandleFacing()
        {
            if (isFacingLocked) return;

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

        #region 階段轉場、爆條、平靜型態、韌性與血量控制

        public void SetTransitionInvulnerable(bool invulnerable)
        {
            isTransitionInvulnerable = invulnerable;
        }

        public void CompletePhaseTransition()
        {
            pendingPhaseTransition = false;
            pendingBerserkAfterAttack = false;
            isTransitionInvulnerable = false;
            isBreakdownActive = false;
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            isPhase2 = true;
            currentSequenceIndex = 0;
            interruptedNextSequenceIndex = 0;
            activeSequenceAttackState = null;

            SetForm(BossFormType.Angry, forceNotify: true);
            OnPhaseChanged?.Invoke(true);
            DevToolsGMAndCsvLogger.Instance?.LogEvent("06_Boss", "Phase2Entered", $"Hp={currentHealth}/{maxHealth},ElapsedSec={BattleElapsedSec:F2}");
            Debug.Log("<color=red>[Boss 階段] 轉場結束，正式進入第二階段（無 Calm 與 Berserk），重置循環至第 1 招！</color>");
        }

        private void TryEnterPendingPhaseTransition()
        {
            if (!pendingPhaseTransition || isPhase2 || !IsAlive) return;
            if (StateMachine.CurrentState == PhaseTransitionState) return;

            if (IsInBreakdown) return;

            if (activeSequenceAttackState != null) return;
            if (StateMachine.CurrentState != null)
            {
                BossStateType currentType = StateMachine.CurrentState.StateType;
                if (currentType == BossStateType.Attack || currentType == BossStateType.BreakdownPBR)
                {
                    return;
                }
            }

            pendingPhaseTransition = false;
            StateMachine.ChangeState(PhaseTransitionState);
        }

        private bool IsCurrentlyExecutingAttack()
        {
            if (activeSequenceAttackState != null) return true;
            if (StateMachine.CurrentState != null && StateMachine.CurrentState.StateType == BossStateType.Attack)
            {
                return true;
            }
            return false;
        }

        private BossFormType EvaluateTimelineForm()
        {
            if (isPhase2)
            {
                return BossFormType.Angry;
            }

            if (!battleStartedLogged || battleStartTime < 0f)
            {
                return BossFormType.Calm;
            }

            float elapsed = BattleElapsedSec;
            if (phase2TimelineSec > 0f && elapsed >= phase2TimelineSec)
            {
                return BossFormType.Angry;
            }
            if (phase1TimelineSec > 0f && elapsed >= phase1TimelineSec)
            {
                return BossFormType.Berserk;
            }
            if (calmDurationSec > 0f && elapsed < calmDurationSec)
            {
                return BossFormType.Calm;
            }

            return BossFormType.Berserk;
        }

        private void UpdateCalmPoiseRegen()
        {
            if (isPhase2 || isBreakdownActive || currentForm != BossFormType.Calm) return;
            if (!battleStartedLogged || maxPoise <= 0f || calmPoiseRegenPerSec <= 0f) return;

            if (currentPoise < maxPoise)
            {
                currentPoise = Mathf.Min(maxPoise, currentPoise + calmPoiseRegenPerSec * Time.deltaTime);
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);
            }
        }

        private void UpdateFormStateMachine()
        {
            if (isBreakdownActive || currentForm == BossFormType.Breakdown)
            {
                return;
            }

            UpdateCalmPoiseRegen();

            BossFormType targetForm = EvaluateTimelineForm();

            if (currentForm == BossFormType.Calm && targetForm == BossFormType.Berserk && IsCurrentlyExecutingAttack())
            {
                pendingBerserkAfterAttack = true;
                return;
            }

            pendingBerserkAfterAttack = false;
            if (targetForm != currentForm)
            {
                SetForm(targetForm, forceNotify: false);
            }
        }

        private void SetForm(BossFormType nextForm, bool forceNotify)
        {
            if (isPhase2 && (nextForm == BossFormType.Calm || nextForm == BossFormType.Berserk))
            {
                nextForm = BossFormType.Angry;
            }

            BossFormType prevForm = currentForm;
            if (!forceNotify && prevForm == nextForm) return;

            currentForm = nextForm;
            if (prevForm != nextForm)
            {
                Debug.Log($"<color=cyan>[Boss 型態狀態機] {prevForm} -> {currentForm}（Phase2={isPhase2}，戰鬥經過時間：{BattleElapsedSec:F1}s）</color>");
                DevToolsGMAndCsvLogger.Instance?.LogEvent("06_Boss", "FormChanged", $"From={prevForm},To={currentForm},IsPhase2={isPhase2},ElapsedSec={BattleElapsedSec:F2}");
            }

            OnFormChanged?.Invoke(prevForm, currentForm);
        }

        private void EnterBreakdownState()
        {
            if (isBreakdownActive) return;

            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            int interruptedIdx = currentSequenceIndex;
            if (activeSequenceAttackState != null)
            {
                int foundIdx = FindSequenceIndexForState(activeSequenceAttackState, seq);
                if (foundIdx >= 0)
                {
                    interruptedIdx = foundIdx;
                }
            }

            interruptedNextSequenceIndex = (interruptedIdx + 1) % seq.Count;
            activeSequenceAttackState = null;
            isFacingLocked = false;
            isBreakdownActive = true;

            SetForm(BossFormType.Breakdown, forceNotify: true);
            OnPoiseBroken?.Invoke();

            currentPoise = 0f;
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);

            StateMachine.ChangeState(BreakdownState);
        }

        public void ClearBreakdownStateFlag()
        {
            isBreakdownActive = false;
        }

        public void CompleteBreakdownAndResumeNextSkill(float radius, float pushDistance)
        {
            if (!isBreakdownActive || isCompletingBreakdown) return;
            isCompletingBreakdown = true;

            isBreakdownActive = false;
            isFacingLocked = false;
            currentSequenceIndex = interruptedNextSequenceIndex;
            activeSequenceAttackState = null;

            if (maxPoise > 0f)
            {
                currentPoise = maxPoise;
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);
            }

            ApplyShockwavePushOnly(radius, pushDistance);

            BossFormType nextForm = EvaluateTimelineForm();
            SetForm(nextForm, forceNotify: true);

            Debug.Log($"<color=yellow>[Boss 爆條結束] 起身震退（半徑 {radius:F1}、推 {pushDistance:F1}、不傷害），韌性補滿，從第 {currentSequenceIndex + 1} 招繼續！</color>");

            try
            {
                if (!pendingPhaseTransition && !isTransitionInvulnerable && IsAlive)
                {
                    ExecuteNextSequenceAttack();
                }
                else if (IsAlive && StateMachine.CurrentState != PhaseTransitionState)
                {
                    StateMachine.ChangeState(IdleState);
                }
            }
            finally
            {
                isCompletingBreakdown = false;
            }
        }

        private void ApplyShockwavePushOnly(float radius, float pushDistance)
        {
            if (radius <= 0f || pushDistance <= 0f) return;

            Vector2 origin = transform.position;
            HashSet<Transform> pushedTransforms = new HashSet<Transform>();
            Collider2D[] hits = Physics2D.OverlapCircleAll(origin, radius);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D hit = hits[i];
                if (hit == null) continue;
                if (hit.gameObject == gameObject || hit.transform.IsChildOf(transform)) continue;

                Transform targetRoot = hit.attachedRigidbody != null ? hit.attachedRigidbody.transform : hit.transform;
                if (pushedTransforms.Contains(targetRoot)) continue;
                pushedTransforms.Add(targetRoot);

                float dx = targetRoot.position.x - origin.x;
                Vector2 horizontalDir = Mathf.Abs(dx) > 0.0001f
                    ? new Vector2(Mathf.Sign(dx), 0f)
                    : Vector2.right;

                if (hit.attachedRigidbody != null)
                {
                    hit.attachedRigidbody.position += horizontalDir * pushDistance;
                }
                else
                {
                    targetRoot.position += (Vector3)(horizontalDir * pushDistance);
                }
            }

            Transform[] specialTargets = { playerTransform, partnerTransform };
            for (int i = 0; i < specialTargets.Length; i++)
            {
                Transform t = specialTargets[i];
                if (t == null || pushedTransforms.Contains(t)) continue;
                float dist = Vector2.Distance(t.position, origin);
                if (dist <= radius)
                {
                    float dx = t.position.x - origin.x;
                    Vector2 horizontalDir = Mathf.Abs(dx) > 0.0001f
                        ? new Vector2(Mathf.Sign(dx), 0f)
                        : Vector2.right;
                    t.position += (Vector3)(horizontalDir * pushDistance);
                    pushedTransforms.Add(t);
                }
            }
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (!IsAlive || isTransitionInvulnerable) return;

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
            if (!IsAlive || isTransitionInvulnerable || isBreakdownActive || poiseAmount <= 0f || maxPoise <= 0f) return;

            currentPoise = Mathf.Max(0f, currentPoise - poiseAmount);
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);

            Debug.Log($"<color=magenta>[Boss] 受到 {poiseAmount} 點削韌！剩餘韌性：{currentPoise}/{maxPoise}</color>");

            if (currentPoise <= 0f)
            {
                EnterBreakdownState();
            }
        }

        public void TakeDamage(float amount)
        {
            if (isDead || isTransitionInvulnerable || amount <= 0f) return;

            LogBossBattleStart();

            float nextHealth = currentHealth - amount;

            if (!isPhase2 && nextHealth <= phase1HealthLock)
            {
                currentHealth = Mathf.Min(currentHealth, phase1HealthLock);
                pendingPhaseTransition = true;
                OnHealthChanged?.Invoke(currentHealth, maxHealth);
                Debug.Log($"<color=orange>[Boss] 一階段鎖血生效！血量鎖定在 {currentHealth}/{maxHealth}（超出部分不扣血），等待當前招式與爆條結束後進轉場</color>");
                return;
            }

            currentHealth = Mathf.Clamp(nextHealth, 0f, maxHealth);
            OnHealthChanged?.Invoke(currentHealth, maxHealth);

            Debug.Log($"<color=red>[Boss] 受到 {amount} 點傷害！剩餘 HP: {currentHealth}/{maxHealth}，當前型態: {currentForm}</color>");

            if (currentHealth <= 0f) Die();
        }

        private void Die()
        {
            if (isDead) return;
            isDead = true;
            currentHealth = 0f;
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);

            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb == null) rb = GetComponentInParent<Rigidbody2D>();
            if (rb != null)
            {
                rb.linearVelocity = Vector2.zero;
                rb.angularVelocity = 0f;
                rb.bodyType = RigidbodyType2D.Kinematic;
            }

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