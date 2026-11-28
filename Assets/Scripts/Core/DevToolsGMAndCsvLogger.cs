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

    [Header("GM 快捷鍵設定（僅 Editor / Development Build 生效）")]
    [SerializeField] private KeyCode toggleRestPointKey = KeyCode.F6;
    [SerializeField] private KeyCode triggerButcherKey = KeyCode.F7;
    [SerializeField] private KeyCode triggerParryAndCounterKey = KeyCode.F8;
    [SerializeField] private KeyCode exportCsvKey = KeyCode.F9;

    [Header("CSV Log 設定")]
    [SerializeField] private string csvFileNamePrefix = "Tether_00_06_Log";

    private readonly List<string> csvRows = new List<string>();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        if (playerShooting == null) playerShooting = FindAnyObjectByType<PlayerShooting>();
        if (partnerController == null) partnerController = FindAnyObjectByType<PartnerController>();
        if (healthSystem == null) healthSystem = FindAnyObjectByType<HealthSystem>();

        csvRows.Clear();
        csvRows.Add("Timestamp,Category,EventName,Detail");
        LogEvent("System", "Init", "DevToolsGMAndCsvLogger initialized");
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleRestPointKey) && playerController != null)
        {
            bool nextRest = !playerController.IsAtRestPoint;
            playerController.SetRestPointState(nextRest);
            LogEvent("GM", "ToggleRestPoint", $"IsAtRestPoint={nextRest}");
            Debug.Log($"<color=cyan>[GM] 切換休息點狀態：{nextRest}</color>");
        }

        if (Input.GetKeyDown(triggerButcherKey) && partnerController != null)
        {
            bool ok = partnerController.TryTriggerButcherChunks();
            LogEvent("GM", "TriggerButcher", $"Triggered={ok}");
        }

        if (Input.GetKeyDown(triggerParryAndCounterKey) && partnerController != null)
        {
            partnerController.TriggerParry();
            partnerController.TriggerRebelCounterPursuit();
            LogEvent("GM", "TriggerParryAndCounter", "Parry + Rebel Counter triggered");
        }

        if (Input.GetKeyDown(exportCsvKey))
        {
            ExportCsvLog();
        }
    }

    public void LogEvent(string category, string eventName, string detail)
    {
        string timeStr = Time.time.ToString("F3");
        string safeDetail = (detail ?? string.Empty).Replace(",", ";").Replace("\n", " ").Replace("\r", " ");
        csvRows.Add($"{timeStr},{EscapeCsv(category)},{EscapeCsv(eventName)},{EscapeCsv(safeDetail)}");
    }

    public string ExportCsvLog()
    {
        string folder = Application.persistentDataPath;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string fullPath = Path.Combine(folder, $"{csvFileNamePrefix}_{stamp}.csv");

        File.WriteAllLines(fullPath, csvRows, Encoding.UTF8);
        Debug.Log($"<color=green>[CSV Log] 已匯出記錄至：{fullPath}</color>");
        return fullPath;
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
#else
    private void Awake()
    {
        gameObject.SetActive(false);
    }

    public void LogEvent(string category, string eventName, string detail) { }
    public string ExportCsvLog() => string.Empty;
#endif
}