using System;
using UnityEngine;

public interface IRestPointProvider
{
    bool IsAtRestPoint { get; }
}

[CreateAssetMenu(fileName = "NewLoadoutConfig", menuName = "Tether/06 Config/Loadout Config (屍鍛工具與追憶配置表)")]
public class LoadoutConfig : ScriptableObject
{
    public const int ToolSlotCount = 3;
    public const int RemembranceSlotCount = 1;

    [Header("屍鍛工具三欄 (NB_ / AB_ / FB_)")]
    [Tooltip("NB_ 普攻彈欄位配置")]
    public WeaponConfig nbTool;
    [Tooltip("AB_ 功能彈欄位配置")]
    public WeaponConfig abTool;
    [Tooltip("FB_ 陣勢彈欄位配置")]
    public WeaponConfig fbTool;

    [Header("追憶配置（同時只裝備一個）")]
    [Tooltip("目前裝備中的追憶（預設 NM_Normal）")]
    public RemembranceConfig equippedRemembrance;

    [Header("相容既有欄位（逐步遷移用）")]
    [HideInInspector] public RemembranceConfig nmNormal;
    [HideInInspector] public RemembranceConfig nmAttack;
    [HideInInspector] public RemembranceConfig nmParry;

    public event Action<LoadoutConfig> OnLoadoutApplied;

    private void OnValidate()
    {
        if (equippedRemembrance == null)
        {
            if (nmNormal != null) equippedRemembrance = nmNormal;
            else if (nmAttack != null) equippedRemembrance = nmAttack;
            else if (nmParry != null) equippedRemembrance = nmParry;
        }
    }

    /// <summary>
    /// 僅在休息點（IsAtRestPoint == true）允許套用配置表；戰鬥中禁止更換
    /// </summary>
    public bool TryApplyAtRestPoint(bool isAtRestPoint, Action<LoadoutConfig> applyCallback = null)
    {
        if (!isAtRestPoint)
        {
            Debug.LogWarning("<color=yellow>[Loadout] 只能在休息點更換屍鍛工具與追憶配置，戰鬥中無法更換！</color>");
            return false;
        }

        applyCallback?.Invoke(this);
        OnLoadoutApplied?.Invoke(this);

        string remName = GetEquippedRemembranceDisplayName();
        Debug.Log($"<color=green>[Loadout] 已於休息點套用配置：{name}（NB:{GetToolDisplayName(0)} / AB:{GetToolDisplayName(1)} / FB:{GetToolDisplayName(2)} | 追憶:{remName}）</color>");
        return true;
    }

    /// <summary>
    /// 依索引 (0=NB, 1=AB, 2=FB) 取得屍鍛工具設定
    /// </summary>
    public WeaponConfig GetToolByIndex(int slotIndex)
    {
        return slotIndex switch
        {
            0 => nbTool,
            1 => abTool,
            2 => fbTool,
            _ => null
        };
    }

    /// <summary>
    /// 依索引 (0=NB, 1=AB, 2=FB) 設定屍鍛工具
    /// </summary>
    public void SetToolByIndex(int slotIndex, WeaponConfig tool)
    {
        switch (slotIndex)
        {
            case 0:
                nbTool = tool;
                break;
            case 1:
                abTool = tool;
                break;
            case 2:
                fbTool = tool;
                break;
        }
    }

    public RemembranceConfig GetEquippedRemembrance()
    {
        return equippedRemembrance;
    }

    public void SetEquippedRemembrance(RemembranceConfig remembrance)
    {
        equippedRemembrance = remembrance;
    }

    /// <summary>
    /// 相容舊呼叫：取得目前裝備中的追憶
    /// </summary>
    public RemembranceConfig GetRemembranceByIndex(int slotIndex = 0)
    {
        return equippedRemembrance;
    }

    /// <summary>
    /// 相容舊呼叫：設定目前裝備中的追憶
    /// </summary>
    public void SetRemembranceByIndex(int slotIndex, RemembranceConfig remembrance)
    {
        equippedRemembrance = remembrance;
    }

    public string GetToolSlotLabel(int slotIndex)
    {
        return slotIndex switch
        {
            0 => "NB",
            1 => "AB",
            2 => "FB",
            _ => "Unknown"
        };
    }

    public string GetRemembranceSlotLabel(int slotIndex = 0)
    {
        return "追憶";
    }

    public string GetToolDisplayName(int slotIndex)
    {
        WeaponConfig tool = GetToolByIndex(slotIndex);
        if (tool == null) return "無";
        return !string.IsNullOrEmpty(tool.name) ? tool.name : "未命名工具";
    }

    public string GetEquippedRemembranceDisplayName()
    {
        if (equippedRemembrance == null) return "無";
        if (!string.IsNullOrEmpty(equippedRemembrance.displayName)) return equippedRemembrance.displayName;
        return equippedRemembrance.name;
    }

    public string GetRemembranceDisplayName(int slotIndex = 0)
    {
        return GetEquippedRemembranceDisplayName();
    }

    /// <summary>
    /// 複製一份執行期配置實例，避免單欄切換時直接改寫 Project 內的原始資產檔
    /// </summary>
    public LoadoutConfig CreateRuntimeClone()
    {
        LoadoutConfig clone = Instantiate(this);
        clone.name = name;
        return clone;
    }
}