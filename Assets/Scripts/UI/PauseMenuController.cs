using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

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
    [SerializeField] private Text loadoutStatusLegacyText;
    [SerializeField] private Component loadoutStatusTmpText;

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
        SetPausedInternal(!isPaused, forceReset: false);
    }

    public void ResumeGame()
    {
        SetPausedInternal(false, forceReset: false);
    }

    public void RestartScene()
    {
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
        lastActionNotice = string.Empty;
        if (loadoutSubPanel != null)
        {
            loadoutSubPanel.SetActive(true);
        }
        RefreshLoadoutStatusHint();
    }

    public void CloseLoadoutPanel()
    {
        lastActionNotice = string.Empty;
        if (loadoutSubPanel != null)
        {
            loadoutSubPanel.SetActive(false);
        }
    }

    /// <summary>
    /// 供配置按鈕綁定（傳入 availableLoadouts 的索引 0, 1, 2...）
    /// </summary>
    public void EquipLoadoutByIndex(int index)
    {
        if (index < 0 || index >= availableLoadouts.Count || availableLoadouts[index] == null)
        {
            lastActionNotice = "Loadout config not found.";
            RefreshLoadoutStatusHint();
            return;
        }

        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        if (playerController == null)
        {
            lastActionNotice = "PlayerController not found.";
            RefreshLoadoutStatusHint();
            return;
        }

        LoadoutConfig target = availableLoadouts[index];
        bool success = playerController.TryEquipLoadout(target);
        lastActionNotice = success
            ? $"Equipped: {target.name}"
            : "Rest point required to equip (View Only).";

        RefreshLoadoutStatusHint();
    }

    /// <summary>
    /// 供單一屍鍛工具欄位切換使用（slotIndex: 0=NB, 1=AB, 2=FB）
    /// </summary>
    public void EquipToolSlot(int slotIndex, int toolListIndex)
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }
        if (playerController == null) return;

        if (toolListIndex < 0 || toolListIndex >= availableTools.Count)
        {
            lastActionNotice = "Tool config not found.";
            RefreshLoadoutStatusHint();
            return;
        }

        WeaponConfig targetTool = availableTools[toolListIndex];
        bool success = playerController.TrySetToolSlot(slotIndex, targetTool);
        string slotLabel = playerController.ActiveLoadout != null
            ? playerController.ActiveLoadout.GetToolSlotLabel(slotIndex)
            : $"Slot {slotIndex}";

        lastActionNotice = success
            ? $"Tool [{slotLabel}] -> {targetTool?.name ?? "None"}"
            : $"Rest point required for Tool [{slotLabel}].";

        RefreshLoadoutStatusHint();
    }

    /// <summary>
    /// 供單一追憶切換使用（同時只裝備一個追憶）
    /// </summary>
    public void EquipRemembrance(int remembranceListIndex)
    {
        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }
        if (playerController == null) return;

        if (remembranceListIndex < 0 || remembranceListIndex >= availableRemembrances.Count)
        {
            lastActionNotice = "Remembrance config not found.";
            RefreshLoadoutStatusHint();
            return;
        }

        RemembranceConfig targetRem = availableRemembrances[remembranceListIndex];
        bool success = playerController.TrySetRemembrance(targetRem);
        string remLabel = targetRem != null
            ? (!string.IsNullOrEmpty(targetRem.displayName) ? targetRem.displayName : targetRem.name)
            : "None";

        lastActionNotice = success
            ? $"Remembrance -> {remLabel}"
            : $"Rest point required for Remembrance [{remLabel}].";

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
            SetLoadoutHintText(string.Empty);
            return;
        }

        string restHint = playerController.IsAtRestPoint
            ? "Status: Rest Point (Can Equip)"
            : "Status: Outside Rest Point (View Only)";

        LoadoutConfig current = playerController.ActiveLoadout;
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(lastActionNotice))
        {
            sb.AppendLine(lastActionNotice);
        }
        sb.AppendLine(restHint);

        if (current == null)
        {
            sb.Append("Active Loadout: None");
        }
        else
        {
            sb.AppendLine($"Active Loadout: {current.name}");
            sb.AppendLine($"Tools: NB[{current.GetToolDisplayName(0)}] / AB[{current.GetToolDisplayName(1)}] / FB[{current.GetToolDisplayName(2)}]");

            RemembranceConfig rem = current.GetEquippedRemembrance();
            if (rem == null)
            {
                sb.Append("Remembrance: None");
            }
            else
            {
                string remName = !string.IsNullOrEmpty(rem.displayName) ? rem.displayName : rem.name;
                sb.AppendLine($"Remembrance: {remName} ({rem.recallEffect})");
                sb.AppendLine($"Stats: Atk {rem.noraAttackMin}~{rem.noraAttackMax} | Pursuit {rem.pursuitMin}~{rem.pursuitMax} | CD {rem.recallEffectCooldown}s");
                if (!string.IsNullOrEmpty(rem.description))
                {
                    sb.Append(rem.description);
                }
            }
        }

        SetLoadoutHintText(sb.ToString().TrimEnd());
    }

    private void SetLoadoutHintText(string message)
    {
        if ((object)loadoutStatusLegacyText != null)
        {
            loadoutStatusLegacyText.text = message;
        }
        if ((object)loadoutStatusTmpText != null)
        {
            var prop = loadoutStatusTmpText.GetType().GetProperty("text");
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(loadoutStatusTmpText, message);
            }
        }
    }
}