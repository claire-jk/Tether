using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public enum BossFormType
    {
        Calm,       // 常態／平靜型態（僅一階段使用）
        Berserk,    // 狂暴／進階型態 I（平靜時間到進入）
        Angry,      // 憤怒／進階型態 II / M6 結束或二階段主型態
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
        Hook,
        Butcher,
        BloodSeek,
        Harvest,
        MX_Overcharge,
        MX_Duck,
        MX_Workshop,
        MX_Duck2,
        MX_Material,
        MX_Wholesale,
        MX_Disposal,
        Filler          // 填充招：輪到時依佩妮洛普的距離隨機挑一招
    }

    public class BossController : MonoBehaviour, IDamageable, IBossStaggerable, IPostureProvider
    {
        [Header("核心組件引用")]
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform partnerTransform;
        [SerializeField] private SpriteRenderer spriteRenderer;
        [SerializeField] private InventoryData inventoryData;
        [SerializeField] private BossBerserkTimeline berserkTimeline;

        [Header("死亡之勾外觀（OC_Hookshot，僅表現）")]
        [SerializeField] private Sprite hookHeadSprite;
        [SerializeField] private Sprite hookRopeSprite;
        public Sprite HookHeadSprite => hookHeadSprite;
        public Sprite HookRopeSprite => hookRopeSprite;

        [Header("戰鬥進場條件（玩家進入場地才開始）")]
        [SerializeField] private bool requirePlayerEnterArena = true;
        [SerializeField] private Collider2D arenaTriggerZone;
        [SerializeField] private bool useArenaBoundsFallback = false;
        [SerializeField] private Bounds arenaBounds = new Bounds(Vector3.zero, new Vector3(24f, 12f, 10f));
        private bool hasPlayerEnteredArena = false;

        [Header("06 首領身分與擊敗解鎖")]
        [SerializeField] private BossEncounterType encounterType = BossEncounterType.OldCarl;
        [SerializeField] private string bossId = "";
        [SerializeField] private string bossDisplayName = "OldCarl";

        [Header("血量、階段與破防 (PBR) 機制")]
        [SerializeField] private float maxHealth = 22500f;               // 最大血量（原 15000，×1.5）
        [SerializeField] private float phase1HealthLock = 11250f;        // 一階段鎖血門檻（最大血量的 50%）
        [SerializeField] private float maxPoise = 2000f;                 // 韌性上限（原 1000，×2；滿值往下扣，歸 0 破防）。狂暴時間軸的韌性門檻要一起調
        [SerializeField] private float phaseTransitionDuration = 2.5f;     // 轉場無敵／怒吼／清場秒數

        private float currentHealth;
        private float currentPoise;
        private bool isDead = false;
        private bool isPhase2 = false;
        private bool pendingPhaseTransition = false;
        private bool isTransitionInvulnerable = false;
        private bool isAttackableByPlayerAndPartner = true;
        private bool isFacingLocked = false;
        private bool battleStartedLogged = false;
        private bool battleEndedLogged = false;
        private float battleStartTime = -1f;
        private float bossStunTimer = 0f;

        private bool isCompletingBreakdown = false;

        private string lastTimelineMilestone = string.Empty;
        private string activeAngrySkillName = string.Empty;
        private bool activeSkillIsAngry = false;
        private bool calmEndedTriggered = false;
        private bool m6EndedTriggered = false;
        private bool berserkTimelineStarted = false;

        [Header("開場連招與近身揮砍設定（Charge -> Bolt -> Backhand，之後走向玩家 < 2 unit 用 OC_Swing）")]
        [SerializeField] private bool playOpeningComboOnBattleStart = true;
        [SerializeField] private float swingTriggerRange = 2.0f;
        [Tooltip("揮砍後搖結束後，再停在原地這麼多秒才會繼續走向玩家；玩家還在範圍內時不影響下一次揮砍")]
        [SerializeField] private float swingMoveCooldown = 0.6f;
        private float approachAllowedTime = 0f;
        private bool isRunningOpeningCombo = false;
        private bool openingComboCompleted = false;

        [Header("招式循環設定（每個混合機制前兩個填充招）")]
        [SerializeField] private float angrySkillIntervalSec = 1.0f;
        [SerializeField] private float chaseMoveSpeed = 2.0f;
        [SerializeField]
        private List<BossSequenceSkill> phase1Sequence = new List<BossSequenceSkill>
        {
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Overcharge,
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Duck,
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Workshop
        };

        [SerializeField]
        private List<BossSequenceSkill> phase2Sequence = new List<BossSequenceSkill>
        {
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Duck2,
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Material,
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Wholesale,
            BossSequenceSkill.Filler,
            BossSequenceSkill.Filler,
            BossSequenceSkill.MX_Disposal
        };

        [Tooltip("填充招的距離分段：此距離內算近身")]
        [SerializeField] private float fillerNearDistance = 3f;
        [Tooltip("填充招的距離分段：超過此距離算遠")]
        [SerializeField] private float fillerFarDistance = 7f;
        [Tooltip("連斬／衝撞出完招後，佩妮洛普在身後且水平距離在此以內才派生回手掏")]
        [SerializeField] private float backhandDeriveDistance = 3f;
        private BossState lastFillerState = null;

        private int currentSequenceIndex = 0;
        private int activeSequenceIndex = -1;
        private int interruptedNextSequenceIndex = 0;
        private BossState activeSequenceAttackState = null;
        private float angrySkillCooldownTimer = 0f;
        private bool waitingAngryNextSkill = false;

        [Header("頭頂 UI 血條")]
        [SerializeField] private EnemyHealthBar healthBar;

        [Header("型態狀態機（平靜時間到 → 狂暴；M6 結束 → 憤怒；爆條破防→憤怒）")]
        [Tooltip("平靜型態持續秒數（含開場連招），時間到轉為狂暴 Berserk")]
        [SerializeField] private float calmDurationSec = 10f;
        [Tooltip("平靜型態每秒韌性回復量")]
        [SerializeField] private float calmPoiseRegenPerSec = 200f;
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

        public BossDashAttackState DashAttackState { get; private set; }
        public BossBoltState BoltState { get; private set; }
        public BossBackhandState BackhandState { get; private set; }
        public BossHarpoonPullState HarpoonPullState { get; private set; }
        public BossButcherState ButcherState { get; private set; }
        public BossBloodSeekState BloodSeekState { get; private set; }
        public BossHarvestState HarvestState { get; private set; }
        public BossMXOverchargeState MXOverchargeState { get; private set; }
        public BossMXDuckState MXDuckState { get; private set; }
        public BossMXDuck2State MXDuck2State { get; private set; }
        public BossMXBecomeMaterialState MXBecomeMaterialState { get; private set; }
        public BossMXWholesaleCorpseState MXWholesaleCorpseState { get; private set; }
        public BossMXWorkshopState MXWorkshopState { get; private set; }
        public BossMXWorkshopCorpseDisposalState MXWorkshopCorpseDisposalState { get; private set; }
        public BossPhaseTransitionState PhaseTransitionState { get; private set; }
        public BossBreakdownState BreakdownState { get; private set; }

        public System.Action<float, float> OnHealthChanged;
        /// <summary>每次實際受擊的傷害量；一階段鎖血時血量不動，仍會發出。</summary>
        public System.Action<float> OnDamageTaken;
        public System.Action<float, float> OnPoiseChanged;
        public System.Action<BossFormType, BossFormType> OnFormChanged;
        public System.Action<bool> OnPhaseChanged;
        [Tooltip("被擊敗的那一刻觸發一次；劇情從這裡接")]
        public UnityEngine.Events.UnityEvent onDefeated = new UnityEngine.Events.UnityEvent();
        public System.Action OnPoiseBroken;
        public event Action OnM6Ended;

        public BossStateMachine StateMachine { get; private set; }
        public BossIdleState IdleState { get; private set; }
        public BossChaseState ChaseState { get; private set; }
        public BossAttackState AttackState { get; private set; }

        public bool IsAlive => !isDead && currentHealth > 0f;
        public bool HasPlayerEnteredArena => !requirePlayerEnterArena || hasPlayerEnteredArena;
        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealth;
        public float CurrentPoise => currentPoise;
        public float CurrentPosture => currentPoise;
        public float MaxPoise => maxPoise;
        public BossFormType CurrentForm => currentForm;
        public bool IsPhase2 => isPhase2;
        public bool IsInvulnerable => isTransitionInvulnerable;
        public bool IsAttackableByPlayerAndPartner => isAttackableByPlayerAndPartner;
        public bool IsFacingLocked => isFacingLocked;
        public bool IsStunned => bossStunTimer > 0f;
        public bool HasPendingPhaseTransition => pendingPhaseTransition;
        public bool IsInBreakdown => isBreakdownActive || currentForm == BossFormType.Breakdown;
        /// <summary>狂暴時間軸進行中：老卡爾的位置與行動全由時間軸控制，不走路、不出招。</summary>
        public bool IsBerserkTimelineActive => berserkTimeline != null && berserkTimeline.IsBerserkActive;
        public bool IsHalfAir => berserkTimeline != null && berserkTimeline.IsHalfAir;
        public Bounds ArenaBounds => arenaBounds;
        public bool HasCalmEnded => calmEndedTriggered;
        public bool HasM6Ended => m6EndedTriggered;
        public bool HasCompletedOpeningCombo => openingComboCompleted;
        public float SwingTriggerRange => Mathf.Max(0.1f, swingTriggerRange);
        /// <summary>揮砍後的移動冷卻是否已結束。</summary>
        public bool CanApproachPlayer => Time.time >= approachAllowedTime;
        public void BeginSwingMoveCooldown() => approachAllowedTime = Time.time + Mathf.Max(0f, swingMoveCooldown);
        public float AngrySkillIntervalSec => Mathf.Max(0f, angrySkillIntervalSec);
        public float ChaseMoveSpeed => Mathf.Max(0.1f, chaseMoveSpeed);
        public bool IsWaitingAngryNextSkill => waitingAngryNextSkill;
        public float BattleElapsedSec => battleStartTime >= 0f ? Mathf.Max(0f, Time.time - battleStartTime) : 0f;
        public Transform PlayerTransform => playerTransform;
        public Transform PartnerTransform => partnerTransform;
        public SpriteRenderer SpriteRenderer => spriteRenderer;
        /// <summary>目前決定動作的狀態。混合機制會在自己之內另外跑死亡之勾、材料採集，這時動作要跟著那一招，做完再回到機制本身。</summary>
        public BossState CueOwner { get; set; }
        /// <summary>死亡之勾的槍口，由角色外觀設定；沒有外觀時為 null。</summary>
        public Transform HookMuzzle { get; set; }

        public void NotifyPlayerEnteredArena()
        {
            if (hasPlayerEnteredArena) return;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
        }

        private void CheckPlayerArenaEntry()
        {
            if (!requirePlayerEnterArena || hasPlayerEnteredArena) return;

            if (playerTransform == null)
            {
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj != null)
                {
                    playerTransform = playerObj.transform;
                }
            }
            if (playerTransform == null) return;

            if (arenaTriggerZone != null && arenaTriggerZone.OverlapPoint(playerTransform.position))
            {
                NotifyPlayerEnteredArena();
                return;
            }

            if (useArenaBoundsFallback && arenaBounds.Contains(playerTransform.position))
            {
                NotifyPlayerEnteredArena();
            }
        }

        public void SetAttackableByPlayerAndPartner(bool attackable)
        {
            if (isAttackableByPlayerAndPartner == attackable) return;
            isAttackableByPlayerAndPartner = attackable;
            Debug.Log($"<color=cyan>[Boss] 可被玩家與諾拉攻擊／指定狀態：{(attackable ? "可攻擊" : "不可攻擊／不可指定")}</color>");
        }

        public void ApplyStun(float duration)
        {
            if (!IsAlive || isTransitionInvulnerable) return;
            float clampedDuration = Mathf.Max(0.05f, duration);
            bossStunTimer = Mathf.Max(bossStunTimer, clampedDuration);
            PinForStun(true);
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            Debug.Log($"<color=yellow>[Boss] 受到僵直／暈眩 {clampedDuration:F2}s！</color>");
        }

        /// <summary>僵直時固定水平位置。平常本體不和角色、小怪碰撞，但諾拉以夥伴球飛行時會撞到他。</summary>
        private void PinForStun(bool pinned)
        {
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb == null) return;
            if (pinned)
            {
                rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
                rb.constraints |= RigidbodyConstraints2D.FreezePositionX;
            }
            else
            {
                rb.constraints &= ~RigidbodyConstraints2D.FreezePositionX;
            }
        }

        public void ApplyStagger(float duration)
        {
            if (!IsAlive || isTransitionInvulnerable) return;
            SetAttackableByPlayerAndPartner(true);
            SnapBossToGroundIfNeeded();
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            if (!isBreakdownActive)
            {
                EnterBreakdownState();
            }
            else
            {
                SetForm(BossFormType.Breakdown, forceNotify: true, reason: "StaggerZeroPoise");
            }
        }

        private void Awake()
        {
            currentHealth = maxHealth;
            currentPoise = Mathf.Max(0f, maxPoise);
            currentForm = BossFormType.Calm;
            hasPlayerEnteredArena = !requirePlayerEnterArena;
            isBreakdownActive = false;
            pendingBerserkAfterAttack = false;
            isAttackableByPlayerAndPartner = true;
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            openingComboCompleted = false;
            currentSequenceIndex = 0;
            activeSequenceIndex = -1;
            interruptedNextSequenceIndex = 0;
            activeSequenceAttackState = null;
            angrySkillCooldownTimer = 0f;
            waitingAngryNextSkill = false;
            isDead = false;
            shutdownRequested = false;
            shutdownDone = false;
            isPhase2 = false;
            pendingPhaseTransition = false;
            isTransitionInvulnerable = false;
            battleStartedLogged = false;
            battleEndedLogged = false;
            battleStartTime = -1f;
            bossStunTimer = 0f;
            PinForStun(false);
            lastTimelineMilestone = string.Empty;
            activeAngrySkillName = string.Empty;
            activeSkillIsAngry = false;
            calmEndedTriggered = false;
            m6EndedTriggered = false;
            berserkTimelineStarted = false;

            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>();
            }

            if (berserkTimeline == null)
            {
                berserkTimeline = GetComponent<BossBerserkTimeline>()
                    ?? GetComponentInChildren<BossBerserkTimeline>()
                    ?? FindAnyObjectByType<BossBerserkTimeline>();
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

            DashAttackState = new BossDashAttackState(this);
            BoltState = new BossBoltState(this);
            BackhandState = new BossBackhandState(this);
            HarpoonPullState = new BossHarpoonPullState(this);
            ButcherState = new BossButcherState(this);
            BloodSeekState = new BossBloodSeekState(this);
            HarvestState = new BossHarvestState(this);
            MXOverchargeState = new BossMXOverchargeState(this);
            MXDuckState = new BossMXDuckState(this);
            MXDuck2State = new BossMXDuck2State(this);
            MXBecomeMaterialState = new BossMXBecomeMaterialState(this);
            MXWholesaleCorpseState = new BossMXWholesaleCorpseState(this);
            MXWorkshopState = new BossMXWorkshopState(this);
            MXWorkshopCorpseDisposalState = new BossMXWorkshopCorpseDisposalState(this);
        }

        private void OnEnable()
        {
            if (berserkTimeline != null)
            {
                berserkTimeline.OnBerserkEnded -= HandleBerserkEnded;
                berserkTimeline.OnBerserkEnded += HandleBerserkEnded;
            }
        }

        private void OnDisable()
        {
            if (berserkTimeline != null)
            {
                berserkTimeline.OnBerserkEnded -= HandleBerserkEnded;
            }
        }

        private void Start()
        {
            StateMachine.Initialize(IdleState);
            SetForm(BossFormType.Calm, forceNotify: true, reason: "BattleInit");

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

            if (berserkTimeline != null)
            {
                berserkTimeline.OnBerserkEnded -= HandleBerserkEnded;
            }

            if (battleStartedLogged && !battleEndedLogged)
            {
                NotifyBossBattleEnded("DestroyedOrUnloaded");
            }
        }

        private bool shutdownRequested;
        private bool shutdownDone;

        /// <summary>老卡爾或玩家死亡時呼叫：終止所有招式與機制。延到這一格結束才清場，避免打斷正在造成傷害的招式。</summary>
        public void RequestShutdown() => shutdownRequested = true;

        private void LateUpdate()
        {
            if (!shutdownRequested || shutdownDone) return;
            shutdownDone = true;

            StateMachine.ChangeState(IdleState); // 讓目前招式走 Exit
            int cleared = BossArenaCleanupUtility.ClearArenaHazards(this);
            foreach (MinionController minion in FindObjectsByType<MinionController>())
            {
                minion.KillImmediately("BattleEnded");
            }

            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null) rb.linearVelocity = Vector2.zero;
            Debug.Log($"<color=yellow>[Boss] 戰鬥結束，已終止所有機制並清除 {cleared} 個危險物件</color>");
        }

        private void Update()
        {
            if (!IsAlive || shutdownRequested) return;

            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            CheckPlayerArenaEntry();

            if (!HasPlayerEnteredArena)
            {
                HandleFacing();
                return;
            }

            if (bossStunTimer > 0f)
            {
                bossStunTimer = Mathf.Max(0f, bossStunTimer - Time.deltaTime);
                if (bossStunTimer <= 0f) PinForStun(false);
                return;
            }

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.LogicUpdate();

            if (!battleStartedLogged && IsAlive && StateMachine.CurrentState != null && StateMachine.CurrentState != IdleState)
            {
                LogBossBattleStart();
            }

            UpdateFormStateMachine();
            UpdateAngrySkillInterval();
            TryEnterPendingPhaseTransition();

            HandleFacing();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // 狂暴時間軸進行中不接受單獨出招，避免在半空做出地面招式
            if (IsBerserkTimelineActive) return;
            if (Input.GetKeyDown(KeyCode.Alpha1)) StartSequenceSkill(ButcherState);
            if (Input.GetKeyDown(KeyCode.Alpha2)) StartSequenceSkill(HarvestState);
            if (Input.GetKeyDown(KeyCode.Alpha3) && isPhase2) StartSequenceSkill(BloodSeekState);
            if (Input.GetKeyDown(KeyCode.Alpha4)) StartSequenceSkill(DashAttackState);
            if (Input.GetKeyDown(KeyCode.Alpha5)) StartSequenceSkill(BackhandState);
            if (Input.GetKeyDown(KeyCode.Alpha6)) StartSequenceSkill(HarpoonPullState);
            if (Input.GetKeyDown(KeyCode.Alpha7)) StartOpeningCombo();
#endif
        }

        private void FixedUpdate()
        {
            if (!IsAlive || shutdownRequested) return;

            if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
            {
                return;
            }

            if (!HasPlayerEnteredArena || IsStunned) return;

            if (StateMachine.CurrentState != null)
                StateMachine.CurrentState.PhysicsUpdate();
        }

        #region 開場連招、近身揮砍與憤怒招式追蹤

        private string GetSkillLabel(BossState state)
        {
            if (state == AttackState) return "OC_Swing";
            if (state == ButcherState) return BossSequenceSkill.Butcher.ToString();
            if (state == BloodSeekState) return BossSequenceSkill.BloodSeek.ToString();
            if (state == HarvestState) return BossSequenceSkill.Harvest.ToString();
            if (state == DashAttackState) return BossSequenceSkill.DashAttack.ToString();
            if (state == BackhandState) return BossSequenceSkill.Backhand.ToString();
            if (state == HarpoonPullState) return BossSequenceSkill.HarpoonPull.ToString();
            if (state == MXOverchargeState) return BossSequenceSkill.MX_Overcharge.ToString();
            if (state == MXDuckState) return BossSequenceSkill.MX_Duck.ToString();
            if (state == MXDuck2State) return BossSequenceSkill.MX_Duck2.ToString();
            if (state == MXBecomeMaterialState) return BossSequenceSkill.MX_Material.ToString();
            if (state == MXWholesaleCorpseState) return BossSequenceSkill.MX_Wholesale.ToString();
            if (state == MXWorkshopState) return BossSequenceSkill.MX_Workshop.ToString();
            if (state == MXWorkshopCorpseDisposalState) return BossSequenceSkill.MX_Disposal.ToString();
            if (state == BoltState) return "Bolt";
            return state != null ? state.GetType().Name : "UnknownSkill";
        }

        private bool IsMxSkillState(BossState state)
        {
            if (state == null) return false;
            return state == MXOverchargeState
                || state == MXDuckState
                || state == MXDuck2State
                || state == MXBecomeMaterialState
                || state == MXWholesaleCorpseState
                || state == MXWorkshopState
                || state == MXWorkshopCorpseDisposalState;
        }

        private void TrackSkillStart(BossState targetState, string skillLabel)
        {
            activeAngrySkillName = skillLabel;
            activeSkillIsAngry = (currentForm == BossFormType.Angry);
        }

        private void UpdateAngrySkillInterval()
        {
            if (!waitingAngryNextSkill) return;
            if (!IsAlive || currentForm != BossFormType.Angry || isBreakdownActive || pendingPhaseTransition || isTransitionInvulnerable || IsStunned)
            {
                waitingAngryNextSkill = false;
                angrySkillCooldownTimer = 0f;
                return;
            }

            angrySkillCooldownTimer -= Time.deltaTime;
            if (angrySkillCooldownTimer <= 0f)
            {
                angrySkillCooldownTimer = 0f;
                waitingAngryNextSkill = false;
            }
        }

        public void BeginAngrySkillInterval()
        {
            if (currentForm != BossFormType.Angry) return;
            float interval = AngrySkillIntervalSec;
            if (interval > 0f)
            {
                angrySkillCooldownTimer = interval;
                waitingAngryNextSkill = true;
            }
            else
            {
                angrySkillCooldownTimer = 0f;
                waitingAngryNextSkill = false;
            }
        }

        public void AdvanceAndStartNextAngrySequenceSkill()
        {
            if (!IsAlive || currentForm != BossFormType.Angry || isBreakdownActive || pendingPhaseTransition || isTransitionInvulnerable || IsStunned) return;
            if (waitingAngryNextSkill || IsExecutingAnyAttackOrMxSkill()) return;

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            if (seq == null || seq.Count == 0) return;

            int castIndex = ((currentSequenceIndex % seq.Count) + seq.Count) % seq.Count;
            BossSequenceSkill skillToCast = seq[castIndex];
            bool isFiller = skillToCast == BossSequenceSkill.Filler;
            BossState targetState = isFiller ? PickFillerState() : ResolveSkillState(skillToCast);

            activeSequenceIndex = castIndex;
            currentSequenceIndex = (castIndex + 1) % seq.Count;
            interruptedNextSequenceIndex = currentSequenceIndex;

            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            activeSequenceAttackState = targetState;
            TrackSkillStart(targetState, isFiller ? GetSkillLabel(targetState) : skillToCast.ToString());
            StateMachine.ChangeState(targetState);
        }

        public void StartOpeningCombo()
        {
            if (!IsAlive || isBreakdownActive || IsStunned || IsBerserkTimelineActive) return;

            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            isRunningOpeningCombo = true;
            activeSequenceIndex = -1;
            BoltState.SetChainToBackhand(true);
            activeSequenceAttackState = DashAttackState;
            TrackSkillStart(DashAttackState, GetSkillLabel(DashAttackState));
            Debug.Log("<color=yellow>[Boss 開場連招] 啟動：Charge -> Bolt -> Backhand</color>");
            StateMachine.ChangeState(DashAttackState);
        }

        public void ChainIntoBackhandFromOpeningCombo()
        {
            // 回手掏也是開場連招的一段：旗標要留到它做完，NotifyAttackCompleted 才會記為「已完成」，
            // 否則每次回到待機都會重播開場連招
            activeSequenceIndex = -1;
            BoltState.SetChainToBackhand(false);
            activeSequenceAttackState = BackhandState;
            TrackSkillStart(BackhandState, GetSkillLabel(BackhandState));
            Debug.Log("<color=yellow>[Boss 開場連招] Bolt 完成，固定接出 Backhand</color>");
            StateMachine.ChangeState(BackhandState);
        }

        public void StartSwingAttack()
        {
            if (!IsAlive || pendingPhaseTransition || isTransitionInvulnerable || isBreakdownActive || IsStunned) return;
            if (berserkTimeline != null && berserkTimeline.IsBerserkActive) return;
            if (StateMachine.CurrentState == PhaseTransitionState || StateMachine.CurrentState == BreakdownState) return;

            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            activeSequenceIndex = -1;
            activeSequenceAttackState = AttackState;
            TrackSkillStart(AttackState, GetSkillLabel(AttackState));
            StateMachine.ChangeState(AttackState);
        }

        private List<BossSequenceSkill> GetCurrentPhaseSequence()
        {
            List<BossSequenceSkill> seq = isPhase2 ? phase2Sequence : phase1Sequence;
            if (seq != null && seq.Count > 0) return seq;

            BossSequenceSkill[] mechanics = isPhase2
                ? new[] { BossSequenceSkill.MX_Duck2, BossSequenceSkill.MX_Material, BossSequenceSkill.MX_Wholesale, BossSequenceSkill.MX_Disposal }
                : new[] { BossSequenceSkill.MX_Overcharge, BossSequenceSkill.MX_Duck, BossSequenceSkill.MX_Workshop };
            var fallback = new List<BossSequenceSkill>();
            foreach (BossSequenceSkill mechanic in mechanics)
            {
                fallback.Add(BossSequenceSkill.Filler);
                fallback.Add(BossSequenceSkill.Filler);
                fallback.Add(mechanic);
            }
            return fallback;
        }

        /// <summary>
        /// 依佩妮洛普的水平距離加權隨機挑填充招，不連續出同一招。
        /// 近：連斬為主；中：材料採集、衝撞為主；遠：死亡之勾、衝撞為主。
        /// </summary>
        private BossState PickFillerState()
        {
            float distance = playerTransform != null ? Mathf.Abs(playerTransform.position.x - transform.position.x) : 0f;
            BossState combo = isPhase2 ? (BossState)BloodSeekState : ButcherState;
            BossState[] pool = { combo, DashAttackState, HarvestState, HarpoonPullState };
            float[] weights = distance <= fillerNearDistance ? new[] { 5f, 1f, 1f, 0f }
                : distance <= fillerFarDistance ? new[] { 1f, 4f, 4f, 1f }
                : new[] { 0f, 3f, 2f, 5f };

            float total = 0f;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] == lastFillerState) weights[i] = 0f;
                total += weights[i];
            }

            float roll = UnityEngine.Random.value * total;
            BossState picked = combo;
            for (int i = 0; i < pool.Length; i++)
            {
                if (weights[i] <= 0f) continue;
                picked = pool[i];
                roll -= weights[i];
                if (roll <= 0f) break;
            }

            lastFillerState = picked;
            Debug.Log($"<color=yellow>[Boss] 填充招：距離 {distance:F1} → {GetSkillLabel(picked)}</color>");
            return picked;
        }

        private BossState ResolveSkillState(BossSequenceSkill skill)
        {
            switch (skill)
            {
                case BossSequenceSkill.Filler: return null; // 沒有固定對應的招式
                case BossSequenceSkill.Butcher: return ButcherState;
                case BossSequenceSkill.MX_Overcharge: return MXOverchargeState;
                case BossSequenceSkill.Harvest: return HarvestState;
                case BossSequenceSkill.MX_Duck: return MXDuckState;
                case BossSequenceSkill.MX_Workshop: return MXWorkshopState;
                case BossSequenceSkill.Hook:
                case BossSequenceSkill.HarpoonPull: return HarpoonPullState;
                case BossSequenceSkill.BloodSeek: return isPhase2 ? BloodSeekState : ButcherState;
                case BossSequenceSkill.MX_Duck2: return MXDuck2State;
                case BossSequenceSkill.MX_Material: return MXBecomeMaterialState;
                case BossSequenceSkill.MX_Wholesale: return MXWholesaleCorpseState;
                case BossSequenceSkill.MX_Disposal: return MXWorkshopCorpseDisposalState;
                case BossSequenceSkill.DashAttack: return DashAttackState;
                case BossSequenceSkill.Backhand: return BackhandState;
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
            if (skillState == null || !IsAlive || isBreakdownActive || IsStunned) return;
            if (skillState == BloodSeekState && !isPhase2) return;

            hasPlayerEnteredArena = true;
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
                activeSequenceIndex = idx;
                currentSequenceIndex = idx;
            }
            else
            {
                activeSequenceIndex = -1;
            }

            activeSequenceAttackState = skillState;
            TrackSkillStart(skillState, GetSkillLabel(skillState));
            StateMachine.ChangeState(skillState);
        }

        public void NotifyAttackCompleted(BossState completedState)
        {
            if (activeSkillIsAngry && !string.IsNullOrEmpty(activeAngrySkillName))
            {
                DevToolsGMAndCsvLogger.Instance?.LogBossAngrySkill(
                    activeAngrySkillName,
                    isPhase2 ? "Phase2" : "Phase1",
                    interruptedByBreakdown: false,
                    "Status=Completed"
                );
            }
            activeAngrySkillName = string.Empty;
            activeSkillIsAngry = false;

            if (completedState == DashAttackState && isRunningOpeningCombo && IsAlive && !isBreakdownActive && !pendingPhaseTransition)
            {
                activeSequenceIndex = -1;
                activeSequenceAttackState = BoltState;
                TrackSkillStart(BoltState, GetSkillLabel(BoltState));
                Debug.Log("<color=yellow>[Boss 開場連招] Charge 完成，接續 Bolt</color>");
                StateMachine.ChangeState(BoltState);
                return;
            }

            // 連斬／衝撞出完招時佩妮洛普在身後近處，直接派生回手掏
            bool canDeriveBackhand = completedState == ButcherState || completedState == BloodSeekState || completedState == DashAttackState;
            if (canDeriveBackhand && IsPlayerBehind() && IsAlive && !isBreakdownActive && !pendingPhaseTransition
                && !(berserkTimeline != null && berserkTimeline.IsBerserkActive))
            {
                activeSequenceIndex = -1;
                activeSequenceAttackState = BackhandState;
                TrackSkillStart(BackhandState, GetSkillLabel(BackhandState));
                Debug.Log("<color=yellow>[Boss] 佩妮洛普在身後，派生 Backhand</color>");
                StateMachine.ChangeState(BackhandState);
                return;
            }

            if (completedState == BackhandState && isRunningOpeningCombo)
            {
                openingComboCompleted = true;
            }

            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);

            if (activeSequenceAttackState == completedState)
            {
                activeSequenceAttackState = null;
                activeSequenceIndex = -1;
            }

            if (currentForm == BossFormType.Angry && !isBreakdownActive && !pendingPhaseTransition)
            {
                BeginAngrySkillInterval();
            }

            TryStartBerserkTimelineIfReady();
        }

        private bool IsPlayerBehind()
        {
            if (playerTransform == null) return false;
            float behind = -(playerTransform.position.x - transform.position.x) * GetFacingSignX(); // 正值表示在身後
            return behind > 0.25f && behind <= backhandDeriveDistance;
        }

        public void ExecuteNextSequenceAttack()
        {
            if (!IsAlive || pendingPhaseTransition || isTransitionInvulnerable || isBreakdownActive || IsStunned) return;
            if (berserkTimeline != null && berserkTimeline.IsBerserkActive) return;
            if (StateMachine.CurrentState == PhaseTransitionState || StateMachine.CurrentState == BreakdownState) return;

            if (currentForm == BossFormType.Angry)
            {
                if (!waitingAngryNextSkill)
                {
                    AdvanceAndStartNextAngrySequenceSkill();
                }
                return;
            }

            bool isFirstActionOfBattle = !battleStartedLogged;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();

            if ((isFirstActionOfBattle && playOpeningComboOnBattleStart) || (!openingComboCompleted && playOpeningComboOnBattleStart))
            {
                StartOpeningCombo();
                return;
            }

            openingComboCompleted = true;
            StartSwingAttack();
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
            lastTimelineMilestone = string.Empty;
            calmEndedTriggered = false;
            m6EndedTriggered = false;
            berserkTimelineStarted = false;
            openingComboCompleted = false;
            SetAttackableByPlayerAndPartner(true);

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
            SetAttackableByPlayerAndPartner(true);

            if (berserkTimeline != null && berserkTimeline.IsBerserkActive)
            {
                berserkTimeline.StopBerserkTimeline(snapBossToArenaEnd: false);
            }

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

        /// <summary>出招前立刻轉向玩家（平常的轉向在狀態更新之後才跑，會慢一格）。</summary>
        public void FacePlayerNow() => HandleFacing();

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
                // 幾乎重疊時不換邊，否則會每格來回翻面
                if (Mathf.Abs(playerTransform.position.x - transform.position.x) < 0.25f) return;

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

        public void GM_JumpToForm(BossFormType targetForm)
        {
            GM_JumpToForm(targetForm, targetPhase: null);
        }

        public void GM_JumpToForm(BossFormType targetForm, int? targetPhase)
        {
            if (!IsAlive) return;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            SetAttackableByPlayerAndPartner(true);

            bool previousPhase2 = isPhase2;
            bool phaseExplicitlySet = targetPhase.HasValue && (targetPhase.Value == 1 || targetPhase.Value == 2);

            if (phaseExplicitlySet)
            {
                isPhase2 = targetPhase.Value == 2;
                pendingPhaseTransition = false;
                isTransitionInvulnerable = false;

                if (berserkTimeline != null && berserkTimeline.IsBerserkActive)
                {
                    berserkTimeline.StopBerserkTimeline(snapBossToArenaEnd: false);
                }

                if (isPhase2)
                {
                    m6EndedTriggered = true;
                    pendingBerserkAfterAttack = false;
                }
                else
                {
                    berserkTimelineStarted = false;
                }
            }

            if (targetForm == BossFormType.Breakdown)
            {
                currentPoise = 0f;
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);

                if (!isBreakdownActive)
                {
                    EnterBreakdownState();
                }
                else
                {
                    SnapBossToGroundIfNeeded();
                    SetForm(
                        BossFormType.Breakdown,
                        forceNotify: true,
                        reason: $"GM_JumpToForm_Breakdown_P{(isPhase2 ? 2 : 1)}",
                        allowPhase2Override: !phaseExplicitlySet
                    );
                }

                if (previousPhase2 != isPhase2)
                {
                    OnPhaseChanged?.Invoke(isPhase2);
                    DevToolsGMAndCsvLogger.Instance?.LogBossPhaseChanged(
                        previousPhase2 ? "Phase2" : "Phase1",
                        isPhase2 ? "Phase2" : "Phase1",
                        currentHealth,
                        maxHealth,
                        "GM_JumpToForm_Breakdown"
                    );
                }
                return;
            }

            if (isBreakdownActive)
            {
                isBreakdownActive = false;
                isCompletingBreakdown = false;
                isFacingLocked = false;
                activeSequenceAttackState = null;
                activeSequenceIndex = -1;
                waitingAngryNextSkill = false;
                angrySkillCooldownTimer = 0f;
                if (maxPoise > 0f && currentPoise <= 0f)
                {
                    currentPoise = maxPoise;
                    OnPoiseChanged?.Invoke(currentPoise, maxPoise);
                }
                if (StateMachine.CurrentState == BreakdownState)
                {
                    StateMachine.ChangeState(IdleState);
                }
            }

            BossFormType resolvedForm = targetForm;

            if (targetForm == BossFormType.Angry)
            {
                m6EndedTriggered = true;
            }
            else if (targetForm == BossFormType.Berserk)
            {
                if (isPhase2)
                {
                    if (phaseExplicitlySet)
                    {
                        isPhase2 = false;
                    }
                    else
                    {
                        resolvedForm = BossFormType.Angry;
                    }
                }

                if (!isPhase2)
                {
                    pendingPhaseTransition = false;
                    calmEndedTriggered = true;
                    waitingAngryNextSkill = false;
                    angrySkillCooldownTimer = 0f;
                    TryStartBerserkTimelineIfReady();
                }
            }
            else if (targetForm == BossFormType.Calm)
            {
                if (isPhase2)
                {
                    if (phaseExplicitlySet)
                    {
                        isPhase2 = false;
                    }
                    else
                    {
                        resolvedForm = BossFormType.Angry;
                    }
                }

                if (!isPhase2)
                {
                    pendingPhaseTransition = false;
                    calmEndedTriggered = false;
                    m6EndedTriggered = false;
                    berserkTimelineStarted = false;
                    waitingAngryNextSkill = false;
                    angrySkillCooldownTimer = 0f;
                    if (battleStartTime >= 0f)
                    {
                        battleStartTime = Time.time;
                    }
                }
            }

            pendingBerserkAfterAttack = false;
            SetForm(
                resolvedForm,
                forceNotify: true,
                reason: $"GM_JumpToForm_{resolvedForm}_P{(isPhase2 ? 2 : 1)}",
                allowPhase2Override: !phaseExplicitlySet
            );

            if (previousPhase2 != isPhase2)
            {
                OnPhaseChanged?.Invoke(isPhase2);
                DevToolsGMAndCsvLogger.Instance?.LogBossPhaseChanged(
                    previousPhase2 ? "Phase2" : "Phase1",
                    isPhase2 ? "Phase2" : "Phase1",
                    currentHealth,
                    maxHealth,
                    $"GM_JumpToForm_{resolvedForm}"
                );
            }
        }

        public void GM_SetPoise(float poiseValue)
        {
            if (!IsAlive || maxPoise <= 0f) return;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();

            float clamped = Mathf.Clamp(poiseValue, 0f, maxPoise);
            currentPoise = clamped;
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);

            if (currentPoise <= 0f && !isBreakdownActive)
            {
                EnterBreakdownState();
            }
        }

        public void GM_SetHealth(float hpValue)
        {
            if (isDead) return;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();

            float clamped = Mathf.Clamp(hpValue, 0f, maxHealth);
            currentHealth = clamped;
            OnHealthChanged?.Invoke(currentHealth, maxHealth);

            if (!isPhase2 && phase1HealthLock > 0f && currentHealth <= phase1HealthLock)
            {
                pendingPhaseTransition = true;
            }

            if (currentHealth <= 0f)
            {
                Die();
            }
        }

        public string GM_GetTimelineSummary()
        {
            float elapsed = BattleElapsedSec;
            float berserkElapsed = 0f;
            string nextMilestone = "None";

            if (berserkTimeline != null && berserkTimeline.IsBerserkActive)
            {
                object elapsedObj = GetMemberFloatOrNull(berserkTimeline, new[] { "ElapsedSec", "CurrentTime", "TimelineElapsedSec", "elapsedSec" });
                if (elapsedObj is float fVal) berserkElapsed = fVal;

                object nextObj = GetMemberStringOrNull(berserkTimeline, new[] { "NextMilestoneName", "NextMilestone", "nextMilestoneName" });
                if (nextObj is string sVal && !string.IsNullOrWhiteSpace(sVal)) nextMilestone = sVal;
            }

            string calmStatus = calmEndedTriggered
                ? $"CalmEnded(TimelineStarted={berserkTimelineStarted})"
                : (calmDurationSec > 0f ? $"CalmRemaining:{Mathf.Max(0f, calmDurationSec - elapsed):F1}s" : "CalmNoDuration");
            string m6Status = m6EndedTriggered ? "M6Ended->Angry" : "M6Pending";

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            int safeIndex = seq.Count > 0
                ? Mathf.Clamp(isBreakdownActive ? interruptedNextSequenceIndex : currentSequenceIndex, 0, seq.Count - 1)
                : 0;
            string currentSkill = seq.Count > 0 ? seq[safeIndex].ToString() : "None";

            string nextSkill = "None";
            if (berserkTimeline != null && berserkTimeline.IsBerserkActive)
            {
                nextSkill = nextMilestone;
            }
            else if (isRunningOpeningCombo)
            {
                nextSkill = "OpeningCombo(Charge->Bolt->Backhand)";
            }
            else if (seq.Count > 0)
            {
                int nextIdx = (safeIndex + 1) % seq.Count;
                nextSkill = seq[nextIdx].ToString();
            }

            string thresholds = $"Thresholds[HpLock<={phase1HealthLock:F0},CalmEnd={calmDurationSec:F1}s,Poise={maxPoise:F0},Breakdown={breakdownDurationSec:F1}s]";

            string angryLoopInfo = string.Empty;
            if (currentForm == BossFormType.Angry)
            {
                string loopList = seq.Count > 0 ? string.Join(" -> ", seq) : "None";
                angryLoopInfo = $" | AngryLoopPos={safeIndex + 1}/{seq.Count} (Idx={safeIndex},Curr={currentSkill}) | Seq=[{loopList}]";
            }

            return $"ArenaEntered={HasPlayerEnteredArena} | Started={battleStartedLogged} | TimelineTime={elapsed:F2}s (BerserkTime={berserkElapsed:F2}s) | Form={currentForm} | Phase2={isPhase2} | Attackable={isAttackableByPlayerAndPartner} | NextSkill={nextSkill} | {thresholds} | {calmStatus} | {m6Status}{angryLoopInfo}";
        }

        private static object GetMemberFloatOrNull(object target, string[] names)
        {
            if (target == null) return null;
            Type t = target.GetType();
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (string n in names)
            {
                PropertyInfo p = t.GetProperty(n, flags);
                if (p != null && (p.PropertyType == typeof(float) || p.PropertyType == typeof(double)))
                    return Convert.ToSingle(p.GetValue(target));
                FieldInfo f = t.GetField(n, flags);
                if (f != null && (f.FieldType == typeof(float) || f.FieldType == typeof(double)))
                    return Convert.ToSingle(f.GetValue(target));
            }
            return null;
        }

        private static object GetMemberStringOrNull(object target, string[] names)
        {
            if (target == null) return null;
            Type t = target.GetType();
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (string n in names)
            {
                PropertyInfo p = t.GetProperty(n, flags);
                if (p != null)
                {
                    object val = p.GetValue(target);
                    if (val != null) return val.ToString();
                }
                FieldInfo f = t.GetField(n, flags);
                if (f != null)
                {
                    object val = f.GetValue(target);
                    if (val != null) return val.ToString();
                }
            }
            return null;
        }

        public bool GM_CastSkillByName(string skillName)
        {
            if (!IsAlive || isBreakdownActive || IsStunned || string.IsNullOrWhiteSpace(skillName)) return false;

            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            string trimmed = skillName.Trim();

            if (trimmed.Equals("OpeningCombo", StringComparison.OrdinalIgnoreCase))
            {
                StartOpeningCombo();
                return true;
            }

            if (trimmed.Equals("Swing", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("OC_Swing", StringComparison.OrdinalIgnoreCase))
            {
                StartSwingAttack();
                return true;
            }

            if (trimmed.Equals("Bolt", StringComparison.OrdinalIgnoreCase))
            {
                activeSequenceIndex = -1;
                activeSequenceAttackState = BoltState;
                TrackSkillStart(BoltState, "Bolt");
                StateMachine.ChangeState(BoltState);
                return true;
            }

            if (trimmed.Equals("BloodSeek", StringComparison.OrdinalIgnoreCase))
            {
                if (!isPhase2)
                {
                    isPhase2 = true;
                }
                activeSequenceIndex = FindSequenceIndexForState(BloodSeekState, GetCurrentPhaseSequence());
                activeSequenceAttackState = BloodSeekState;
                TrackSkillStart(BloodSeekState, BossSequenceSkill.BloodSeek.ToString());
                StateMachine.ChangeState(BloodSeekState);
                return true;
            }

            if (TryResolveMxAliasState(trimmed, out BossState mxState, out string mxLabel))
            {
                activeSequenceIndex = FindSequenceIndexForState(mxState, GetCurrentPhaseSequence());
                activeSequenceAttackState = mxState;
                TrackSkillStart(mxState, mxLabel);
                StateMachine.ChangeState(mxState);
                return true;
            }

            if (TryJumpTimelineMilestoneByName(trimmed))
            {
                return true;
            }

            if (Enum.TryParse<BossSequenceSkill>(trimmed, true, out BossSequenceSkill parsedSkill))
            {
                BossState targetState = ResolveSkillState(parsedSkill);
                activeSequenceIndex = FindSequenceIndexForState(targetState, GetCurrentPhaseSequence());
                activeSequenceAttackState = targetState;
                TrackSkillStart(targetState, parsedSkill.ToString());
                StateMachine.ChangeState(targetState);
                return true;
            }

            return false;
        }

        private bool TryResolveMxAliasState(string name, out BossState targetState, out string label)
        {
            targetState = null;
            label = name;

            switch (name.ToLowerInvariant())
            {
                case "mx_overcharge":
                case "overcharge":
                    targetState = MXOverchargeState;
                    label = BossSequenceSkill.MX_Overcharge.ToString();
                    return targetState != null;

                case "mx_duck":
                case "duck":
                    targetState = MXDuckState;
                    label = BossSequenceSkill.MX_Duck.ToString();
                    return targetState != null;

                case "mx_duck2":
                case "duck2":
                    targetState = MXDuck2State;
                    label = BossSequenceSkill.MX_Duck2.ToString();
                    return targetState != null;

                case "mx_material":
                case "mx_becomematerial":
                case "becomematerial":
                    targetState = MXBecomeMaterialState;
                    label = BossSequenceSkill.MX_Material.ToString();
                    return targetState != null;

                case "mx_wholesale":
                case "mx_wholesalecorpse":
                case "wholesalecorpse":
                    targetState = MXWholesaleCorpseState;
                    label = BossSequenceSkill.MX_Wholesale.ToString();
                    return targetState != null;

                case "mx_workshop":
                case "workshop":
                    targetState = MXWorkshopState;
                    label = BossSequenceSkill.MX_Workshop.ToString();
                    return targetState != null;

                case "mx_disposal":
                case "mx_workshopcorpsedisposal":
                case "workshopcorpsedisposal":
                case "corpsedisposal":
                    targetState = MXWorkshopCorpseDisposalState;
                    label = BossSequenceSkill.MX_Disposal.ToString();
                    return targetState != null;

                default:
                    return false;
            }
        }

        private bool TryJumpTimelineMilestoneByName(string name)
        {
            if (berserkTimeline == null)
            {
                berserkTimeline = GetComponent<BossBerserkTimeline>()
                    ?? GetComponentInChildren<BossBerserkTimeline>()
                    ?? FindAnyObjectByType<BossBerserkTimeline>();
            }
            if (berserkTimeline == null) return false;

            BossBerserkTimeline.BerserkMilestone milestone = BossBerserkTimeline.BerserkMilestone.None;
            switch (name.ToLowerInvariant())
            {
                case "m1":
                case "m1_platformraise":
                    milestone = BossBerserkTimeline.BerserkMilestone.M1_PlatformRaise;
                    break;
                case "m2":
                case "m2_minionsandbagsdrop":
                    milestone = BossBerserkTimeline.BerserkMilestone.M2_MinionsAndBagsDrop;
                    break;
                case "m3":
                case "m3_carlmidair":
                    milestone = BossBerserkTimeline.BerserkMilestone.M3_CarlMidAir;
                    break;
                case "m4":
                case "m4_triplesaw":
                    milestone = BossBerserkTimeline.BerserkMilestone.M4_TripleSaw;
                    break;
                case "m5":
                case "m5_platformandobstacle":
                    milestone = BossBerserkTimeline.BerserkMilestone.M5_PlatformAndObstacle;
                    break;
                case "m6":
                case "m6_arenaendreentry":
                    milestone = BossBerserkTimeline.BerserkMilestone.M6_ArenaEndReentry;
                    break;
                default:
                    return false;
            }

            if (!berserkTimeline.IsBerserkActive)
            {
                SetForm(BossFormType.Berserk, forceNotify: false, reason: $"JumpToMilestone_{milestone}");
                berserkTimeline.StartBerserkTimeline();
            }
            berserkTimeline.JumpToMilestone(milestone);
            return true;
        }

        public void NotifyM6Ended()
        {
            if (!IsAlive) return;
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            SetAttackableByPlayerAndPartner(true);

            m6EndedTriggered = true;
            OnM6Ended?.Invoke();

            CheckTimelineMilestone();

            if (!isBreakdownActive && currentForm != BossFormType.Breakdown)
            {
                SetForm(BossFormType.Angry, forceNotify: false, reason: "M6Ended");
            }
        }

        public void SetTransitionInvulnerable(bool invulnerable)
        {
            isTransitionInvulnerable = invulnerable;
        }

        public void RefreshPoiseUI()
        {
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);
        }

        public void CompletePhaseTransition()
        {
            pendingPhaseTransition = false;
            pendingBerserkAfterAttack = false;
            isTransitionInvulnerable = false;
            SetAttackableByPlayerAndPartner(true);
            isBreakdownActive = false;
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            isPhase2 = true;
            currentSequenceIndex = 0;
            activeSequenceIndex = -1;
            interruptedNextSequenceIndex = 0;
            activeSequenceAttackState = null;
            waitingAngryNextSkill = false;
            angrySkillCooldownTimer = 0f;
            activeAngrySkillName = string.Empty;
            activeSkillIsAngry = false;

            if (maxPoise > 0f)
            {
                currentPoise = maxPoise;
                RefreshPoiseUI();
            }

            SetForm(BossFormType.Angry, forceNotify: true, reason: "Phase2TransitionCompleted");
            OnPhaseChanged?.Invoke(true);
            DevToolsGMAndCsvLogger.Instance?.LogBossPhaseChanged("Phase1", "Phase2", currentHealth, maxHealth, "TransitionCompleted");
            DevToolsGMAndCsvLogger.Instance?.LogEvent("06_Boss", "Phase2Entered", $"Hp={currentHealth}/{maxHealth},Poise={currentPoise}/{maxPoise},ElapsedSec={BattleElapsedSec:F2}");
            Debug.Log($"<color=red>[Boss 階段] 轉場結束，正式進入第二階段，切至憤怒型態並補滿韌性（{currentPoise}/{maxPoise}）！</color>");
        }

        private bool IsMixedRoutineInProgress()
        {
            if (isRunningOpeningCombo) return true;
            if (pendingBerserkAfterAttack) return true;
            if (berserkTimeline != null && berserkTimeline.IsBerserkActive) return true;
            return false;
        }

        private bool IsExecutingAnyAttackOrMxSkill()
        {
            if (activeSequenceAttackState != null) return true;
            if (IsMxSkillState(activeSequenceAttackState)) return true;

            BossState current = StateMachine.CurrentState;
            if (current != null)
            {
                if (current.StateType == BossStateType.Attack || IsMxSkillState(current))
                {
                    return true;
                }
            }

            return false;
        }

        private void TryEnterPendingPhaseTransition()
        {
            if (!pendingPhaseTransition || isPhase2 || !IsAlive) return;
            if (StateMachine.CurrentState == PhaseTransitionState) return;

            if (IsInBreakdown || isCompletingBreakdown) return;
            if (IsMixedRoutineInProgress()) return;
            if (IsExecutingAnyAttackOrMxSkill()) return;

            if (StateMachine.CurrentState != null && StateMachine.CurrentState.StateType == BossStateType.BreakdownPBR)
            {
                return;
            }

            pendingPhaseTransition = false;
            StateMachine.ChangeState(PhaseTransitionState);
        }

        private bool IsCurrentlyExecutingAttack()
        {
            if (IsExecutingAnyAttackOrMxSkill()) return true;
            if (berserkTimeline != null && berserkTimeline.IsBerserkActive) return true;
            return false;
        }

        private void TryStartBerserkTimelineIfReady()
        {
            if (!IsAlive || isPhase2 || isBreakdownActive) return;
            if (!calmEndedTriggered || berserkTimelineStarted) return;
            if (IsCurrentlyExecutingAttack())
            {
                pendingBerserkAfterAttack = true;
                return;
            }

            pendingBerserkAfterAttack = false;
            berserkTimelineStarted = true;

            // B1.2：平靜時間到進入狂暴時韌性補滿，否則可能一開始就低於門檻，直接跳過屍袋
            if (maxPoise > 0f)
            {
                currentPoise = maxPoise;
                RefreshPoiseUI();
            }
            SetForm(BossFormType.Berserk, forceNotify: false, reason: "CalmTimeout");

            if (berserkTimeline != null)
            {
                berserkTimeline.StartBerserkTimeline();
            }
            else
            {
                Debug.LogWarning("[BossController] 平靜結束且招式做完，但未找到 BossBerserkTimeline，直接切至 Angry。");
                HandleBerserkEnded();
            }
        }

        private void HandleBerserkEnded()
        {
            if (!IsAlive) return;

            SetAttackableByPlayerAndPartner(true);
            pendingBerserkAfterAttack = false;
            currentSequenceIndex = 0;
            activeSequenceIndex = -1;
            interruptedNextSequenceIndex = 0;
            waitingAngryNextSkill = false;
            angrySkillCooldownTimer = 0f;

            if (isPhase2)
            {
                SetForm(BossFormType.Angry, forceNotify: true, reason: "BerserkEnded_Phase2");
                return;
            }

            m6EndedTriggered = true;
            CheckTimelineMilestone();

            if (!isBreakdownActive && currentForm != BossFormType.Breakdown)
            {
                SetForm(BossFormType.Angry, forceNotify: true, reason: "M6Ended");
            }

            if (!pendingPhaseTransition && !isTransitionInvulnerable && StateMachine.CurrentState != PhaseTransitionState && StateMachine.CurrentState != BreakdownState)
            {
                StateMachine.ChangeState(IdleState);
            }
        }

        // 27：爆條結束後一律進入憤怒型態，不再因處於平靜中而回到平靜
        private BossFormType EvaluateTimelineForm(bool forceAngryAfterBreakdown = false)
        {
            if (forceAngryAfterBreakdown || isPhase2 || m6EndedTriggered)
            {
                return BossFormType.Angry;
            }

            if (calmEndedTriggered)
            {
                return BossFormType.Berserk;
            }

            return BossFormType.Calm;
        }

        private void CheckTimelineMilestone()
        {
            if (!battleStartedLogged || battleStartTime < 0f) return;

            float elapsed = BattleElapsedSec;
            string milestone = null;

            if (m6EndedTriggered && lastTimelineMilestone != "M6Ended")
            {
                milestone = "M6Ended";
            }
            else if (calmEndedTriggered && string.IsNullOrEmpty(lastTimelineMilestone))
            {
                milestone = $"CalmEnd_{calmDurationSec:F1}s";
            }

            if (!string.IsNullOrEmpty(milestone) && milestone != lastTimelineMilestone)
            {
                lastTimelineMilestone = milestone;
                DevToolsGMAndCsvLogger.Instance?.LogBossTimelineAdvanced(
                    milestone,
                    elapsed,
                    EvaluateTimelineForm(),
                    isPhase2
                );
            }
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
            if (battleStartedLogged && battleStartTime >= 0f && !calmEndedTriggered && calmDurationSec > 0f)
            {
                if (BattleElapsedSec >= calmDurationSec)
                {
                    calmEndedTriggered = true;
                }
            }

            if (isBreakdownActive || currentForm == BossFormType.Breakdown)
            {
                return;
            }

            CheckTimelineMilestone();
            UpdateCalmPoiseRegen();

            if (currentForm == BossFormType.Calm && calmEndedTriggered && !isPhase2)
            {
                if (IsCurrentlyExecutingAttack())
                {
                    pendingBerserkAfterAttack = true;
                    return;
                }

                TryStartBerserkTimelineIfReady();
                return;
            }

            BossFormType targetForm = EvaluateTimelineForm();
            pendingBerserkAfterAttack = false;
            if (targetForm != currentForm)
            {
                string reason = targetForm == BossFormType.Berserk
                    ? "CalmTimeout"
                    : (targetForm == BossFormType.Angry ? "M6Ended" : "TimelineSync");
                SetForm(targetForm, forceNotify: false, reason: reason);
            }
        }

        private void SetForm(BossFormType nextForm, bool forceNotify, string reason = "", bool allowPhase2Override = true)
        {
            if (allowPhase2Override && isPhase2 && (nextForm == BossFormType.Calm || nextForm == BossFormType.Berserk))
            {
                nextForm = BossFormType.Angry;
            }

            BossFormType prevForm = currentForm;
            if (!forceNotify && prevForm == nextForm) return;

            currentForm = nextForm;
            if (prevForm != nextForm)
            {
                string reasonText = string.IsNullOrWhiteSpace(reason) ? "Unspecified" : reason;
                Debug.Log($"<color=cyan>[Boss 型態狀態機] {prevForm} -> {currentForm}（Reason={reasonText}，Phase2={isPhase2}，戰鬥經過時間：{BattleElapsedSec:F1}s）</color>");
                DevToolsGMAndCsvLogger.Instance?.LogBossFormChanged(
                    prevForm,
                    currentForm,
                    isPhase2,
                    currentHealth,
                    maxHealth,
                    currentPoise,
                    maxPoise,
                    reasonText
                );
            }

            OnFormChanged?.Invoke(prevForm, currentForm);
        }

        private void SnapBossToGroundIfNeeded()
        {
            if (berserkTimeline != null && (berserkTimeline.IsBerserkActive || berserkTimeline.IsHalfAir))
            {
                berserkTimeline.SnapBossToGround(preserveCurrentX: true);
                return;
            }

            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null && Mathf.Approximately(rb.gravityScale, 0f))
            {
                rb.gravityScale = 1f;
                rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
            }

            float groundY = berserkTimeline != null ? berserkTimeline.BossGroundY : 0f;
            if (transform.position.y > groundY + 0.01f)
            {
                transform.position = new Vector3(transform.position.x, groundY, transform.position.z);
            }
        }

        private void EnterBreakdownState()
        {
            if (isBreakdownActive) return;

            SetAttackableByPlayerAndPartner(true);
            SnapBossToGroundIfNeeded();

            if (StateMachine.CurrentState != null && StateMachine.CurrentState != BreakdownState)
            {
                StateMachine.CurrentState.Exit();
            }

            List<BossSequenceSkill> seq = GetCurrentPhaseSequence();
            int seqCount = seq != null ? seq.Count : 0;
            bool wasExecutingSequenceSkill = activeSequenceAttackState != null && activeSequenceIndex >= 0 && seqCount > 0;

            if (wasExecutingSequenceSkill)
            {
                interruptedNextSequenceIndex = (activeSequenceIndex + 1) % seqCount;
            }
            else if (seqCount > 0)
            {
                interruptedNextSequenceIndex = ((currentSequenceIndex % seqCount) + seqCount) % seqCount;
            }
            else
            {
                interruptedNextSequenceIndex = 0;
            }

            if (activeSkillIsAngry && !string.IsNullOrEmpty(activeAngrySkillName))
            {
                DevToolsGMAndCsvLogger.Instance?.LogBossAngrySkill(
                    activeAngrySkillName,
                    isPhase2 ? "Phase2" : "Phase1",
                    interruptedByBreakdown: true,
                    $"NextIndex={interruptedNextSequenceIndex}"
                );
            }
            activeAngrySkillName = string.Empty;
            activeSkillIsAngry = false;

            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            waitingAngryNextSkill = false;
            angrySkillCooldownTimer = 0f;
            activeSequenceAttackState = null;
            activeSequenceIndex = -1;
            isFacingLocked = false;
            isBreakdownActive = true;

            SetForm(BossFormType.Breakdown, forceNotify: true, reason: "PoiseZeroBreak");
            OnPoiseBroken?.Invoke();

            currentPoise = 0f;
            OnPoiseChanged?.Invoke(currentPoise, maxPoise);

            StateMachine.ChangeState(BreakdownState);
        }

        public void ClearBreakdownStateFlag()
        {
            isBreakdownActive = false;
        }

        // 27：爆條結束後一律進入憤怒型態
        public void CompleteBreakdownAndResumeNextSkill(float radius, float pushDistance)
        {
            if (!isBreakdownActive || isCompletingBreakdown) return;
            isCompletingBreakdown = true;

            if (berserkTimeline != null && berserkTimeline.IsBerserkActive)
            {
                berserkTimeline.StopBerserkTimeline(snapBossToArenaEnd: false);
            }

            SetAttackableByPlayerAndPartner(true);
            SnapBossToGroundIfNeeded();
            isBreakdownActive = false;
            isFacingLocked = false;
            pendingBerserkAfterAttack = false;
            m6EndedTriggered = true;
            currentSequenceIndex = interruptedNextSequenceIndex;
            activeSequenceIndex = -1;
            activeSequenceAttackState = null;
            waitingAngryNextSkill = false;
            angrySkillCooldownTimer = 0f;

            if (maxPoise > 0f)
            {
                currentPoise = maxPoise;
                OnPoiseChanged?.Invoke(currentPoise, maxPoise);
            }

            ApplyShockwavePushOnly(radius, pushDistance);
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Carl_Wake, transform.position);

            BossFormType nextForm = EvaluateTimelineForm(forceAngryAfterBreakdown: true);
            SetForm(nextForm, forceNotify: true, reason: "BreakdownEnded_ToAngry");

            Debug.Log($"<color=yellow>[Boss 爆條結束] 起身震退（半徑 {radius:F1}、推 {pushDistance:F1}、不傷害），韌性補滿並進入憤怒型態！</color>");

            try
            {
                if (!pendingPhaseTransition && !isTransitionInvulnerable && IsAlive)
                {
                    StateMachine.ChangeState(IdleState);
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

            // B1.8：起身震退只推開「操控角色」。
            // 舊版會推半徑內所有碰撞體，連地板（沒有 Rigidbody）都被推走 4 unit，
            // 場地縮成 17.8 寬後地板被推開，角色與老卡爾直接掉下去。
            Vector2 origin = transform.position;
            HashSet<Transform> pushedTransforms = new HashSet<Transform>();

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
                    Rigidbody2D targetRb = t.GetComponent<Rigidbody2D>() ?? t.GetComponentInParent<Rigidbody2D>();
                    PushTargetWithRigidbody(targetRb, t, horizontalDir * pushDistance);
                    pushedTransforms.Add(t);
                }
            }
        }

        private void PushTargetWithRigidbody(Rigidbody2D rb, Transform targetRoot, Vector2 delta)
        {
            if (rb != null)
            {
                rb.MovePosition(rb.position + delta);
            }
            else if (targetRoot != null)
            {
                targetRoot.position += (Vector3)delta;
            }
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (!IsAlive || isTransitionInvulnerable || !isAttackableByPlayerAndPartner) return;

            hasPlayerEnteredArena = true;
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
            if (!IsAlive || isTransitionInvulnerable || !isAttackableByPlayerAndPartner || isBreakdownActive || poiseAmount <= 0f || maxPoise <= 0f) return;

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
            if (isDead || isTransitionInvulnerable || !isAttackableByPlayerAndPartner || amount <= 0f) return;

            hasPlayerEnteredArena = true;
            LogBossBattleStart();

            OnDamageTaken?.Invoke(amount);

            float nextHealth = currentHealth - amount;

            if (!isPhase2 && nextHealth <= phase1HealthLock)
            {
                bool wasPending = pendingPhaseTransition;
                currentHealth = Mathf.Min(currentHealth, phase1HealthLock);
                pendingPhaseTransition = true;
                OnHealthChanged?.Invoke(currentHealth, maxHealth);
                if (!wasPending)
                {
                    DevToolsGMAndCsvLogger.Instance?.LogBossPhaseChanged(
                        "Phase1",
                        "Phase2_Pending",
                        currentHealth,
                        maxHealth,
                        $"HpLock<={phase1HealthLock}"
                    );
                }
                Debug.Log($"<color=orange>[Boss] 一階段鎖血生效！血量鎖定在 {currentHealth}/{maxHealth}（超出部分不扣血），等待當前招式、混合機制與爆條結束後進轉場</color>");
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
            SetAttackableByPlayerAndPartner(true);
            isFacingLocked = false;
            isRunningOpeningCombo = false;
            BoltState.SetChainToBackhand(false);
            waitingAngryNextSkill = false;
            angrySkillCooldownTimer = 0f;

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
            RequestShutdown();
            onDefeated?.Invoke();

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
            hasPlayerEnteredArena = true;
            LogBossBattleStart();
            TakeDamage(currentHealth);
        }

        [ContextMenu("測試：M6 結束 → 憤怒型態")]
        private void TestNotifyM6Ended()
        {
            NotifyM6Ended();
        }

        #endregion
    }
}