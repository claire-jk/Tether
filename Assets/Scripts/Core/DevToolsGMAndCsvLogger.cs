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
    [SerializeField] private HealthSystem healthSystem;
    [SerializeField] private LoadoutConfig gmTestLoadout;

    [Header("GM 快捷鍵與面板設定（僅 Editor / Development Build 生效）")]
    [SerializeField] private KeyCode toggleGmPanelKey = KeyCode.BackQuote; // ` / ~ 鍵
    [SerializeField] private KeyCode toggleRestPointKey = KeyCode.F6;
    [SerializeField] private KeyCode triggerButcherKey = KeyCode.F7;
    [SerializeField] private KeyCode triggerParryAndCounterKey = KeyCode.F8;
    [SerializeField] private KeyCode exportCsvKey = KeyCode.F9;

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
    private Rect gmPanelRect = new Rect(20f, 20f, 430f, 540f);

    // 單場 Boss 戰紀錄狀態
    private bool isBossBattleActive = false;
    private string currentBossId = "FreeRoam";
    private float battleStartTime = 0f;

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
    }

    private void OnDisable()
    {
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.OnActionInterrupted -= HandleCombatInterrupted;
        }
    }

    private void HandleCombatInterrupted(InterruptCause cause)
    {
        LogInput($"Interrupt -> {cause}");
    }

    private void Update()
    {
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
        if (!showGmPanel) return;
        gmPanelRect = GUI.Window(9527, gmPanelRect, DrawGmWindow, $"GM 測試面板 (` / ~ 開關) | Boss:{currentBossId}");
    }

    private void DrawGmWindow(int windowId)
    {
        GUILayout.BeginVertical();

        // 1. 時間倍率
        GUILayout.Label($"時間倍率（目前：{currentTimeScale:0.##}x）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("0.25x")) SetTimeScale(0.25f);
        if (GUILayout.Button("0.5x")) SetTimeScale(0.5f);
        if (GUILayout.Button("1x")) SetTimeScale(1f);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);

        // 2. 測試木樁與 DPS
        GUILayout.Label("測試木樁（傷害與 DPS）");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(activeDummy == null ? "生成木樁" : "重設木樁"))
        {
            SpawnOrResetDummy();
        }
        if (activeDummy != null && GUILayout.Button("歸零傷害統計"))
        {
            activeDummy.ResetStats();
            LogInput("Dummy Stats Cleared");
        }
        GUILayout.EndHorizontal();

        if (activeDummy != null)
        {
            GUILayout.Label($"累計傷害：{activeDummy.TotalDamage:F1}  |  命中次數：{activeDummy.HitCount}  |  DPS：{activeDummy.CurrentDps:F1}");
        }
        else
        {
            GUILayout.Label("尚未生成或綁定木樁");
        }

        GUILayout.Space(8f);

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

        GUILayout.Space(8f);

        // 4. 輸入紀錄顯示
        GUILayout.Label($"輸入紀錄（最近 {recentInputLogs.Count}/{maxInputLogLines} 筆）");
        inputLogScrollPos = GUILayout.BeginScrollView(inputLogScrollPos, GUILayout.Height(210f));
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

    public void BeginBossBattle(string bossId) { }
    public string EndBossBattle(string reason, bool autoExport = true) => string.Empty;
    public void LogInput(string message) { }
    public void LogEvent(string category, string eventName, string detail) { }
    public string ExportCsvLog() => string.Empty;
#endif
}