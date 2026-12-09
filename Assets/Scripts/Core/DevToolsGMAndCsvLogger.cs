using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Tether.Boss;
using Tether.Player;
using UnityEngine;

public enum BossGmTargetPhase
{
    Auto = 0,
    Phase1 = 1,
    Phase2 = 2
}

public class DevToolsGMAndCsvLogger : MonoBehaviour
{
    public static DevToolsGMAndCsvLogger Instance { get; private set; }

    [Header("核心引用")]
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerShooting playerShooting;
    [SerializeField] private PartnerController partnerController;
    [SerializeField] private SwitchManager switchManager;
    [SerializeField] private HealthSystem healthSystem;
    [SerializeField] private LoadoutConfig gmTestLoadout;

    [Header("05 機制物件 GM 生成設定")]
    [SerializeField] private DestructibleProp destructiblePropPrefab;
    [SerializeField] private float cursorInspectRadius = 1.2f;

    [Header("06 Boss 專用 GM 設定")]
    [SerializeField] private BossController bossController;
    [SerializeField] private OC_Bag gmCorpseBagPrefab;
    [SerializeField] private MinionController gmMinionPrefab;
    [SerializeField] private float gmTargetPoiseValue = 100f;
    [SerializeField] private float gmTargetHpValue = 500f;
    [SerializeField]
    private string[] gmBossSkillNames =
    {
        "OpeningCombo",
        "Swing",
        "Bolt",
        "Butcher",
        "Harvest",
        "Hook",
        "BloodSeek",
        "MX_Overcharge",
        "MX_Duck",
        "MX_Duck2",
        "MX_Material",
        "MX_Wholesale",
        "MX_Workshop",
        "MX_Disposal",
        "M1_PlatformRaise",
        "M2_MinionsAndBagsDrop",
        "M3_CarlMidAir",
        "M4_TripleSaw",
        "M5_PlatformAndObstacle",
        "M6_ArenaEndReentry"
    };

    [Header("GM 快捷鍵與面板設定（僅 Editor / Development Build 生效）")]
    [SerializeField] private KeyCode toggleGmPanelKey = KeyCode.BackQuote; // ` / ~ 鍵
    [SerializeField] private KeyCode toggleRestPointKey = KeyCode.F6;
    [SerializeField] private KeyCode triggerButcherKey = KeyCode.F7;
    [SerializeField] private KeyCode triggerParryAndCounterKey = KeyCode.F8;
    [SerializeField] private KeyCode exportCsvKey = KeyCode.F9;
    [SerializeField] private KeyCode resetCooldownsKey = KeyCode.F10;
    [SerializeField] private KeyCode forcePursuitOnCursorKey = KeyCode.F11;

    [Header("01 GM 測試開關（無敵 / 無限回復 / 顯示判定框）")]
    [SerializeField] private bool gmGodMode = false;
    [SerializeField] private bool gmInfiniteHeal = false;
    [SerializeField] private bool gmShowHitboxes = false;

    [Header("06 GM 測試開關（略過休息點與解鎖限制）")]
    [SerializeField] private bool gmBypassRestPointAndUnlock = false;

    [Header("測試木樁設定")]
    [SerializeField] private GMTargetDummy activeDummy;
    [SerializeField] private Vector3 dummySpawnOffset = new Vector3(4f, 0f, 0f);
    [SerializeField] private int maxInputLogLines = 25;

    [Header("CSV Log 設定（每場 Boss 戰一檔）")]
    [SerializeField] private string csvFileNamePrefix = "Tether_00_06_Log";

    private readonly List<string> csvRows = new List<string>();
    private readonly List<string> recentInputLogs = new List<string>();

    private bool showGmPanel = false;
    private float currentTimeScale = 1f;
    private float baseFixedDeltaTime = 0.02f;
    private Vector2 inputLogScrollPos = Vector2.zero;
    private Vector2 gmMainScrollPos = Vector2.zero;
    private Rect gmPanelRect = new Rect(20f, 20f, 490f, 760f);

    private bool isBossBattleActive = false;
    private string currentBossId = "FreeRoam";
    private float battleStartTime = 0f;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("06 清單解鎖 GM 操作")]
    [SerializeField] private InventoryData gmTargetInventory;
    [SerializeField] private RemembranceConfig gmParryRemembrance;

    private int gmSelectedSkillIndex = 0;
    private BossGmTargetPhase gmSelectedJumpPhase = BossGmTargetPhase.Auto;
    private string gmTimelineSummaryCache = "尚未查詢時間軸";
    private GUIStyle timelineLabelStyle;
#endif

    public bool IsGodModeEnabled =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmGodMode;
#else
        false;
#endif

    public bool IsInfiniteHealEnabled =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmInfiniteHeal;
#else
        false;
#endif

    public bool IsShowHitboxesEnabled =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmShowHitboxes;
#else
        false;
#endif

    public bool IsBypassRestPointAndUnlockEnabled =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        gmBypassRestPointAndUnlock;
#else
        false;
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        baseFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;

        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (partnerController == null) partnerController = FindAnyObjectByType<PartnerController>();
        if (switchManager == null) switchManager = FindAnyObjectByType<SwitchManager>();
        if (healthSystem == null) healthSystem = FindAnyObjectByType<HealthSystem>();
        if (activeDummy == null) activeDummy = FindAnyObjectByType<GMTargetDummy>();
        if (bossController == null) bossController = FindAnyObjectByType<BossController>();

        ResetBattleBuffer("FreeRoam", startNow: false);
        LogEvent("System", "Init", "DevToolsGMAndCsvLogger initialized (per-boss-battle CSV mode)");
#else
        gameObject.SetActive(false);
#endif
    }

    private void OnEnable()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted += HandleCombatInterrupted;
        }

        if (healthSystem != null)
        {
            healthSystem.OnHealChargesChanged += HandleHealChargesChangedForInfiniteHeal;
            healthSystem.OnHealthChanged += HandleHealthChangedForInfiniteHeal;
        }
#endif
    }

    private void OnDisable()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleCombatInterrupted;
        }

        if (healthSystem != null)
        {
            healthSystem.OnHealChargesChanged -= HandleHealChargesChangedForInfiniteHeal;
            healthSystem.OnHealthChanged -= HandleHealthChangedForInfiniteHeal;
        }
#endif
    }

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (gmGodMode && healthSystem != null && !healthSystem.IsDead && healthSystem.CurrentHealth < healthSystem.MaxHealth)
        {
            healthSystem.RequestHeal(new HealRequest(healthSystem.MaxHealth - healthSystem.CurrentHealth, "GM_GodMode", gameObject));
        }

        if (TetherInput.GetKeyDown(toggleGmPanelKey))
        {
            showGmPanel = !showGmPanel;
            if (showGmPanel)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            LogInput($"GM Panel -> {(showGmPanel ? "OPEN" : "CLOSE")}");
        }

        if (TetherInput.GetKeyDown(toggleRestPointKey) && playerController != null)
        {
            bool nextRest = !playerController.IsAtRestPoint;
            playerController.SetRestPointState(nextRest);
            LogEvent("GM", "ToggleRestPoint", $"IsAtRestPoint={nextRest}");
            LogInput($"Toggle RestPoint -> {nextRest}");
            Debug.Log($"<color=cyan>[GM] 切換休息點狀態：{nextRest}</color>");
        }

        if (TetherInput.GetKeyDown(triggerButcherKey) && partnerController != null)
        {
            bool ok = partnerController.TryTriggerButcherChunks();
            LogEvent("GM", "TriggerButcher", $"Triggered={ok}");
            LogInput($"Trigger Butcher -> {ok}");
        }

        if (TetherInput.GetKeyDown(triggerParryAndCounterKey) && partnerController != null)
        {
            partnerController.TriggerParry();
            partnerController.TriggerRebelCounterPursuit();
            LogEvent("GM", "TriggerParryAndCounter", "Parry + Rebel Counter triggered");
            LogInput("Trigger Parry + Counter");
        }

        if (TetherInput.GetKeyDown(exportCsvKey))
        {
            ExportCsvLog();
        }

        if (TetherInput.GetKeyDown(resetCooldownsKey))
        {
            GM_ResetAllCooldowns();
        }

        if (TetherInput.GetKeyDown(forcePursuitOnCursorKey))
        {
            GM_ForcePursuitOnCursorEnemy();
        }
