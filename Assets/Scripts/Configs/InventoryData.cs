using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewInventoryData", menuName = "Tether/06 Config/Inventory Data (已取得彈藥與追憶清單)")]
public class InventoryData : ScriptableObject
{
    [Header("初始預設已取得清單")]
    [Tooltip("遊戲一開始就已取得的彈藥／屍鍛工具 ID")]
    [SerializeField]
    private List<string> defaultUnlockedAmmoIds = new List<string>
    {
        "NB_Normal",
        "AB_Tranq",
        "FB_Normal"
    };

    [Tooltip("遊戲一開始就已取得的追憶 ID")]
    [SerializeField]
    private List<string> defaultUnlockedRemembranceIds = new List<string>
    {
        "NM_Normal"
    };

    [Header("後期解鎖能力旗標（上挑 / 下壓）")]
    [Tooltip("後期解鎖：上挑（W + 左鍵）")]
    [SerializeField] private bool upwardSlashUnlocked = false;
    [Tooltip("後期解鎖：下壓（空中 S + 左鍵）")]
    [SerializeField] private bool downwardDiveUnlocked = false;

    [Header("主線首領解鎖設定")]
    [Tooltip("擊敗老卡爾時解鎖的追憶或彈藥 ID（可留空或填寫多個）")]
    [SerializeField]
    private List<string> oldCarlUnlockedRemembranceIds = new List<string>
    {
        "NM_Attack"
    };
    [SerializeField] private List<string> oldCarlUnlockedAmmoIds = new List<string>();

    [Tooltip("擊敗反叛組織首領時解鎖的追憶或彈藥 ID（可留空或填寫多個）")]
    [SerializeField]
    private List<string> rebelLeaderUnlockedRemembranceIds = new List<string>
    {
        "NM_Parry"
    };
    [SerializeField] private List<string> rebelLeaderUnlockedAmmoIds = new List<string>();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("測試解鎖項目設定（僅 Editor / Development Build 生效）")]
    [SerializeField]
    private List<string> allTestRemembranceIds = new List<string>
    {
        "NM_Normal",
        "NM_Attack",
        "NM_Parry"
    };
    [SerializeField]
    private List<string> allTestAmmoIds = new List<string>
    {
        "NB_Normal",
        "AB_Tranq",
        "FB_Normal"
    };
