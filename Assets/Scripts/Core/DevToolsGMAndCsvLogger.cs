using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Tether.Player;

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

    [Header("GM 快捷鍵與面板設定（僅 Editor / Development Build 生效）")]
    [SerializeField] private KeyCode toggleGmPanelKey = KeyCode.BackQuote; // ` / ~ 鍵
    [SerializeField] private KeyCode toggleRestPointKey = KeyCode.F6;
    [SerializeField] private KeyCode triggerButcherKey = KeyCode.F7;
    [SerializeField] private KeyCode triggerParryAndCounterKey = KeyCode.F8;
    [SerializeField] private KeyCode exportCsvKey = KeyCode.F9;
    [SerializeField] private KeyCode resetCooldownsKey = KeyCode.F10;

    [Header("01 GM 測試開關（無敵 / 無限回復 / 顯示判定框）")]
    [SerializeField] private bool gmGodMode = false;
    [SerializeField] private bool gmInfiniteHeal = false;
    [SerializeField] private bool gmShowHitboxes = false;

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
    private Rect gmPanelRect = new Rect(20f, 20f, 460f, 680f);

    // 單場 Boss 戰紀錄狀態
    private bool isBossBattleActive = false;
    private string currentBossId = "FreeRoam";
    private float battleStartTime = 0f;

    public bool IsGodModeEnabled => gmGodMode;
    public bool IsInfiniteHealEnabled => gmInfiniteHeal;
    public bool IsShowHitboxesEnabled => gmShowHitboxes;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        baseFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;

        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (partnerController == null) partnerController = FindAnyObjectByType<PartnerController>();
        if (switchManager == null) switchManager = FindAnyObjectByType<SwitchManager>();
        if (healthSystem == null) healthSystem = FindAnyObjectByType<HealthSystem>();
        if (activeDummy == null) activeDummy = FindAnyObjectByType<GMTargetDummy>();

        ResetBattleBuffer("FreeRoam", startNow: false);
        LogEvent("System", "Init", "DevToolsGMAndCsvLogger initialized (per-boss-battle CSV mode)");
    }

    private void OnEnable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted += HandleCombatInterrupted;
        }

        if (healthSystem != null)
        {
            healthSystem.OnHealChargesChanged += HandleHealChargesChangedForInfiniteHeal;
            healthSystem.OnHealthChanged += HandleHealthChangedForInfiniteHeal;
        }
    }

    private void OnDisable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleCombatInterrupted;
        }

        if (healthSystem != null)
        {
            healthSystem.OnHealChargesChanged -= HandleHealChargesChangedForInfiniteHeal;
            healthSystem.OnHealthChanged -= HandleHealthChangedForInfiniteHeal;
        }
    }

    private void HandleCombatInterrupted(InterruptCause cause)
    {
        LogInput($"Interrupt -> {cause}");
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

    private void Update()
    {
        if (gmGodMode && healthSystem != null && !healthSystem.IsDead && healthSystem.CurrentHealth < healthSystem.MaxHealth)
        {
            healthSystem.RequestHeal(new HealRequest(healthSystem.MaxHealth - healthSystem.CurrentHealth, "GM_GodMode", gameObject));
        }

        if (Input.GetKeyDown(toggleGmPanelKey))
        {
            showGmPanel = !showGmPanel;
            if (showGmPanel)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            LogInput($"GM Panel -> {(showGmPanel ? "OPEN" : "CLOSE")}");
        }

        if (Input.GetKeyDown(toggleRestPointKey) && playerController != null)
        {
            bool nextRest = !playerController.IsAtRestPoint;
            playerController.SetRestPointState(nextRest);
            LogEvent("GM", "ToggleRestPoint", $"IsAtRestPoint={nextRest}");
            LogInput($"Toggle RestPoint -> {nextRest}");
            Debug.Log($"<color=cyan>[GM] 切換休息點狀態：{nextRest}</color>");
        }

        if (Input.GetKeyDown(triggerButcherKey) && partnerController != null)
        {
            bool ok = partnerController.TryTriggerButcherChunks();
            LogEvent("GM", "TriggerButcher", $"Triggered={ok}");
            LogInput($"Trigger Butcher -> {ok}");
        }

        if (Input.GetKeyDown(triggerParryAndCounterKey) && partnerController != null)
        {
            partnerController.TriggerParry();
            partnerController.TriggerRebelCounterPursuit();
            LogEvent("GM", "TriggerParryAndCounter", "Parry + Rebel Counter triggered");
            LogInput("Trigger Parry + Counter");
        }

        if (Input.GetKeyDown(exportCsvKey))
        {
            ExportCsvLog();
        }

        if (Input.GetKeyDown(resetCooldownsKey))
        {
            GM_ResetAllCooldowns();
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
        if (playerShooting != null)
        {
            playerShooting.ResetCombo();
        }
        LogEvent("GM", "ResetAllCooldowns", "All cooldowns cleared");
        LogInput("GM Reset All Cooldowns");
        Debug.Log("<color=cyan>[GM] 所有冷卻已歸零！</color>");
    }

    /// <summary>
    /// 開始一場新的 Boss 戰，建立獨立的 CSV 緩衝並以當下為起算 0.000s
    /// </summary>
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

    /// <summary>
    /// 結束目前 Boss 戰並自動匯出該場 CSV 檔案
    /// </summary>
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
        GUI.Label(new Rect(centerScreen.x - r, y - r - 18f, 120f, 18f), $"{label} r={radius:F1}");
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
    }

    private void DrawGmWindow(int windowId)
    {
        GUILayout.BeginVertical();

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

        // 0. 01 戰鬥測試開關（無敵 / 無限回復 / 顯示判定框 / 冷卻歸零）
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

        // 1. 時間倍率
        GUILayout.Label($"時間倍率（目前：{currentTimeScale:0.##}x）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("0.25x")) SetTimeScale(0.25f);
        if (GUILayout.Button("0.5x")) SetTimeScale(0.5f);
        if (GUILayout.Button("1x")) SetTimeScale(1f);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);

        // 2. 測試木樁與 DPS（10 秒視窗 + 來源佔比）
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

        // 3. 常用快捷操作與 CSV 匯出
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

        // 4. 輸入紀錄顯示
        GUILayout.Label($"輸入紀錄（最近 {recentInputLogs.Count}/{maxInputLogLines} 筆）");
        inputLogScrollPos = GUILayout.BeginScrollView(inputLogScrollPos, GUILayout.Height(165f));
        for (int i = 0; i < recentInputLogs.Count; i++)
        {
            GUILayout.Label(recentInputLogs[i]);
        }
        GUILayout.EndScrollView();

        GUILayout.EndVertical();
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
    private void Awake()
    {
        gameObject.SetActive(false);
    }

    public bool IsGodModeEnabled => false;
    public bool IsInfiniteHealEnabled => false;
    public bool IsShowHitboxesEnabled => false;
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
#endif
}