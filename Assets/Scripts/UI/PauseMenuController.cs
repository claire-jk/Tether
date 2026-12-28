using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class PauseMenuController : MonoBehaviour
{
    [Header("選單面板引用")]
    [Tooltip("Esc 暫停主面板")]
    [SerializeField] private GameObject pauseMenuPanel;
    [Tooltip("配置子面板（可選，按「配置入口」時切換顯示）")]
    [SerializeField] private GameObject loadoutSubPanel;

    [Header("配置入口設定")]
    [SerializeField] private PlayerController playerController;
    [SerializeField] private List<LoadoutConfig> availableLoadouts = new List<LoadoutConfig>();
    [SerializeField] private List<WeaponConfig> availableTools = new List<WeaponConfig>();
    [SerializeField] private List<RemembranceConfig> availableRemembrances = new List<RemembranceConfig>();

    [Header("06 配置畫面完整版 UI 欄位（支援 Legacy Text 或 TextMeshProUGUI）")]
    [Tooltip("完整總覽文字（若未拆分子區塊，會顯示所有分類內容）")]
    [SerializeField] private Text loadoutStatusLegacyText;
    [SerializeField] private Component loadoutStatusTmpText;

    [Tooltip("三欄屍鍛工具區塊文字（NB / AB / FB）")]
    [SerializeField] private Text toolSlotsLegacyText;
    [SerializeField] private Component toolSlotsTmpText;

    [Tooltip("已取得彈藥與數值區塊文字")]
    [SerializeField] private Text ammoAndStatsLegacyText;
    [SerializeField] private Component ammoAndStatsTmpText;

    [Tooltip("追憶效果、數值與文本區塊文字")]
    [SerializeField] private Text remembranceDetailLegacyText;
    [SerializeField] private Component remembranceDetailTmpText;

    private bool isPaused = false;
    private float previousTimeScale = 1f;
    private string lastActionNotice = string.Empty;

    public bool IsPaused => isPaused;

    private void Awake()
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        // 確保進場時處於乾淨未暫停狀態
        SetPausedInternal(false, forceReset: true);
    }

    private void OnEnable()
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        if (playerController != null)
        {
            playerController.OnLoadoutChanged += HandlePlayerLoadoutChanged;
        }
    }

    private void OnDisable()
    {
        if (playerController != null)
        {
            playerController.OnLoadoutChanged -= HandlePlayerLoadoutChanged;
        }
    }

    private void OnDestroy()
    {
        // 避免切換或卸載場景時殘留 Time.timeScale = 0
        if (isPaused || Mathf.Approximately(Time.timeScale, 0f))
        {
            Time.timeScale = 1f;
        }
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.SetPaused(false);
        }
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            // 若配置子面板開啟中，先退回主暫停面板；否則切換暫停/繼續
            if (isPaused && loadoutSubPanel != null && loadoutSubPanel.activeSelf)
            {
                CloseLoadoutPanel();
            }
            else
            {
                TogglePause();
            }
        }
    }

    public void TogglePause()
    {
        Tether.Audio.GameAudio.Play(isPaused ? Tether.Audio.Sfx.UI_Back : Tether.Audio.Sfx.UI_OK);
        SetPausedInternal(!isPaused, forceReset: false);
    }

    public void ResumeGame()
    {
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_Back);
        SetPausedInternal(false, forceReset: false);
    }

    public void RestartScene()
    {
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_OK);
        // 重載場景前務必先恢復時間與輸入狀態，避免新場景卡死
        isPaused = false;
        Time.timeScale = 1f;
        if (CombatInputBuffer.Instance != null)
        {
            CombatInputBuffer.Instance.SetPaused(false);
        }

        Scene current = SceneManager.GetActiveScene();
        SceneManager.LoadScene(current.buildIndex);
    }

    public void OpenLoadoutPanel()
    {
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_OK);
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        lastActionNotice = string.Empty;
        if (pauseMenuPanel != null)
        {
            pauseMenuPanel.SetActive(false);
        }
        if (loadoutSubPanel != null)
        {
            loadoutSubPanel.SetActive(true);
        }
        RefreshLoadoutStatusHint();
    }

    public void CloseLoadoutPanel()
    {
        Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.UI_Back);
        lastActionNotice = string.Empty;
        if (loadoutSubPanel != null)
        {
            loadoutSubPanel.SetActive(false);
        }
        if (isPaused && pauseMenuPanel != null)
        {
            pauseMenuPanel.SetActive(true);
        }
    }

    private List<LoadoutConfig> GetUnlockedLoadouts(InventoryData inventory)
    {
        var result = new List<LoadoutConfig>();
        if (availableLoadouts == null) return result;

        var seen = new HashSet<LoadoutConfig>();
        foreach (var loadout in availableLoadouts)
        {
            if (loadout == null || seen.Contains(loadout)) continue;
            if (!IsLoadoutUnlocked(inventory, loadout)) continue;
            seen.Add(loadout);
            result.Add(loadout);
        }
        return result;
    }

    private List<WeaponConfig> GetUnlockedTools(InventoryData inventory)
    {
        var result = new List<WeaponConfig>();
        if (availableTools == null) return result;

        var seen = new HashSet<WeaponConfig>();
        foreach (var tool in availableTools)
        {
            if (tool == null || IsLegacyConfigAsset(tool) || seen.Contains(tool)) continue;
            if (!IsToolUnlocked(inventory, tool)) continue;
            seen.Add(tool);
            result.Add(tool);
        }
        return result;
    }

    private List<RemembranceConfig> GetUnlockedRemembrances(InventoryData inventory)
    {
        var result = new List<RemembranceConfig>();
        if (availableRemembrances == null) return result;

        var seen = new HashSet<RemembranceConfig>();
        foreach (var rem in availableRemembrances)
        {
            if (rem == null || seen.Contains(rem)) continue;
            if (!IsRemembranceUnlocked(inventory, rem)) continue;
            seen.Add(rem);
            result.Add(rem);
        }
        return result;
    }

    private static bool IsLegacyConfigAsset(Object asset)
    {
        if (asset == null) return true;
        string n = asset.name;
        return n == "NB_Config" || n == "AB_Config" || n == "FB_Config";
    }

    /// <summary>
    /// 供配置按鈕綁定（傳入已解鎖配置清單的索引 0, 1, 2...）
    /// </summary>
    public void EquipLoadoutByIndex(int index)
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        if (playerController == null)
        {
            lastActionNotice = "找不到 PlayerController。";
            RefreshLoadoutStatusHint();
            return;
        }

        List<LoadoutConfig> unlockedList = GetUnlockedLoadouts(playerController.Inventory);
        if (index < 0 || index >= unlockedList.Count || unlockedList[index] == null)
        {
            lastActionNotice = "找不到對應的可選配置或尚未解鎖。";
            RefreshLoadoutStatusHint();
            return;
        }

        LoadoutConfig target = unlockedList[index];
        bool success = playerController.TryEquipLoadout(target);
        Tether.Audio.GameAudio.Play(success ? Tether.Audio.Sfx.UI_OK : Tether.Audio.Sfx.UI_Deny);
        lastActionNotice = success
            ? $"已套用配置：{target.name}"
            : "需在休息點才能切換配置（目前為檢視模式）。";

        RefreshLoadoutStatusHint();
    }

    /// <summary>
    /// 供單一屍鍛工具欄位切換使用（slotIndex: 0=NB, 1=AB, 2=FB，toolListIndex 對應已解鎖工具清單）
    /// </summary>
    public void EquipToolSlot(int slotIndex, int toolListIndex)
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }
        if (playerController == null) return;

        List<WeaponConfig> unlockedTools = GetUnlockedTools(playerController.Inventory);
        if (toolListIndex < 0 || toolListIndex >= unlockedTools.Count)
        {
            lastActionNotice = "找不到對應的可選屍鍛工具或尚未解鎖。";
            RefreshLoadoutStatusHint();
            return;
        }

        WeaponConfig targetTool = unlockedTools[toolListIndex];
        bool success = playerController.TrySetToolSlot(slotIndex, targetTool);
        Tether.Audio.GameAudio.Play(success ? Tether.Audio.Sfx.UI_OK : Tether.Audio.Sfx.UI_Deny);
        string slotLabel = playerController.ActiveLoadout != null
            ? playerController.ActiveLoadout.GetToolSlotLabel(slotIndex)
            : GetDefaultSlotLabel(slotIndex);
        string toolLabel = GetToolDisplayName(targetTool);

        lastActionNotice = success
            ? $"[{slotLabel}] 已切換為：{toolLabel}"
            : $"需在休息點才能切換 [{slotLabel}] 工具。";

        RefreshLoadoutStatusHint();
    }

    /// <summary>
    /// 供單一追憶切換使用（同時只裝備一個追憶，remembranceListIndex 對應已解鎖追憶清單）
    /// </summary>
    public void EquipRemembrance(int remembranceListIndex)
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }
        if (playerController == null) return;

        List<RemembranceConfig> unlockedRems = GetUnlockedRemembrances(playerController.Inventory);
        if (remembranceListIndex < 0 || remembranceListIndex >= unlockedRems.Count)
        {
            lastActionNotice = "找不到對應的可選追憶或尚未解鎖。";
            RefreshLoadoutStatusHint();
            return;
        }

        RemembranceConfig targetRem = unlockedRems[remembranceListIndex];
        bool success = playerController.TrySetRemembrance(targetRem);
        Tether.Audio.GameAudio.Play(success ? Tether.Audio.Sfx.UI_OK : Tether.Audio.Sfx.UI_Deny);
        string remLabel = GetRemembranceDisplayName(targetRem);

        lastActionNotice = success
            ? $"追憶已切換為：{remLabel}"
            : $"需在休息點才能切換追憶 [{remLabel}]。";

        RefreshLoadoutStatusHint();
    }

    /// <summary>
    /// 相容舊按鈕綁定：設定目前裝備的單一追憶
    /// </summary>
    public void EquipRemembranceSlot(int slotIndex, int remembranceListIndex)
    {
        EquipRemembrance(remembranceListIndex);
    }

    private void HandlePlayerLoadoutChanged(LoadoutConfig updatedLoadout)
    {
        RefreshLoadoutStatusHint();
    }

    private void SetPausedInternal(bool pause, bool forceReset)
    {
        if (!forceReset && isPaused == pause) return;

        isPaused = pause;

        if (pause)
        {
            Tether.Core.HitStopTime.Cancel(); // 先還原頓幀，才不會記到頓幀中的倍率
            if (Time.timeScale > 0.0001f)
            {
                previousTimeScale = Time.timeScale;
            }
            Time.timeScale = 0f;

            if (CombatInputBuffer.Instance != null)
            {
                CombatInputBuffer.Instance.SetPaused(true);
            }

            if (pauseMenuPanel != null) pauseMenuPanel.SetActive(true);
            if (loadoutSubPanel != null) loadoutSubPanel.SetActive(false);

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
        else
        {
            Time.timeScale = previousTimeScale > 0.0001f ? previousTimeScale : 1f;

            if (CombatInputBuffer.Instance != null)
            {
                CombatInputBuffer.Instance.SetPaused(false);
            }

            if (loadoutSubPanel != null) loadoutSubPanel.SetActive(false);
            if (pauseMenuPanel != null) pauseMenuPanel.SetActive(false);
        }
    }

    private void RefreshLoadoutStatusHint()
    {
        if (playerController == null)
        {
            SetAllLoadoutTexts(string.Empty, string.Empty, string.Empty, string.Empty);
            return;
        }

        try
        {
            string restHint = playerController.IsAtRestPoint
                ? "狀態：位於休息點（可切換裝備）"
                : "狀態：非休息點（僅供檢視）";

            LoadoutConfig current = playerController.ActiveLoadout;
            InventoryData inventory = playerController.Inventory;

            string toolSection = BuildThreeSlotToolsSection(current, inventory);
            string ammoAndStatsSection = BuildAmmoAndStatsSection(current, inventory);
            string remembranceSection = BuildRemembranceSection(current, inventory);

            var summarySb = new StringBuilder();
            if (!string.IsNullOrEmpty(lastActionNotice))
            {
                summarySb.AppendLine($"【提示】{lastActionNotice}");
            }
            summarySb.AppendLine(restHint);
            summarySb.AppendLine($"當前配置：{(current != null ? current.name : "無")}");
            summarySb.AppendLine();
            summarySb.AppendLine(toolSection);
            summarySb.AppendLine();
            summarySb.AppendLine(ammoAndStatsSection);
            summarySb.AppendLine();
            summarySb.Append(remembranceSection);

            string finalSummary = summarySb.ToString().TrimEnd();
            Debug.Log($"[PauseMenu] 準備寫入文字長度={finalSummary.Length}, tmp={(loadoutStatusTmpText != null ? loadoutStatusTmpText.name : "NULL")}");

            SetAllLoadoutTexts(
                finalSummary,
                toolSection,
                ammoAndStatsSection,
                remembranceSection
            );
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[PauseMenu] RefreshLoadoutStatusHint 發生例外：{ex}");
        }
    }

    private string BuildThreeSlotToolsSection(LoadoutConfig current, InventoryData inventory)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 三欄屍鍛工具 ===");

        for (int slot = 0; slot < 3; slot++)
        {
            string slotLabel = current != null ? current.GetToolSlotLabel(slot) : GetDefaultSlotLabel(slot);
            WeaponConfig equippedTool = GetEquippedToolForSlot(current, slot);

            if (equippedTool == null)
            {
                sb.AppendLine($"[{slotLabel}] 未裝備");
                continue;
            }

            string toolName = GetToolDisplayName(equippedTool);
            string unlockTag = IsToolUnlocked(inventory, equippedTool) ? "已解鎖" : "未解鎖";
            string statsLine = FormatWeaponStatsInline(equippedTool);

            sb.AppendLine($"[{slotLabel}] {toolName} ({unlockTag})");
            if (!string.IsNullOrEmpty(statsLine))
            {
                sb.AppendLine($"   數值：{statsLine}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private string BuildAmmoAndStatsSection(LoadoutConfig current, InventoryData inventory)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 已取得彈藥與數值 ===");

        List<WeaponConfig> unlockedTools = GetUnlockedTools(inventory);
        var seen = new HashSet<WeaponConfig>(unlockedTools);

        if (current != null)
        {
            for (int i = 0; i < 3; i++)
            {
                WeaponConfig slotTool = GetEquippedToolForSlot(current, i);
                if (slotTool != null && !IsLegacyConfigAsset(slotTool) && !seen.Contains(slotTool) && IsToolUnlocked(inventory, slotTool))
                {
                    seen.Add(slotTool);
                    unlockedTools.Add(slotTool);
                }
            }
        }

        if (unlockedTools.Count == 0)
        {
            sb.AppendLine("目前尚無已取得之彈藥／工具紀錄。");
        }
        else
        {
            foreach (var tool in unlockedTools)
            {
                string toolName = GetToolDisplayName(tool);
                string stats = FormatWeaponStatsInline(tool);
                sb.AppendLine($"• {toolName}：{(!string.IsNullOrEmpty(stats) ? stats : "已取得")}");
            }
        }

        // 若 InventoryData 有額外彈藥／消耗品欄位或方法，透過反射安全讀取顯示
        string extraInventorySummary = TryReadExtraInventoryAmmoSummary(inventory);
        if (!string.IsNullOrEmpty(extraInventorySummary))
        {
            sb.AppendLine(extraInventorySummary);
        }

        return sb.ToString().TrimEnd();
    }

    private string BuildRemembranceSection(LoadoutConfig current, InventoryData inventory)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 追憶效果／數值／文本 ===");

        List<RemembranceConfig> unlockedRems = GetUnlockedRemembrances(inventory);
        RemembranceConfig rem = current != null ? current.GetEquippedRemembrance() : null;

        if (rem != null && !IsRemembranceUnlocked(inventory, rem))
        {
            rem = null;
        }
        if (rem == null && unlockedRems.Count > 0)
        {
            rem = unlockedRems[0];
        }

        if (rem == null)
        {
            sb.Append("目前尚無已解鎖或已裝備的追憶。");
            return sb.ToString();
        }

        string remName = GetRemembranceDisplayName(rem);
        string unlockTag = IsRemembranceUnlocked(inventory, rem) ? "已解鎖" : "未解鎖";
        string acquireText = ReadStringMember(rem, "acquireMethod", "AcquireMethod", "unlockSource", "UnlockSource");

        sb.AppendLine($"名稱：{remName} [{unlockTag}]");
        if (!string.IsNullOrEmpty(acquireText))
        {
            sb.AppendLine($"取得方式：{acquireText}");
        }
        sb.AppendLine($"收回效果：{rem.recallEffect}（參數：{rem.recallEffectParam} / 冷卻：{rem.recallEffectCooldown}s / 無敵：{rem.recallInvincibleTime}s）");
        sb.AppendLine($"屍塊數：{rem.chunkCount}｜格擋視窗：{rem.parryWindow}s");
        sb.AppendLine($"戰鬥數值：普攻 {rem.noraAttackMin}~{rem.noraAttackMax}｜追擊 {rem.pursuitMin}~{rem.pursuitMax}｜攻速倍率 {rem.attackIntervalMultiplier}");

        if (!string.IsNullOrEmpty(rem.description))
        {
            sb.AppendLine($"文本：{rem.description}");
        }

        if (unlockedRems.Count > 0)
        {
            sb.Append("已取得追憶：");
            for (int i = 0; i < unlockedRems.Count; i++)
            {
                RemembranceConfig candidate = unlockedRems[i];
                if (candidate == null) continue;
                if (i > 0) sb.Append(" / ");
                string stateMark = candidate == rem ? "★" : "・";
                sb.Append($"{stateMark}{GetRemembranceDisplayName(candidate)}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private WeaponConfig GetEquippedToolForSlot(LoadoutConfig loadout, int slotIndex)
    {
        if (loadout == null) return null;

        string[] arrayFieldNames = { "equippedTools", "toolSlots", "weapons", "tools" };
        foreach (var name in arrayFieldNames)
        {
            object val = ReadMemberValue(loadout, name);
            if (val is System.Collections.IList list && slotIndex >= 0 && slotIndex < list.Count)
            {
                return list[slotIndex] as WeaponConfig;
            }
        }

        string[] singleSlotNames = slotIndex switch
        {
            0 => new[] { "nbTool", "normalTool", "slot0", "tool0" },
            1 => new[] { "abTool", "activeTool", "slot1", "tool1" },
            2 => new[] { "fbTool", "finisherTool", "slot2", "tool2" },
            _ => System.Array.Empty<string>()
        };

        foreach (var name in singleSlotNames)
        {
            if (ReadMemberValue(loadout, name) is WeaponConfig wc)
            {
                return wc;
            }
        }

        return null;
    }

    private bool IsLoadoutUnlocked(InventoryData inventory, LoadoutConfig loadout)
    {
        if (loadout == null) return false;
        if (inventory == null) return true;

        object res = InvokeBoolOrCheck(inventory, new[] { "IsLoadoutUnlocked", "HasLoadout", "IsUnlocked" }, loadout);
        if (res is bool b) return b;

        return true;
    }

    private bool IsToolUnlocked(InventoryData inventory, WeaponConfig tool)
    {
        if (tool == null || IsLegacyConfigAsset(tool)) return false;
        if (inventory == null) return true;

        object res = InvokeBoolOrCheck(inventory, new[] { "IsWeaponUnlocked", "IsToolUnlocked", "HasWeapon", "HasTool", "IsUnlocked" }, tool);
        if (res is bool b) return b;

        string id = ReadStringMember(tool, "weaponId", "WeaponId", "toolId", "ToolId", "id", "Id");
        if (!string.IsNullOrEmpty(id))
        {
            object byId = InvokeBoolOrCheck(inventory, new[] { "IsWeaponUnlocked", "IsToolUnlocked", "HasItem", "IsUnlocked" }, id);
            if (byId is bool bId) return bId;
        }

        return true;
    }

    private bool IsRemembranceUnlocked(InventoryData inventory, RemembranceConfig rem)
    {
        if (rem == null) return false;
        if (inventory == null) return true;

        object res = InvokeBoolOrCheck(inventory, new[] { "IsRemembranceUnlocked", "HasRemembrance", "IsUnlocked" }, rem);
        if (res is bool b) return b;

        if (!string.IsNullOrEmpty(rem.remembranceId))
        {
            object byId = InvokeBoolOrCheck(inventory, new[] { "IsRemembranceUnlocked", "HasRemembrance", "IsUnlocked" }, rem.remembranceId);
            if (byId is bool bId) return bId;
        }

        return true;
    }

    private string FormatWeaponStatsInline(WeaponConfig tool)
    {
        if (tool == null) return string.Empty;

        var parts = new List<string>();

        string damageRange = FormatNumericRangePart(
            tool,
            "傷害",
            new[] { "minDamage", "MinDamage", "damageMin", "DamageMin", "attackDamageMin", "AttackDamageMin" },
            new[] { "maxDamage", "MaxDamage", "damageMax", "DamageMax", "attackDamageMax", "AttackDamageMax" }
        );
        if (!string.IsNullOrEmpty(damageRange))
        {
            parts.Add(damageRange);
        }
        else
        {
            AddNumericPart(parts, tool, "傷害", "damage", "Damage", "attackDamage", "AttackDamage");
        }

        AddNumericPart(parts, tool, "連段數", "comboCount", "ComboCount", "hitCount", "HitCount", "burstCount", "BurstCount", "multiHitCount", "MultiHitCount");
        AddNumericPart(parts, tool, "冷卻", "cooldown", "Cooldown", "fireCooldown", "FireCooldown", "skillCooldown", "SkillCooldown");
        AddNumericPart(parts, tool, "半徑", "radius", "Radius", "explosionRadius", "ExplosionRadius", "aoeRadius", "AoeRadius", "effectRadius", "EffectRadius", "range", "Range");
        AddNumericPart(parts, tool, "削韌", "poiseDamage", "PoiseDamage", "poise", "Poise");
        AddNumericPart(parts, tool, "彈藥／消耗", "ammoCost", "AmmoCost", "maxAmmo", "MaxAmmo", "ammo", "Ammo");

        return string.Join("｜", parts);
    }

    private string FormatNumericRangePart(object target, string label, string[] minNames, string[] maxNames)
    {
        if (target == null) return string.Empty;

        bool hasMin = TryReadNumeric(target, out float minVal, minNames);
        bool hasMax = TryReadNumeric(target, out float maxVal, maxNames);

        if (!hasMin && !hasMax) return string.Empty;
        if (!hasMin) minVal = maxVal;
        if (!hasMax) maxVal = minVal;

        if (Mathf.Approximately(minVal, maxVal))
        {
            if (Mathf.Abs(minVal) <= 0.0001f) return string.Empty;
            return $"{label} {FormatNumber(minVal)}";
        }

        return $"{label} {FormatNumber(minVal)}~{FormatNumber(maxVal)}";
    }

    private bool TryReadNumeric(object target, out float value, params string[] memberNames)
    {
        value = 0f;
        object val = ReadMemberValue(target, memberNames);
        if (val == null) return false;

        if (val is float f)
        {
            value = f;
            return true;
        }
        if (val is int i)
        {
            value = i;
            return true;
        }
        if (val is double d)
        {
            value = (float)d;
            return true;
        }

        return false;
    }

    private string FormatNumber(float value)
    {
        if (Mathf.Approximately(value, Mathf.Round(value)))
        {
            return Mathf.RoundToInt(value).ToString();
        }
        return value.ToString("0.#");
    }

    private void AddNumericPart(List<string> parts, object target, string label, params string[] memberNames)
    {
        object val = ReadMemberValue(target, memberNames);
        if (val == null) return;

        if (val is float f && Mathf.Abs(f) > 0.0001f)
        {
            parts.Add($"{label} {FormatNumber(f)}");
        }
        else if (val is int i && i != 0)
        {
            parts.Add($"{label} {i}");
        }
    }

    private string TryReadExtraInventoryAmmoSummary(InventoryData inventory)
    {
        if (inventory == null) return string.Empty;

        object ammoObj = ReadMemberValue(inventory, "ammoCount", "AmmoCount", "currentAmmo", "CurrentAmmo", "ammo", "Ammo");
        if (ammoObj is int ammoInt)
        {
            return $"• 彈藥存量：{ammoInt}";
        }
        if (ammoObj is float ammoFloat)
        {
            return $"• 彈藥存量：{FormatNumber(ammoFloat)}";
        }

        return string.Empty;
    }

    private string GetToolDisplayName(WeaponConfig tool)
    {
        if (tool == null) return "無";
        string display = ReadStringMember(tool, "displayName", "DisplayName", "toolName", "ToolName", "weaponName", "WeaponName");
        return !string.IsNullOrEmpty(display) ? display : tool.name;
    }

    private string GetRemembranceDisplayName(RemembranceConfig rem)
    {
        if (rem == null) return "無";
        return !string.IsNullOrEmpty(rem.displayName) ? rem.displayName : rem.name;
    }

    private string GetDefaultSlotLabel(int slotIndex)
    {
        return slotIndex switch
        {
            0 => "NB",
            1 => "AB",
            2 => "FB",
            _ => $"Slot {slotIndex}"
        };
    }

    private string ReadStringMember(object target, params string[] names)
    {
        object val = ReadMemberValue(target, names);
        if (val == null) return string.Empty;
        if (val is string s) return s;
        return val.ToString();
    }

    private object ReadMemberValue(object target, params string[] names)
    {
        if (target == null || names == null) return null;
        var type = target.GetType();
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var name in names)
        {
            var prop = type.GetProperty(name, flags);
            if (prop != null && prop.GetIndexParameters().Length == 0)
            {
                return prop.GetValue(target);
            }

            var field = type.GetField(name, flags);
            if (field != null)
            {
                return field.GetValue(target);
            }
        }

        return null;
    }

    private object InvokeBoolOrCheck(object target, string[] methodNames, object arg)
    {
        if (target == null || methodNames == null || arg == null) return null;
        var type = target.GetType();
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var name in methodNames)
        {
            var methods = type.GetMethods(flags);
            foreach (var m in methods)
            {
                if (m.Name != name) continue;
                var pars = m.GetParameters();
                if (pars.Length == 1 && pars[0].ParameterType.IsInstanceOfType(arg))
                {
                    return m.Invoke(target, new[] { arg });
                }
            }
        }

        return null;
    }

    private void SetAllLoadoutTexts(string summaryText, string toolsText, string ammoText, string remText)
    {
        SetSingleTextPair(loadoutStatusLegacyText, loadoutStatusTmpText, summaryText);
        SetSingleTextPair(toolSlotsLegacyText, toolSlotsTmpText, toolsText);
        SetSingleTextPair(ammoAndStatsLegacyText, ammoAndStatsTmpText, ammoText);
        SetSingleTextPair(remembranceDetailLegacyText, remembranceDetailTmpText, remText);
    }

    private void SetSingleTextPair(Text legacyText, Component tmpText, string message)
    {
        if (legacyText != null)
        {
            legacyText.text = message;
        }
        if (tmpText != null)
        {
            TMP_Text tmp = tmpText as TMP_Text
                ?? tmpText.GetComponent<TMP_Text>()
                ?? tmpText.GetComponentInChildren<TMP_Text>();

            if (tmp != null)
            {
                tmp.text = message;
                tmp.ForceMeshUpdate();
                return;
            }

            var prop = tmpText.GetType().GetProperty("text");
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(tmpText, message);
            }
        }
    }

#if UNITY_EDITOR
    [ContextMenu("自動填入正式 NB/AB/FB、Loadout 與 NM_ 追憶資產")]
    public void AutoPopulateOfficialAssetsFromProject()
    {
        Undo.RecordObject(this, "Auto Populate Official Loadout Assets");

        availableTools = new List<WeaponConfig>();
        string[] weaponGuids = AssetDatabase.FindAssets("t:WeaponConfig");
        foreach (string guid in weaponGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            WeaponConfig wc = AssetDatabase.LoadAssetAtPath<WeaponConfig>(path);
            if (wc == null || IsLegacyConfigAsset(wc)) continue;
            if (wc.name.StartsWith("NB_") || wc.name.StartsWith("AB_") || wc.name.StartsWith("FB_"))
            {
                if (!availableTools.Contains(wc))
                {
                    availableTools.Add(wc);
                }
            }
        }

        availableLoadouts = new List<LoadoutConfig>();
        string[] loadoutGuids = AssetDatabase.FindAssets("t:LoadoutConfig");
        foreach (string guid in loadoutGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            LoadoutConfig lc = AssetDatabase.LoadAssetAtPath<LoadoutConfig>(path);
            if (lc != null && !availableLoadouts.Contains(lc))
            {
                availableLoadouts.Add(lc);
            }
        }

        availableRemembrances = new List<RemembranceConfig>();
        string[] remGuids = AssetDatabase.FindAssets("t:RemembranceConfig");
        foreach (string guid in remGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            RemembranceConfig rc = AssetDatabase.LoadAssetAtPath<RemembranceConfig>(path);
            if (rc != null && rc.name.StartsWith("NM_") && !availableRemembrances.Contains(rc))
            {
                availableRemembrances.Add(rc);
            }
        }

        EditorUtility.SetDirty(this);
        Debug.Log($"[PauseMenu] 已自動填入正式資產：Tools={availableTools.Count}, Loadouts={availableLoadouts.Count}, Remembrances={availableRemembrances.Count}");
    }
#endif
}