#endif
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public void LogBossFormChanged(BossFormType fromForm, BossFormType toForm, bool isPhase2, float hp, float maxHp, float poise, float maxPoise, string reason = "")
    {
        string reasonPart = string.IsNullOrWhiteSpace(reason) ? string.Empty : $",Reason={reason}";
        LogEvent("06_Boss", "FormChanged", $"From={fromForm},To={toForm},IsPhase2={isPhase2},Hp={hp:F0}/{maxHp:F0},Poise={poise:F0}/{maxPoise:F0}{reasonPart}");
    }

    public void LogBossPhaseChanged(string fromPhase, string toPhase, float hp, float maxHp, string triggerReason)
    {
        LogEvent("06_Boss", "PhaseChanged", $"From={fromPhase},To={toPhase},Hp={hp:F0}/{maxHp:F0},Reason={triggerReason}");
    }

    public void LogBossTimelineAdvanced(
        string milestone,
        float elapsedSec,
        BossFormType evaluatedForm,
        bool isPhase2,
        string fromSkill = "",
        string toSkill = "",
        string skippedSkills = "")
    {
        string fromPart = string.IsNullOrWhiteSpace(fromSkill) ? string.Empty : $",FromSkill={fromSkill}";
        string toPart = string.IsNullOrWhiteSpace(toSkill) ? string.Empty : $",ToSkill={toSkill}";
        string skipPart = string.IsNullOrWhiteSpace(skippedSkills) ? string.Empty : $",SkippedSkills={skippedSkills}";
        LogEvent("06_Boss", "TimelineAdvanced", $"Milestone={milestone},ElapsedSec={elapsedSec:F2},Form={evaluatedForm},IsPhase2={isPhase2}{fromPart}{toPart}{skipPart}");
    }

    public void LogBossAngrySkill(string skillName, string phase, bool interruptedByBreakdown, string detail = "")
    {
        string extra = string.IsNullOrWhiteSpace(detail) ? string.Empty : $",{detail}";
        LogEvent("06_Boss", "AngrySkill", $"Skill={skillName},Phase={phase},InterruptedByBreakdown={interruptedByBreakdown}{extra}");
    }

    public void LogHybridMechanicResult(
        string mechanicName,
        string outcome,
        float value = 0f,
        string detail = "",
        bool? overchargeInterrupted = null,
        string firstBrokenDuckLane = "")
    {
        string extra = string.IsNullOrWhiteSpace(detail) ? string.Empty : $",{detail}";
        string overchargePart = overchargeInterrupted.HasValue ? $",OverchargeInterrupted={overchargeInterrupted.Value}" : string.Empty;
        string duckPart = string.IsNullOrWhiteSpace(firstBrokenDuckLane) ? string.Empty : $",FirstBrokenDuckLane={firstBrokenDuckLane}";
        LogEvent("06_Boss", "HybridMechanicResult", $"Mechanic={mechanicName},Result={outcome},Value={value:F2}{overchargePart}{duckPart}{extra}");
    }

    public void LogMinionDied(string minionName, string cause = "", string detail = "")
    {
        string causePart = string.IsNullOrWhiteSpace(cause) ? string.Empty : $",Cause={cause}";
        string extra = string.IsNullOrWhiteSpace(detail) ? string.Empty : $",{detail}";
        LogEvent("06_Boss", "MinionDied", $"Minion={minionName}{causePart}{extra}");
    }

    public void LogCorpseBagEnded(string bagId, string endReason, int remainingBags = -1, float damageDealt = 0f)
    {
        string remPart = remainingBags >= 0 ? $",RemainingBags={remainingBags}" : string.Empty;
        LogEvent("06_Boss", "CorpseBagEnded", $"BagId={bagId},Reason={endReason}{remPart},Damage={damageDealt:F1}");
    }

    public void LogDeathHook(string phaseOrAction, string targetName = "", bool hit = false, float damage = 0f, string detail = "")
    {
        string targetPart = string.IsNullOrWhiteSpace(targetName) ? string.Empty : $",Target={targetName}";
        string extra = string.IsNullOrWhiteSpace(detail) ? string.Empty : $",{detail}";
        LogEvent("06_Boss", "DeathHook", $"Action={phaseOrAction}{targetPart},Hit={hit},Damage={damage:F1}{extra}");
    }

    private BossController ResolveBossController()
    {
        if (bossController == null)
        {
            bossController = FindAnyObjectByType<BossController>();
        }
        return bossController;
    }

    public void GM_JumpToBossForm(BossFormType targetForm)
    {
        GM_JumpToBossForm(targetForm, BossGmTargetPhase.Auto);
    }

    public void GM_JumpToBossForm(BossFormType targetForm, BossGmTargetPhase targetPhase)
    {
        BossController boss = ResolveBossController();
        if (boss == null)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到 BossController，無法跳轉型態！</color>");
            return;
        }

        int? numericPhase = targetPhase switch
        {
            BossGmTargetPhase.Phase1 => 1,
            BossGmTargetPhase.Phase2 => 2,
            _ => null
        };

        boss.GM_JumpToForm(targetForm, numericPhase);
        LogEvent("06_Boss_GM", "JumpToForm", $"TargetPhase={targetPhase},TargetForm={targetForm},ActualPhase2={boss.IsPhase2},ActualForm={boss.CurrentForm}");
        LogInput($"Boss Phase/Form -> {targetPhase} / {targetForm} (Now P{(boss.IsPhase2 ? 2 : 1)}:{boss.CurrentForm})");
    }

    public void GM_SetBossPoise(float poiseValue)
    {
        BossController boss = ResolveBossController();
        if (boss == null)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到 BossController，無法設定韌性！</color>");
            return;
        }

        boss.GM_SetPoise(poiseValue);
        LogEvent("06_Boss_GM", "SetPoise", $"Poise={poiseValue:F1}");
        LogInput($"Boss Poise -> {poiseValue:F1}");
    }

    public void GM_SetBossHp(float hpValue)
    {
        BossController boss = ResolveBossController();
        if (boss == null)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到 BossController，無法設定血量！</color>");
            return;
        }

        boss.GM_SetHealth(hpValue);
        LogEvent("06_Boss_GM", "SetHp", $"Hp={hpValue:F1}");
        LogInput($"Boss HP -> {hpValue:F1}");
    }

    public void GM_TriggerM6Ended()
    {
        BossController boss = ResolveBossController();
        if (boss == null)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到 BossController，無法觸發 M6 結束！</color>");
            return;
        }

        boss.NotifyM6Ended();
        LogEvent("06_Boss_GM", "TriggerM6Ended", "M6Ended -> Angry");
        LogInput("Boss M6 Ended -> Angry");
    }

    public string GM_ShowBossTimeline()
    {
        BossController boss = ResolveBossController();
        if (boss == null)
        {
            gmTimelineSummaryCache = "找不到 BossController";
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到 BossController，無法顯示時間軸！</color>");
            return gmTimelineSummaryCache;
        }

        gmTimelineSummaryCache = boss.GM_GetTimelineSummary();
        LogEvent("06_Boss_GM", "ShowTimeline", gmTimelineSummaryCache);
        LogInput($"Timeline -> {gmTimelineSummaryCache}");
        Debug.Log($"<color=cyan>[06_Boss_GM][Timeline] {gmTimelineSummaryCache}</color>");
        return gmTimelineSummaryCache;
    }

    public void GM_CastBossSkill(string skillName)
    {
        if (string.IsNullOrWhiteSpace(skillName)) return;

        string trimmed = skillName.Trim();
        BossController boss = ResolveBossController();
        bool triggered = false;

        if (boss != null)
        {
            triggered = boss.GM_CastSkillByName(trimmed);
        }

        if (!triggered)
        {
            triggered = TryTriggerStandaloneMechanicOrMilestone(trimmed);
        }

        LogEvent("06_Boss_GM", "CastSkill", $"Skill={trimmed},Triggered={triggered}");
        LogInput($"Cast Skill -> {trimmed} ({(triggered ? "OK" : "NotFound")})");
        Debug.Log($"<color=magenta>[06_Boss_GM] 施放招式 {trimmed}：{(triggered ? "已觸發" : "未找到對應招式、MX 機制或時間軸節點")}</color>");
    }

    private bool TryTriggerStandaloneMechanicOrMilestone(string skillName)
    {
        switch (skillName.ToLowerInvariant())
        {
            case "mx_overcharge":
            case "overcharge":
                MX_Overcharge overcharge = FindAnyObjectByType<MX_Overcharge>();
                if (overcharge != null)
                {
                    overcharge.StartOverchargeSequence();
                    return true;
                }
                break;

            case "mx_duck":
            case "duck":
                MX_Duck duck = FindAnyObjectByType<MX_Duck>();
                if (duck != null)
                {
                    duck.StartDuckGame();
                    return true;
                }
                break;

            case "mx_duck2":
            case "duck2":
                MX_Duck2 duck2 = FindAnyObjectByType<MX_Duck2>();
                if (duck2 != null)
                {
                    duck2.StartDuck2();
                    return true;
                }
                break;

            case "mx_material":
            case "mx_becomematerial":
            case "becomematerial":
                MX_BecomeMaterial material = FindAnyObjectByType<MX_BecomeMaterial>();
                if (material != null)
                {
                    material.StartBecomeMaterial();
                    return true;
                }
                break;

            case "mx_wholesale":
            case "mx_wholesalecorpse":
            case "wholesalecorpse":
                MX_WholesaleCorpse wholesale = FindAnyObjectByType<MX_WholesaleCorpse>();
                if (wholesale != null)
                {
                    wholesale.StartWholesaleSettlement();
                    return true;
                }
                break;

            case "mx_workshop":
            case "workshop":
                BossController bossRef = ResolveBossController();
                if (bossRef != null)
                {
                    return bossRef.GM_CastSkillByName("MX_Workshop");
                }
                break;

            case "mx_disposal":
            case "mx_workshopcorpsedisposal":
            case "workshopcorpsedisposal":
            case "corpsedisposal":
                MX_WorkshopCorpseDisposal disposal = FindAnyObjectByType<MX_WorkshopCorpseDisposal>();
                if (disposal != null)
                {
                    disposal.StartCorpseDisposal();
                    return true;
                }
                break;
        }

        BossBerserkTimeline timeline = FindAnyObjectByType<BossBerserkTimeline>();
        if (timeline != null && Enum.TryParse<BossBerserkTimeline.BerserkMilestone>(skillName, true, out var milestone) && milestone != BossBerserkTimeline.BerserkMilestone.None)
        {
            if (!timeline.IsBerserkActive)
            {
                timeline.StartBerserkTimeline();
            }
            timeline.JumpToMilestone(milestone);
            return true;
        }

        return false;
    }

    public OC_Bag GM_SpawnCorpseBagAtCursor()
    {
        Vector2? cursorWorld = TryGetCursorWorld2D();
        if (!cursorWorld.HasValue)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到主相機 Camera.main，無法生成屍袋！</color>");
            return null;
        }

        Vector3 spawnPos = new Vector3(cursorWorld.Value.x, cursorWorld.Value.y, 0f);
        OC_Bag spawnedBag;

        if (gmCorpseBagPrefab != null)
        {
            spawnedBag = Instantiate(gmCorpseBagPrefab, spawnPos, Quaternion.identity);
            spawnedBag.name = $"{gmCorpseBagPrefab.name}_GM";
        }
        else
        {
            GameObject bagObj = new GameObject("GM_CorpseBag");
            bagObj.transform.position = spawnPos;

            SpriteRenderer sr = bagObj.AddComponent<SpriteRenderer>();
            sr.color = new Color(0.65f, 0.25f, 0.35f, 0.95f);
            bagObj.transform.localScale = new Vector3(0.9f, 0.9f, 1f);

            CircleCollider2D col = bagObj.AddComponent<CircleCollider2D>();
            col.radius = 0.5f;

            spawnedBag = bagObj.AddComponent<OC_Bag>();
        }

        LogEvent("06_Boss_GM", "SpawnCorpseBagAtCursor", $"Name={spawnedBag.name},Pos=({spawnPos.x:F2},{spawnPos.y:F2})");
        LogInput($"Spawn Bag @ ({spawnPos.x:F1},{spawnPos.y:F1})");
        Debug.Log($"<color=magenta>[06_Boss_GM] 已於游標 ({spawnPos.x:F2}, {spawnPos.y:F2}) 生成屍袋 {spawnedBag.name}</color>");
        return spawnedBag;
    }

    public MinionController GM_SpawnMinionAtCursor()
    {
        Vector2? cursorWorld = TryGetCursorWorld2D();
        if (!cursorWorld.HasValue)
        {
            Debug.LogWarning("<color=yellow>[06_Boss_GM] 找不到主相機 Camera.main，無法生成小怪！</color>");
            return null;
        }

        Vector3 spawnPos = new Vector3(cursorWorld.Value.x, cursorWorld.Value.y, 0f);
        MinionController spawnedMinion;

        if (gmMinionPrefab != null)
        {
            spawnedMinion = Instantiate(gmMinionPrefab, spawnPos, Quaternion.identity);
            spawnedMinion.name = $"{gmMinionPrefab.name}_GM";
        }
        else
        {
            GameObject minionObj = new GameObject("GM_Minion");
            minionObj.transform.position = spawnPos;

            SpriteRenderer sr = minionObj.AddComponent<SpriteRenderer>();
            sr.color = new Color(1f, 0.45f, 0.35f, 0.95f);
            minionObj.transform.localScale = new Vector3(0.9f, 1.2f, 1f);

            BoxCollider2D col = minionObj.AddComponent<BoxCollider2D>();
            col.size = new Vector2(0.8f, 1.1f);

            spawnedMinion = minionObj.AddComponent<MinionController>();
        }

        LogEvent("06_Boss_GM", "SpawnMinionAtCursor", $"Name={spawnedMinion.name},Pos=({spawnPos.x:F2},{spawnPos.y:F2})");
        LogInput($"Spawn Minion @ ({spawnPos.x:F1},{spawnPos.y:F1})");
        Debug.Log($"<color=magenta>[06_Boss_GM] 已於游標 ({spawnPos.x:F2}, {spawnPos.y:F2}) 生成小怪 {spawnedMinion.name}</color>");
        return spawnedMinion;
    }

    private static bool TryInvokeAnyMethod(object target, string[] methodNames, object[] args)
    {
        if (target == null || methodNames == null) return false;
        Type type = target.GetType();
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        for (int i = 0; i < methodNames.Length; i++)
        {
            MethodInfo method = type.GetMethod(methodNames[i], flags);
            if (method != null && method.GetParameters().Length == args.Length)
            {
                object result = method.Invoke(target, args);
                if (method.ReturnType == typeof(bool) && result is bool b)
                {
                    return b;
                }
                return true;
            }
        }
        return false;
    }

    private static string TryInvokeStringMethod(object target, string[] methodNames)
    {
        if (target == null || methodNames == null) return null;
        Type type = target.GetType();
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        for (int i = 0; i < methodNames.Length; i++)
        {
            MethodInfo method = type.GetMethod(methodNames[i], flags, null, Type.EmptyTypes, null);
            if (method != null && method.ReturnType == typeof(string))
            {
                return method.Invoke(target, null) as string;
            }
        }
        return null;
    }

    private static object TryGetMemberValue(object target, string[] memberNames)
    {
        if (target == null || memberNames == null) return null;
        Type type = target.GetType();
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        for (int i = 0; i < memberNames.Length; i++)
        {
            PropertyInfo prop = type.GetProperty(memberNames[i], flags);
            if (prop != null && prop.CanRead) return prop.GetValue(target);

            FieldInfo field = type.GetField(memberNames[i], flags);
            if (field != null) return field.GetValue(target);
        }
        return null;
    }

    private static bool TrySetMemberValue(object target, string[] memberNames, object value)
    {
        if (target == null || memberNames == null) return false;
        Type type = target.GetType();
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        for (int i = 0; i < memberNames.Length; i++)
        {
            PropertyInfo prop = type.GetProperty(memberNames[i], flags);
            if (prop != null && prop.CanWrite && prop.PropertyType.IsInstanceOfType(value))
            {
                prop.SetValue(target, value);
                return true;
            }

            FieldInfo field = type.GetField(memberNames[i], flags);
            if (field != null && field.FieldType.IsInstanceOfType(value))
            {
                field.SetValue(target, value);
                return true;
            }
        }
        return false;
    }

    private InventoryData ResolveTargetInventory()
    {
        if (gmTargetInventory != null) return gmTargetInventory;
        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        return playerController != null ? playerController.Inventory : null;
    }

    public void GM_SetBypassRestPointAndUnlock(bool enabled)
    {
        gmBypassRestPointAndUnlock = enabled;
        LogEvent("06_GM", "SetBypassRestPointAndUnlock", $"Enabled={gmBypassRestPointAndUnlock}");
        LogInput($"GM Bypass Rest/Unlock -> {(gmBypassRestPointAndUnlock ? "ON" : "OFF")}");
        Debug.Log($"<color=cyan>[06_GM] 休息點與解鎖限制 Bypass：{(gmBypassRestPointAndUnlock ? "已啟用" : "已關閉")}</color>");
    }

    public void GM_ResetRecallEffectCooldown()
    {
        if (partnerController == null) partnerController = FindAnyObjectByType<PartnerController>();
        partnerController?.ResetRecallEffectCooldown();
        LogEvent("06_GM", "ResetRecallEffectCooldown", "Partner recall effect cooldown reset");
        LogInput("GM Reset Recall Effect Cooldown");
        Debug.Log("<color=cyan>[06_GM] 收回效果冷卻已重設！</color>");
    }

    public void GM_UnlockParryRemembrance()
    {
        InventoryData inv = ResolveTargetInventory();
        if (inv == null)
        {
            Debug.LogWarning("<color=yellow>[06_GM] 找不到 InventoryData，無法解鎖 NM_Parry！</color>");
            return;
        }

        inv.UnlockRemembrance("NM_Parry");
        LogEvent("06_GM", "UnlockParryRemembrance", "Unlocked=NM_Parry");
        LogInput("GM Unlock -> NM_Parry");
    }

    public void GM_UnlockAllTestItems()
    {
        InventoryData inv = ResolveTargetInventory();
        if (inv == null)
        {
            Debug.LogWarning("<color=yellow>[06_GM] 找不到 InventoryData，無法解鎖測試清單！</color>");
            return;
        }

        inv.UnlockAllTestItems();
        LogEvent("06_GM", "UnlockAllTestItems", "Unlocked all test items & abilities");
        LogInput("GM Unlock -> All Test Items");
    }

    public void GM_ResetInventoryToDefault()
    {
        InventoryData inv = ResolveTargetInventory();
        if (inv == null)
        {
            Debug.LogWarning("<color=yellow>[06_GM] 找不到 InventoryData，無法重置預設清單！</color>");
            return;
        }

        inv.ResetToDefault();
        LogEvent("06_GM", "ResetInventoryToDefault", "Inventory reset to default");
        LogInput("GM Reset -> Default Inventory");
    }

    [ContextMenu("GM：強制裝備 NM_Parry 追憶")]
    public void GM_EquipParryRemembrance()
    {
        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        if (playerController == null || gmParryRemembrance == null)
        {
            Debug.LogWarning("<color=yellow>[06_GM] 請先指定 PlayerController 與 gmParryRemembrance！</color>");
            return;
        }

        playerController.GmEquipRemembrance(gmParryRemembrance);
        LogEvent("06_GM", "EquipParryRemembrance", $"Remembrance={gmParryRemembrance.name}");
        LogInput($"GM Equip Remembrance -> {gmParryRemembrance.name}");
    }

    private void HandleCombatInterrupted(InterruptCause cause)
    {
        LogInput($"Interrupt -> {cause}");
        LogEvent("03_Combat", "ComboInterrupted", $"Cause={cause},ComboCount={playerShooting?.ComboCount ?? 0}");
    }

    private void HandleHealChargesChangedForInfiniteHeal(int current, int max)
    {
        if (!gmInfiniteHeal || healthSystem == null) return;
        if (current < max)
        {
            healthSystem.ResetAtRestPoint();
        }
    }

    private void HandleHealthChangedForInfiniteHeal(float current, float max)
    {
        if (!gmInfiniteHeal || healthSystem == null || healthSystem.IsDead) return;
        if (current < max)
        {
            healthSystem.RequestHeal(new HealRequest(max - current, "GM_InfiniteHeal", gameObject));
        }
    }

    public void GM_ShowDestructibleSources()
    {
        DestructibleProp[] props = FindObjectsByType<DestructibleProp>();
        if (props == null || props.Length == 0)
        {
            const string emptyMsg = "場景中目前沒有任何 DestructibleProp";
            LogEvent("05_GM", "ShowDestructibleSources", "Count=0");
            LogInput($"Destructible Sources -> {emptyMsg}");
            Debug.Log($"<color=yellow>[05_GM][DestructibleSources] {emptyMsg}</color>");
            return;
        }

        Vector2? cursorWorld = TryGetCursorWorld2D();
        StringBuilder summaryBuilder = new StringBuilder();
        StringBuilder csvDetailBuilder = new StringBuilder($"Count={props.Length}");

        int nearCount = 0;
        for (int i = 0; i < props.Length; i++)
        {
            DestructibleProp prop = props[i];
            if (prop == null || !prop.gameObject.activeInHierarchy) continue;

            string status = prop.IsBroken ? "Broken" : "Alive";
            string entry = $"{prop.name}[{status}|Block={prop.BlockNonDestructiveContact}]:{prop.AllowedSources}";

            if (summaryBuilder.Length > 0) summaryBuilder.Append(" ; ");
            summaryBuilder.Append(entry);

            csvDetailBuilder.Append($"|Prop{i}={prop.name}({status},Block={prop.BlockNonDestructiveContact},Sources={prop.AllowedSources})");

            if (cursorWorld.HasValue && Vector2.Distance(cursorWorld.Value, prop.transform.position) <= cursorInspectRadius)
            {
                nearCount++;
                Debug.Log($"<color=cyan>[05_GM][DestructibleSources][游標附近] {prop.name}｜允許來源：{prop.AllowedSources}｜阻擋：{prop.BlockNonDestructiveContact}｜狀態：{status}</color>");
            }
        }

        if (nearCount == 0)
        {
            for (int i = 0; i < props.Length; i++)
            {
                DestructibleProp prop = props[i];
                if (prop == null || !prop.gameObject.activeInHierarchy) continue;
                string status = prop.IsBroken ? "Broken" : "Alive";
                Debug.Log($"<color=cyan>[05_GM][DestructibleSources] {prop.name}｜允許來源：{prop.AllowedSources}｜阻擋：{prop.BlockNonDestructiveContact}｜狀態：{status}</color>");
            }
        }

        string summaryText = summaryBuilder.ToString();
        LogEvent("05_GM", "ShowDestructibleSources", csvDetailBuilder.ToString());
        LogInput($"Destructible Sources ({props.Length}) -> {summaryText}");
    }

    public DestructibleProp GM_SpawnDestructiblePropAtCursor()
    {
        Vector2? cursorWorld = TryGetCursorWorld2D();
        if (!cursorWorld.HasValue)
        {
            Debug.LogWarning("<color=yellow>[05_GM] 找不到主相機 Camera.main，無法在游標位置生成機制物件！</color>");
            return null;
        }

        Vector3 spawnPos = new Vector3(cursorWorld.Value.x, cursorWorld.Value.y, 0f);
        DestructibleProp spawnedProp;

        if (destructiblePropPrefab != null)
        {
            spawnedProp = Instantiate(destructiblePropPrefab, spawnPos, Quaternion.identity);
            spawnedProp.name = $"{destructiblePropPrefab.name}_Cursor";
        }
        else
        {
            GameObject propObj = new GameObject("GM_CursorDestructibleProp");
            propObj.transform.position = spawnPos;

            SpriteRenderer sr = propObj.AddComponent<SpriteRenderer>();
            sr.color = new Color(0.85f, 0.35f, 0.95f, 0.9f);
            propObj.transform.localScale = new Vector3(1f, 1f, 1f);

            BoxCollider2D col = propObj.AddComponent<BoxCollider2D>();
            col.isTrigger = false;

            spawnedProp = propObj.AddComponent<DestructibleProp>();
        }

        string detail = $"Name={spawnedProp.name},Pos=({spawnPos.x:F2},{spawnPos.y:F2}),AllowedSources={spawnedProp.AllowedSources},BlockNonDestructive={spawnedProp.BlockNonDestructiveContact}";
        LogEvent("05_GM", "SpawnDestructiblePropAtCursor", detail);
        LogInput($"Spawn Prop @ ({spawnPos.x:F1},{spawnPos.y:F1}) -> {spawnedProp.AllowedSources}");
        Debug.Log($"<color=magenta>[05_GM][SpawnProp] 已於游標 ({spawnPos.x:F2}, {spawnPos.y:F2}) 生成 {spawnedProp.name}｜允許來源：{spawnedProp.AllowedSources}</color>");

        return spawnedProp;
    }

    private Vector2? TryGetCursorWorld2D()
    {
        Camera cam = Camera.main;
        if (cam == null) return null;

        Vector3 mouseScreen = TetherInput.mousePosition;
        Vector3 worldPos3 = cam.ScreenToWorldPoint(mouseScreen);
        return new Vector2(worldPos3.x, worldPos3.y);
    }

    public string GetNoraAISummary()
    {
        if (partnerController == null)
        {
            partnerController = FindAnyObjectByType<PartnerController>();
        }
        if (partnerController == null)
        {
            return "目標：未知（無 PartnerController） | 狀態：未知 | 無法到達計時：0.00s";
        }
        return partnerController.GetAISummary();
    }

    public void GM_PrintNoraAI()
    {
        string summary = GetNoraAISummary();
        LogEvent("04_GM", "ShowNoraAI", summary);
        LogInput($"Nora AI -> {summary}");
        Debug.Log($"<color=cyan>[04_GM][NoraAI] {summary}</color>");
    }

    public bool GM_ForcePursuitOnCursorEnemy()
    {
        if (partnerController == null)
        {
            partnerController = FindAnyObjectByType<PartnerController>();
        }
        if (partnerController == null)
        {
            Debug.LogWarning("<color=yellow>[04_GM] 找不到 PartnerController，無法強制觸發追擊！</color>");
            return false;
        }

        Vector2? cursorOpt = TryGetCursorWorld2D();
        if (!cursorOpt.HasValue)
        {
            Debug.LogWarning("<color=yellow>[04_GM] 找不到主相機 Camera.main，無法取得游標世界座標！</color>");
            return false;
        }
        Vector2 cursorWorldPos = cursorOpt.Value;

        GameObject foundEnemy = FindEnemyOrBossAtCursor(cursorWorldPos);
        if (foundEnemy == null)
        {
            string missDetail = $"CursorPos=({cursorWorldPos.x:F2},{cursorWorldPos.y:F2}),Result=NoEnemyFound";
            LogEvent("04_GM", "ForcePursuitCursor", missDetail);
            LogInput($"Force Pursuit Cursor -> None at ({cursorWorldPos.x:F1},{cursorWorldPos.y:F1})");
            Debug.Log($"<color=yellow>[04_GM][ForcePursuitCursor] 游標位置 ({cursorWorldPos.x:F2}, {cursorWorldPos.y:F2}) 下未偵測到敵人/Boss</color>");
            return false;
        }

        partnerController.TriggerCoopAttack(foundEnemy, PursuitTriggerSource.PursuitBullet);
        string hitDetail = $"Target={foundEnemy.name},CursorPos=({cursorWorldPos.x:F2},{cursorWorldPos.y:F2}),Source={PursuitTriggerSource.PursuitBullet}";
        LogEvent("04_GM", "ForcePursuitCursor", hitDetail);
        LogInput($"Force Pursuit -> {foundEnemy.name}");
        Debug.Log($"<color=magenta>[04_GM][ForcePursuitCursor] {hitDetail}</color>");
        return true;
    }

    private GameObject FindEnemyOrBossAtCursor(Vector2 cursorWorldPos)
    {
        Collider2D[] pointHits = Physics2D.OverlapPointAll(cursorWorldPos);
        for (int i = 0; i < pointHits.Length; i++)
        {
            GameObject candidate = ResolveEnemyOrBossRoot(pointHits[i]);
            if (candidate != null)
            {
                return candidate;
            }
        }

        Collider2D[] nearbyHits = Physics2D.OverlapCircleAll(cursorWorldPos, 0.35f);
        float bestDist = float.MaxValue;
        GameObject bestCandidate = null;
        for (int i = 0; i < nearbyHits.Length; i++)
        {
            GameObject candidate = ResolveEnemyOrBossRoot(nearbyHits[i]);
            if (candidate != null)
            {
                float d = Vector2.Distance(cursorWorldPos, nearbyHits[i].ClosestPoint(cursorWorldPos));
                if (d < bestDist)
                {
                    bestDist = d;
                    bestCandidate = candidate;
                }
            }
        }

        return bestCandidate;
    }

    private GameObject ResolveEnemyOrBossRoot(Collider2D col)
    {
        if (col == null) return null;
        GameObject obj = col.gameObject;
        if (!obj.activeInHierarchy) return null;
        if (obj.CompareTag("Player") || obj.CompareTag("Partner")) return null;

        var boss = obj.GetComponentInParent<Tether.Boss.BossController>();
        if (boss != null)
        {
            return boss.gameObject;
        }

        if (obj.CompareTag("Enemy") || obj.CompareTag("Boss"))
        {
            return col.attachedRigidbody != null ? col.attachedRigidbody.gameObject : obj;
        }

        var hp = obj.GetComponentInParent<HealthSystem>();
        if (hp != null && !hp.CompareTag("Player"))
        {
            return hp.gameObject;
        }

        return null;
    }

    public void GM_EquipFunctionalBullet(FunctionalBulletType type)
    {
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (playerShooting == null) return;
        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();

        bool isAtRestPoint = gmBypassRestPointAndUnlock || (playerController != null && playerController.IsAtRestPoint);
        bool switched = playerShooting.SetFunctionalBulletType(type, isAtRestPoint);
        if (switched)
        {
            LogEvent("GM", "EquipFunctionalBullet", $"Type={type}");
            LogInput($"GM Equip FuncBullet -> {type}");
            Debug.Log($"<color=cyan>[GM] 已裝備功能彈：{type}</color>");
        }
        else
        {
            LogInput($"GM Blocked FuncBullet -> {type} (Not at RestPoint)");
            Debug.LogWarning($"<color=yellow>[GM] 非休息點狀態，功能彈 {type} 切換已被阻擋</color>");
        }
    }

    public void GM_EquipFormationEffect(FormationEffectType effectType)
    {
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (playerShooting == null) return;
        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();

        bool isAtRestPoint = gmBypassRestPointAndUnlock || (playerController != null && playerController.IsAtRestPoint);
        bool switched = playerShooting.SetFormationEffectType(effectType, isAtRestPoint);
        if (switched)
        {
            LogEvent("GM", "EquipFormationEffect", $"Effect={effectType}");
            LogInput($"GM Equip Formation -> {effectType}");
            Debug.Log($"<color=cyan>[GM] 已裝備陣勢彈效果：{effectType}</color>");
        }
        else
        {
            LogInput($"GM Blocked Formation -> {effectType} (Not at RestPoint)");
            Debug.LogWarning($"<color=yellow>[GM] 非休息點狀態，陣勢彈效果 {effectType} 切換已被阻擋</color>");
        }
    }

    public string GetCurrentModeSummary()
    {
        if (switchManager == null)
        {
            switchManager = FindAnyObjectByType<SwitchManager>();
        }
        if (switchManager == null) return "未知（無 SwitchManager）";

        string modeLabel = switchManager.currentState == GameControlState.Deployed
            ? "放出 / 攻擊模式 (Deployed)"
            : "收回 / 防禦模式 (Recalled)";
        string cdText = switchManager.IsSwitchOnCooldown
            ? $"冷卻中 ({switchManager.SwitchCooldownRemaining:F1}s)"
            : "可切換";
        return $"{modeLabel} | 切換冷卻：{cdText}";
    }

    public void GM_PrintCurrentMode()
    {
        string summary = GetCurrentModeSummary();
        LogEvent("GM", "ShowCurrentMode", summary);
        LogInput($"Mode -> {summary}");
        Debug.Log($"<color=cyan>[GM] 目前模式：{summary}</color>");
    }

    public void GM_ResetSwitchCooldown()
    {
        if (switchManager == null)
        {
            switchManager = FindAnyObjectByType<SwitchManager>();
        }
        switchManager?.ResetSwitchCooldown();
        LogEvent("GM", "ResetSwitchCooldown", "Switch_E cooldown reset to 0");
        LogInput("GM Reset Switch Cooldown");
        Debug.Log("<color=cyan>[GM] 切換冷卻已歸零！</color>");
    }

    public void GM_SetGodMode(bool enabled)
    {
        gmGodMode = enabled;
        if (gmGodMode && healthSystem != null && !healthSystem.IsDead && healthSystem.CurrentHealth < healthSystem.MaxHealth)
        {
            healthSystem.RequestHeal(new HealRequest(healthSystem.MaxHealth - healthSystem.CurrentHealth, "GM_GodMode", gameObject));
        }
        LogEvent("GM", "SetGodMode", $"Enabled={gmGodMode}");
        LogInput($"GM GodMode -> {(gmGodMode ? "ON" : "OFF")}");
    }

    public void GM_SetInfiniteHeal(bool enabled)
    {
        gmInfiniteHeal = enabled;
        if (gmInfiniteHeal)
        {
            GM_RefillHealthAndCharges();
        }
        LogEvent("GM", "SetInfiniteHeal", $"Enabled={gmInfiniteHeal}");
        LogInput($"GM InfiniteHeal -> {(gmInfiniteHeal ? "ON" : "OFF")}");
    }

    public void GM_RefillHealthAndCharges()
    {
        if (healthSystem != null)
        {
            healthSystem.ResetAtRestPoint();
        }
        LogEvent("GM", "RefillHealthAndCharges", "Refilled HP and heal charges");
        LogInput("GM Refill HP & Charges");
    }

    public void GM_SetShowHitboxes(bool enabled)
    {
        gmShowHitboxes = enabled;
        LogEvent("GM", "SetShowHitboxes", $"Enabled={gmShowHitboxes}");
        LogInput($"GM Hitboxes -> {(gmShowHitboxes ? "ON" : "OFF")}");
    }

    public void GM_ResetAllCooldowns()
    {
        if (CooldownManager.Instance != null)
        {
            CooldownManager.Instance.ResetAllCooldowns();
        }
        if (partnerController == null)
        {
            partnerController = FindAnyObjectByType<PartnerController>();
        }
        partnerController?.ResetRecallEffectCooldown();
        if (playerShooting != null)
        {
            playerShooting.ResetCombo();
        }
        LogEvent("GM", "ResetAllCooldowns", "All cooldowns cleared");
        LogInput("GM Reset All Cooldowns");
        Debug.Log("<color=cyan>[GM] 所有冷卻已歸零！</color>");
    }

    public void BeginBossBattle(string bossId)
    {
        if (isBossBattleActive)
        {
            EndBossBattle("SupersededByNewBattle", autoExport: true);
        }

        currentBossId = SanitizeFileNamePart(string.IsNullOrWhiteSpace(bossId) ? "UnknownBoss" : bossId);
        battleStartTime = Time.time;
        isBossBattleActive = true;

        csvRows.Clear();
        csvRows.Add("BattleElapsedSec,Category,EventName,Detail");
        LogInput($"Boss Battle Start -> {currentBossId}");
    }

    public string EndBossBattle(string reason, bool autoExport = true)
    {
        if (!isBossBattleActive) return string.Empty;

        LogEvent("06_Boss", "BossBattleEnd", $"BossId={currentBossId},Reason={reason}");
        string exportedPath = autoExport ? ExportCsvLog() : string.Empty;

        isBossBattleActive = false;
        LogInput($"Boss Battle End ({currentBossId}) -> {reason}");
        return exportedPath;
    }

    private void ResetBattleBuffer(string bossId, bool startNow)
    {
        currentBossId = SanitizeFileNamePart(string.IsNullOrWhiteSpace(bossId) ? "FreeRoam" : bossId);
        battleStartTime = Time.time;
        isBossBattleActive = startNow;

        csvRows.Clear();
        csvRows.Add("BattleElapsedSec,Category,EventName,Detail");
    }

    public void SetTimeScale(float scale)
    {
        currentTimeScale = Mathf.Clamp(scale, 0.05f, 4f);
        Time.timeScale = currentTimeScale;
        Time.fixedDeltaTime = baseFixedDeltaTime * currentTimeScale;
        LogEvent("GM", "SetTimeScale", $"Scale={currentTimeScale}");
        LogInput($"TimeScale -> {currentTimeScale:0.##}x");
    }

    public void SpawnOrResetDummy()
    {
        if (activeDummy == null)
        {
            Vector3 spawnPos = playerController != null
                ? playerController.transform.position + dummySpawnOffset
                : Vector3.zero;

            GameObject dummyObj = new GameObject("GM_TargetDummy");
            dummyObj.transform.position = spawnPos;

            SpriteRenderer sr = dummyObj.AddComponent<SpriteRenderer>();
            sr.color = new Color(1f, 0.65f, 0.2f, 0.9f);
            dummyObj.transform.localScale = new Vector3(0.8f, 1.8f, 1f);

            BoxCollider2D col = dummyObj.AddComponent<BoxCollider2D>();
            col.isTrigger = false;

            activeDummy = dummyObj.AddComponent<GMTargetDummy>();
            LogEvent("GM", "SpawnDummy", $"Pos={spawnPos}");
            LogInput("Spawn Target Dummy");
        }
        else
        {
            if (playerController != null)
            {
                activeDummy.transform.position = playerController.transform.position + dummySpawnOffset;
            }
            activeDummy.ResetStats();
            LogEvent("GM", "ResetDummy", "Stats reset & repositioned");
            LogInput("Reset Target Dummy");
        }
    }

    public void LogInput(string message)
    {
        float elapsed = isBossBattleActive ? Mathf.Max(0f, Time.time - battleStartTime) : Time.time;
        string entry = $"[{elapsed:F3}s] {message}";
        recentInputLogs.Add(entry);
        if (recentInputLogs.Count > maxInputLogLines)
        {
            recentInputLogs.RemoveAt(0);
        }
        inputLogScrollPos.y = float.MaxValue;
    }

    public void LogEvent(string category, string eventName, string detail)
    {
        float elapsed = isBossBattleActive ? Mathf.Max(0f, Time.time - battleStartTime) : 0f;
        string elapsedStr = elapsed.ToString("F3");
        string safeDetail = (detail ?? string.Empty).Replace(",", ";").Replace("\n", " ").Replace("\r", " ");
        csvRows.Add($"{elapsedStr},{EscapeCsv(category)},{EscapeCsv(eventName)},{EscapeCsv(safeDetail)}");
    }

    public string ExportCsvLog()
    {
        string folder = Application.persistentDataPath;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string safeBossId = SanitizeFileNamePart(currentBossId);
        string fullPath = Path.Combine(folder, $"{csvFileNamePrefix}_{safeBossId}_{stamp}.csv");

        File.WriteAllLines(fullPath, csvRows, Encoding.UTF8);
        LogInput($"Exported CSV -> {csvFileNamePrefix}_{safeBossId}_{stamp}.csv");
        Debug.Log($"<color=green>[CSV Log] 已匯出本場 Boss 戰記錄至：{fullPath}</color>");
        return fullPath;
    }

    private void OnGUI()
    {
        if (gmShowHitboxes)
        {
            DrawRuntimeHitboxOverlays();
        }

        if (!showGmPanel) return;
        gmPanelRect = GUI.Window(9527, gmPanelRect, DrawGmWindow, $"GM 測試面板 (` / ~ 開關) | Boss:{currentBossId}");
    }

    private void DrawRuntimeHitboxOverlays()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Color prevColor = GUI.color;
        GUI.color = new Color(0.2f, 1f, 0.4f, 0.9f);

        if (playerController != null)
        {
            DrawWorldCircleOnScreen(cam, playerController.transform.position, 0.75f, "DashHit");
            Collider2D pCol = playerController.GetComponent<Collider2D>();
            if (pCol != null)
            {
                DrawWorldBoundsOnScreen(cam, pCol.bounds, "Player");
            }
        }

        if (activeDummy != null)
        {
            Collider2D dCol = activeDummy.GetComponent<Collider2D>();
            if (dCol != null)
            {
                GUI.color = new Color(1f, 0.45f, 0.2f, 0.9f);
                DrawWorldBoundsOnScreen(cam, dCol.bounds, "Dummy");
            }
        }

        Bullet[] bullets = FindObjectsByType<Bullet>();
        for (int i = 0; i < bullets.Length; i++)
        {
            Bullet b = bullets[i];
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            float baseR = b.GetEffectiveBaseRadius();
            GUI.color = Color.red;
            DrawWorldCircleOnScreen(cam, b.transform.position, baseR * 1.5f, "BulletEnemy1.5x");
            GUI.color = Color.cyan;
            DrawWorldCircleOnScreen(cam, b.transform.position, baseR * 0.5f, "BulletTerrain0.5x");
        }

        FormationArea[] formations = FindObjectsByType<FormationArea>();
        for (int i = 0; i < formations.Length; i++)
        {
            FormationArea f = formations[i];
            if (f == null || !f.gameObject.activeInHierarchy) continue;
            GUI.color = Color.magenta;
            DrawWorldCircleOnScreen(cam, f.GetEvaluationCenter(), f.Radius, $"Formation({f.EffectType})");
        }

        GUI.color = prevColor;
    }

    private void DrawWorldBoundsOnScreen(Camera cam, Bounds bounds, string label)
    {
        Vector3 minScreen = cam.WorldToScreenPoint(bounds.min);
        Vector3 maxScreen = cam.WorldToScreenPoint(bounds.max);
        if (minScreen.z < 0f && maxScreen.z < 0f) return;

        float x = Mathf.Min(minScreen.x, maxScreen.x);
        float y = Screen.height - Mathf.Max(minScreen.y, maxScreen.y);
        float w = Mathf.Abs(maxScreen.x - minScreen.x);
        float h = Mathf.Abs(maxScreen.y - minScreen.y);

        GUI.Box(new Rect(x, y, w, h), GUIContent.none);
        GUI.Label(new Rect(x + 2f, y - 18f, 120f, 18f), label);
    }

    private void DrawWorldCircleOnScreen(Camera cam, Vector3 worldCenter, float radius, string label)
    {
        Vector3 centerScreen = cam.WorldToScreenPoint(worldCenter);
        Vector3 edgeScreen = cam.WorldToScreenPoint(worldCenter + Vector3.right * radius);
        if (centerScreen.z < 0f) return;

        float r = Mathf.Abs(edgeScreen.x - centerScreen.x);
        float y = Screen.height - centerScreen.y;
        GUI.Box(new Rect(centerScreen.x - r, y - r, r * 2f, r * 2f), GUIContent.none);
        GUI.Label(new Rect(centerScreen.x - r, y - r - 18f, 160f, 18f), $"{label} r={radius:F1}");
    }

    private void OnDrawGizmos()
    {
        if (!gmShowHitboxes) return;

        if (playerController != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(playerController.transform.position, 0.75f);
        }

        if (activeDummy != null)
        {
            Collider2D col = activeDummy.GetComponent<Collider2D>();
            if (col != null)
            {
                Gizmos.color = new Color(1f, 0.45f, 0.2f, 0.9f);
                Gizmos.DrawWireCube(col.bounds.center, col.bounds.size);
            }
        }

        Bullet[] bullets = FindObjectsByType<Bullet>();
        for (int i = 0; i < bullets.Length; i++)
        {
            Bullet b = bullets[i];
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            float baseR = b.GetEffectiveBaseRadius();
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(b.transform.position, baseR * 1.5f);
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(b.transform.position, baseR * 0.5f);
        }
    }

    private void DrawGmWindow(int windowId)
    {
        if (timelineLabelStyle == null)
        {
            timelineLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
        }

        gmMainScrollPos = GUILayout.BeginScrollView(gmMainScrollPos);
        GUILayout.BeginVertical();

        // 06 Boss 專用 GM 指令
        GUILayout.Label("06 Boss 專用 GM 指令");
        GUILayout.BeginHorizontal();
        GUILayout.Label($"跳轉階段:{gmSelectedJumpPhase}", GUILayout.Width(115f));
        if (GUILayout.Button("Auto")) gmSelectedJumpPhase = BossGmTargetPhase.Auto;
        if (GUILayout.Button("P1")) gmSelectedJumpPhase = BossGmTargetPhase.Phase1;
        if (GUILayout.Button("P2")) gmSelectedJumpPhase = BossGmTargetPhase.Phase2;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("型態:Calm")) GM_JumpToBossForm(BossFormType.Calm, gmSelectedJumpPhase);
        if (GUILayout.Button("型態:Berserk")) GM_JumpToBossForm(BossFormType.Berserk, gmSelectedJumpPhase);
        if (GUILayout.Button("型態:Angry")) GM_JumpToBossForm(BossFormType.Angry, gmSelectedJumpPhase);
        if (GUILayout.Button("型態:Breakdown")) GM_JumpToBossForm(BossFormType.Breakdown, gmSelectedJumpPhase);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("設定韌性:", GUILayout.Width(65f));
        if (float.TryParse(GUILayout.TextField(gmTargetPoiseValue.ToString("0.#"), GUILayout.Width(60f)), out float parsedPoise))
        {
            gmTargetPoiseValue = parsedPoise;
        }
        if (GUILayout.Button("套用韌性")) GM_SetBossPoise(gmTargetPoiseValue);

        GUILayout.Label("血量:", GUILayout.Width(40f));
        if (float.TryParse(GUILayout.TextField(gmTargetHpValue.ToString("0.#"), GUILayout.Width(65f)), out float parsedHp))
        {
            gmTargetHpValue = parsedHp;
        }
        if (GUILayout.Button("套用血量")) GM_SetBossHp(gmTargetHpValue);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("顯示時間軸")) GM_ShowBossTimeline();
        if (GUILayout.Button("M6結束->憤怒")) GM_TriggerM6Ended();
        if (GUILayout.Button("游標生屍袋")) GM_SpawnCorpseBagAtCursor();
        if (GUILayout.Button("游標生小怪")) GM_SpawnMinionAtCursor();
        GUILayout.EndHorizontal();

        if (gmBossSkillNames != null && gmBossSkillNames.Length > 0)
        {
            gmSelectedSkillIndex = Mathf.Clamp(gmSelectedSkillIndex, 0, gmBossSkillNames.Length - 1);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(28f)))
            {
                gmSelectedSkillIndex = (gmSelectedSkillIndex - 1 + gmBossSkillNames.Length) % gmBossSkillNames.Length;
            }
            if (GUILayout.Button(">", GUILayout.Width(28f)))
            {
                gmSelectedSkillIndex = (gmSelectedSkillIndex + 1) % gmBossSkillNames.Length;
            }
            string currentSkill = gmBossSkillNames[gmSelectedSkillIndex];
            if (GUILayout.Button($"單獨施放招式：{currentSkill}"))
            {
                GM_CastBossSkill(currentSkill);
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.Label($"時間軸狀態：{gmTimelineSummaryCache}", timelineLabelStyle);

        GUILayout.Space(6f);

        // 02 模式與切換冷卻狀態顯示
        GUILayout.Label($"目前模式：{GetCurrentModeSummary()}");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("切換冷卻歸零"))
        {
            GM_ResetSwitchCooldown();
        }
        if (GUILayout.Button("顯示目前模式"))
        {
            GM_PrintCurrentMode();
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        GUILayout.Label("06 追憶與工具清單解鎖");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("解鎖 NM_Parry")) GM_UnlockParryRemembrance();
        if (GUILayout.Button("解鎖全部測試項")) GM_UnlockAllTestItems();
        if (GUILayout.Button("重置預設清單")) GM_ResetInventoryToDefault();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("重設收回冷卻")) GM_ResetRecallEffectCooldown();
        bool nextBypass = GUILayout.Toggle(gmBypassRestPointAndUnlock, "免休息/解鎖限制", "Button");
        if (nextBypass != gmBypassRestPointAndUnlock) GM_SetBypassRestPointAndUnlock(nextBypass);
        GUILayout.EndHorizontal();

        // 05 機制物件 GM 操作
        GUILayout.Label("05 機制物件測試");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("顯示可破壞來源"))
        {
            GM_ShowDestructibleSources();
        }
        if (GUILayout.Button("游標生成機制物件"))
        {
            GM_SpawnDestructiblePropAtCursor();
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 03 連段計數與目前彈藥狀態顯示
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (playerShooting != null)
        {
            GUILayout.Label($"連段計數：{playerShooting.ComboCount}  |  保留中：{playerShooting.IsComboActiveOrInRetention}  |  陣勢狀態：{playerShooting.CurrentFormationState}");
            GUILayout.Label($"目前功能彈：{playerShooting.ActiveFunctionalBullet}  |  目前陣勢效果：{playerShooting.SelectedFormationEffect}");
        }

        GUILayout.Space(6f);

        // 03 裝備任意彈藥（功能彈 / 陣勢彈效果）
        GUILayout.Label("03 裝備任意彈藥（功能彈）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Suppression")) GM_EquipFunctionalBullet(FunctionalBulletType.Suppression);
        if (GUILayout.Button("Mark")) GM_EquipFunctionalBullet(FunctionalBulletType.Mark);
        if (GUILayout.Button("Pursuit")) GM_EquipFunctionalBullet(FunctionalBulletType.Pursuit);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Homing")) GM_EquipFunctionalBullet(FunctionalBulletType.Homing);
        if (GUILayout.Button("Mourning")) GM_EquipFunctionalBullet(FunctionalBulletType.Mourning);
        if (GUILayout.Button("Explosive")) GM_EquipFunctionalBullet(FunctionalBulletType.Explosive);
        if (GUILayout.Button("None")) GM_EquipFunctionalBullet(FunctionalBulletType.None);
        GUILayout.EndHorizontal();

        GUILayout.Label("03 裝備任意彈藥（陣勢彈效果）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("FB_Normal (降解)")) GM_EquipFormationEffect(FormationEffectType.FB_Normal);
        if (GUILayout.Button("FB_Haste (增幅)")) GM_EquipFormationEffect(FormationEffectType.FB_Haste);
        if (GUILayout.Button("FB_Heal (醫療)")) GM_EquipFormationEffect(FormationEffectType.FB_Heal);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 01 戰鬥測試開關
        GUILayout.Label("01 戰鬥測試開關");
        GUILayout.BeginHorizontal();
        bool nextGod = GUILayout.Toggle(gmGodMode, "無敵", "Button");
        if (nextGod != gmGodMode) GM_SetGodMode(nextGod);

        bool nextInfHeal = GUILayout.Toggle(gmInfiniteHeal, "無限回復", "Button");
        if (nextInfHeal != gmInfiniteHeal) GM_SetInfiniteHeal(nextInfHeal);

        bool nextHitbox = GUILayout.Toggle(gmShowHitboxes, "顯示判定框", "Button");
        if (nextHitbox != gmShowHitboxes) GM_SetShowHitboxes(nextHitbox);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("冷卻歸零 (F10)"))
        {
            GM_ResetAllCooldowns();
        }
        if (GUILayout.Button("一鍵補滿血＆次數"))
        {
            GM_RefillHealthAndCharges();
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 時間倍率
        GUILayout.Label($"時間倍率（目前：{currentTimeScale:0.##}x）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("0.25x")) SetTimeScale(0.25f);
        if (GUILayout.Button("0.5x")) SetTimeScale(0.5f);
        if (GUILayout.Button("1x")) SetTimeScale(1f);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 測試木樁與 DPS
        GUILayout.Label("測試木樁與 10s DPS 統計");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(activeDummy == null ? "生成木樁" : "重設木樁"))
        {
            SpawnOrResetDummy();
        }
        if (activeDummy != null && GUILayout.Button("歸零傷害統計"))
        {
            activeDummy.ResetStats();
            GameUIManager.Instance?.ClearDpsStats();
            LogInput("Dummy & DPS Stats Cleared");
        }
        GUILayout.EndHorizontal();

        if (activeDummy != null)
        {
            GUILayout.Label($"累計傷害：{activeDummy.TotalDamage:F1}  |  命中：{activeDummy.HitCount}  |  木樁DPS：{activeDummy.CurrentDps:F1}");
        }

        if (GameUIManager.Instance != null)
        {
            GUILayout.Label($"10s DPS：{GameUIManager.Instance.Dps10Sec:F1}  |  10s 總傷：{GameUIManager.Instance.TotalDamage10Sec:F1}");
            GUILayout.Label($"來源佔比：{GameUIManager.Instance.GetDamageBreakdownSummary()}");
        }

        GUILayout.Space(6f);

        // 常用快捷操作與 CSV 匯出
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("切換休息點 (F6)") && playerController != null)
        {
            bool nextRest = !playerController.IsAtRestPoint;
            playerController.SetRestPointState(nextRest);
            LogEvent("GM", "ToggleRestPoint", $"IsAtRestPoint={nextRest}");
            LogInput($"Toggle RestPoint -> {nextRest}");
        }
        if (GUILayout.Button("匯出目前場次 CSV (F9)"))
        {
            ExportCsvLog();
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 輸入紀錄顯示
        GUILayout.Label($"輸入紀錄（最近 {recentInputLogs.Count}/{maxInputLogLines} 筆）");
        inputLogScrollPos = GUILayout.BeginScrollView(inputLogScrollPos, GUILayout.Height(150f));
        for (int i = 0; i < recentInputLogs.Count; i++)
        {
            GUILayout.Label(recentInputLogs[i]);
        }
        GUILayout.EndScrollView();

        GUILayout.EndVertical();
        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0f, 0f, gmPanelRect.width, 22f));
    }

    [ContextMenu("GM：套用測試配置（需在休息點）")]
    public void GM_TryEquipTestLoadout()
    {
        if (playerController == null || gmTestLoadout == null) return;
        bool ok = playerController.TryEquipLoadout(gmTestLoadout);
        LogEvent("GM", "TryEquipLoadout", $"Loadout={gmTestLoadout.name},Success={ok}");
    }

    [ContextMenu("GM：立即匯出 CSV Log")]
    public void GM_ExportCsvLog()
    {
        ExportCsvLog();
    }

    private string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Contains(",") || value.Contains("\""))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }

    private string SanitizeFileNamePart(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "UnknownBoss";
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            bool isInvalid = false;
            for (int j = 0; j < invalid.Length; j++)
            {
                if (c == invalid[j])
                {
                    isInvalid = true;
                    break;
                }
            }
            sb.Append(isInvalid ? '_' : c);
        }
        return sb.ToString().Trim();
    }