#endif

    [Header("執行期已取得清單（Inspector 檢視用）")]
    [SerializeField] private List<string> unlockedAmmoIds = new List<string>();
    [SerializeField] private List<string> unlockedRemembranceIds = new List<string>();

    private readonly HashSet<string> ammoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> remembranceSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public event Action<string> OnAmmoUnlocked;
    public event Action<string> OnRemembranceUnlocked;
    public event Action OnAbilityUnlocksChanged;
    public event Action OnInventoryChanged;

    public IReadOnlyCollection<string> UnlockedAmmoIds => ammoSet;
    public IReadOnlyCollection<string> UnlockedRemembranceIds => remembranceSet;
    public bool UpwardSlashUnlocked => upwardSlashUnlocked;
    public bool DownwardDiveUnlocked => downwardDiveUnlocked;

    private void OnEnable()
    {
        RebuildRuntimeSets();
    }

    public void UnlockAllTestItems()
    {
        bool changed = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        foreach (string remId in allTestRemembranceIds)
        {
            if (AddRemembranceInternal(remId, notify: true)) changed = true;
        }
        foreach (string ammoId in allTestAmmoIds)
        {
            if (AddAmmoInternal(ammoId, notify: true)) changed = true;
        }
#endif

        if (UnlockUpwardSlash(notify: true)) changed = true;
        if (UnlockDownwardDive(notify: true)) changed = true;

        if (changed)
        {
            SyncInspectorLists();
            OnInventoryChanged?.Invoke();
        }
    }

    /// <summary>
    /// 重置為初始預設已取得清單（例如開始新遊戲或測試重置時呼叫）
    /// </summary>
    public void ResetToDefault()
    {
        ammoSet.Clear();
        remembranceSet.Clear();
        unlockedAmmoIds.Clear();
        unlockedRemembranceIds.Clear();
        upwardSlashUnlocked = false;
        downwardDiveUnlocked = false;

        foreach (string id in defaultUnlockedAmmoIds)
        {
            AddAmmoInternal(id, notify: false);
        }

        foreach (string id in defaultUnlockedRemembranceIds)
        {
            AddRemembranceInternal(id, notify: false);
        }

        SyncInspectorLists();
        OnAbilityUnlocksChanged?.Invoke();
        OnInventoryChanged?.Invoke();
    }

    public void RebuildRuntimeSets()
    {
        ammoSet.Clear();
        remembranceSet.Clear();

        if (unlockedAmmoIds.Count == 0 && unlockedRemembranceIds.Count == 0)
        {
            foreach (string id in defaultUnlockedAmmoIds)
            {
                AddAmmoInternal(id, notify: false);
            }
            foreach (string id in defaultUnlockedRemembranceIds)
            {
                AddRemembranceInternal(id, notify: false);
            }
        }
        else
        {
            foreach (string id in unlockedAmmoIds)
            {
                AddAmmoInternal(id, notify: false);
            }
            foreach (string id in unlockedRemembranceIds)
            {
                AddRemembranceInternal(id, notify: false);
            }
        }

        SyncInspectorLists();
    }

    public bool HasAmmo(string ammoId)
    {
        if (string.IsNullOrWhiteSpace(ammoId)) return false;
        return ammoSet.Contains(ammoId.Trim());
    }

    public bool HasAmmo(WeaponConfig toolConfig)
    {
        if (toolConfig == null) return false;
        string id = !string.IsNullOrWhiteSpace(toolConfig.weaponId) ? toolConfig.weaponId : toolConfig.name;
        return HasAmmo(id);
    }

    public bool HasRemembrance(string remembranceId)
    {
        if (string.IsNullOrWhiteSpace(remembranceId)) return false;
        return remembranceSet.Contains(remembranceId.Trim());
    }

    public bool HasRemembrance(RemembranceConfig config)
    {
        if (config == null) return false;
        string id = !string.IsNullOrWhiteSpace(config.remembranceId) ? config.remembranceId : config.name;
        return HasRemembrance(id);
    }

    public bool UnlockUpwardSlash(bool notify = true)
    {
        if (upwardSlashUnlocked) return false;
        upwardSlashUnlocked = true;
        if (notify)
        {
            Debug.Log("<color=green>[Inventory] 已解鎖後期招式：上挑（W + 左鍵）</color>");
            OnAbilityUnlocksChanged?.Invoke();
            OnInventoryChanged?.Invoke();
        }
        return true;
    }

    public bool UnlockDownwardDive(bool notify = true)
    {
        if (downwardDiveUnlocked) return false;
        downwardDiveUnlocked = true;
        if (notify)
        {
            Debug.Log("<color=green>[Inventory] 已解鎖後期招式：下壓（空中 S + 左鍵）</color>");
            OnAbilityUnlocksChanged?.Invoke();
            OnInventoryChanged?.Invoke();
        }
        return true;
    }

    public bool UnlockAmmo(string ammoId)
    {
        if (string.IsNullOrWhiteSpace(ammoId)) return false;
        bool added = AddAmmoInternal(ammoId, notify: true);
        if (added)
        {
            SyncInspectorLists();
            OnInventoryChanged?.Invoke();
        }
        return added;
    }

    public bool UnlockRemembrance(string remembranceId)
    {
        if (string.IsNullOrWhiteSpace(remembranceId)) return false;
        bool added = AddRemembranceInternal(remembranceId, notify: true);
        if (added)
        {
            SyncInspectorLists();
            OnInventoryChanged?.Invoke();
        }
        return added;
    }

    /// <summary>
    /// 擊敗老卡爾時呼叫：寫入對應解鎖的追憶與彈藥 ID
    /// </summary>
    public void OnDefeatedOldCarl()
    {
        bool changed = false;
        foreach (string remId in oldCarlUnlockedRemembranceIds)
        {
            if (AddRemembranceInternal(remId, notify: true)) changed = true;
        }
        foreach (string ammoId in oldCarlUnlockedAmmoIds)
        {
            if (AddAmmoInternal(ammoId, notify: true)) changed = true;
        }

        if (changed)
        {
            SyncInspectorLists();
            OnInventoryChanged?.Invoke();
        }
    }

    /// <summary>
    /// 擊敗反叛組織首領時呼叫：寫入對應解鎖的追憶與彈藥 ID
    /// </summary>
    public void OnDefeatedRebelLeader()
    {
        bool changed = false;
        foreach (string remId in rebelLeaderUnlockedRemembranceIds)
        {
            if (AddRemembranceInternal(remId, notify: true)) changed = true;
        }
        foreach (string ammoId in rebelLeaderUnlockedAmmoIds)
        {
            if (AddAmmoInternal(ammoId, notify: true)) changed = true;
        }

        if (changed)
        {
            SyncInspectorLists();
            OnInventoryChanged?.Invoke();
        }
    }

    private bool AddAmmoInternal(string rawId, bool notify)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return false;
        string cleanId = rawId.Trim();
        if (!ammoSet.Add(cleanId)) return false;

        if (notify)
        {
            OnAmmoUnlocked?.Invoke(cleanId);
            Debug.Log($"<color=green>[Inventory] 已解鎖彈藥／工具：{cleanId}</color>");
        }
        return true;
    }

    private bool AddRemembranceInternal(string rawId, bool notify)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return false;
        string cleanId = rawId.Trim();
        if (!remembranceSet.Add(cleanId)) return false;

        if (notify)
        {
            OnRemembranceUnlocked?.Invoke(cleanId);
            Debug.Log($"<color=green>[Inventory] 已解鎖追憶：{cleanId}</color>");
        }
        return true;
    }

    private void SyncInspectorLists()
    {
        unlockedAmmoIds.Clear();
        unlockedAmmoIds.AddRange(ammoSet);

        unlockedRemembranceIds.Clear();
        unlockedRemembranceIds.AddRange(remembranceSet);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [ContextMenu("測試：解鎖上挑與下壓")]
    private void ContextTestUnlockUpDownMoves()
    {
        UnlockUpwardSlash(notify: true);
        UnlockDownwardDive(notify: true);
    }

    [ContextMenu("測試：擊敗老卡爾解鎖")]
    private void ContextTestDefeatOldCarl()
    {
        OnDefeatedOldCarl();
    }

    [ContextMenu("測試：擊敗反叛組織首領解鎖")]
    private void ContextTestDefeatRebelLeader()
    {
        OnDefeatedRebelLeader();
    }

    [ContextMenu("測試：重置為預設清單")]
    private void ContextTestResetDefault()
    {
        ResetToDefault();
    }
#endif
}