#else
    public DestructibleProp GM_SpawnDestructiblePropAtCursor() => null;
    public void GM_ShowDestructibleSources() { }
    public void GM_SetBypassRestPointAndUnlock(bool enabled) { }
    public void GM_ResetRecallEffectCooldown() { }
    public void GM_EquipFunctionalBullet(FunctionalBulletType type) { }
    public void GM_EquipFormationEffect(FormationEffectType effectType) { }
    public string GetCurrentModeSummary() => string.Empty;
    public void GM_PrintCurrentMode() { }
    public void GM_ResetSwitchCooldown() { }
    public void GM_SetGodMode(bool enabled) { }
    public void GM_SetInfiniteHeal(bool enabled) { }
    public void GM_RefillHealthAndCharges() { }
    public void GM_SetShowHitboxes(bool enabled) { }
    public void GM_ResetAllCooldowns() { }
    public void BeginBossBattle(string bossId) { }
    public string EndBossBattle(string reason, bool autoExport = true) => string.Empty;
    public void LogInput(string message) { }
    public void LogEvent(string category, string eventName, string detail) { }
    public string ExportCsvLog() => string.Empty;
    public void GM_JumpToBossForm(BossFormType targetForm) { }
    public void GM_JumpToBossForm(BossFormType targetForm, BossGmTargetPhase targetPhase) { }
    public void GM_SetBossPoise(float poiseValue) { }
    public void GM_SetBossHp(float hpValue) { }
    public void GM_TriggerM6Ended() { }
    public string GM_ShowBossTimeline() => string.Empty;
    public void GM_CastBossSkill(string skillName) { }
    public OC_Bag GM_SpawnCorpseBagAtCursor() => null;
    public MinionController GM_SpawnMinionAtCursor() => null;
    public void LogBossFormChanged(BossFormType fromForm, BossFormType toForm, bool isPhase2, float hp, float maxHp, float poise, float maxPoise, string reason = "") { }
    public void LogBossPhaseChanged(string fromPhase, string toPhase, float hp, float maxHp, string triggerReason) { }
    public void LogBossTimelineAdvanced(string milestone, float elapsedSec, BossFormType evaluatedForm, bool isPhase2, string fromSkill = "", string toSkill = "", string skippedSkills = "") { }
    public void LogBossAngrySkill(string skillName, string phase, bool interruptedByBreakdown, string detail = "") { }
    public void LogHybridMechanicResult(string mechanicName, string outcome, float value = 0f, string detail = "", bool? overchargeInterrupted = null, string firstBrokenDuckLane = "") { }
    public void LogMinionDied(string minionName, string cause = "", string detail = "") { }
    public void LogCorpseBagEnded(string bagId, string endReason, int remainingBags = -1, float damageDealt = 0f) { }
    public void LogDeathHook(string phaseOrAction, string targetName = "", bool hit = false, float damage = 0f, string detail = "") { }
#endif
}