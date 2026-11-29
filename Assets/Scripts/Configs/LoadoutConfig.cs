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
    public const int RemembranceSlotCount = 3;

    [Header("屍鍛工具三欄 (NB_ / AB_ / FB_)")]
    [Tooltip("NB_ 欄位配置")]
    public WeaponConfig nbTool;
    [Tooltip("AB_ 欄位配置")]
    public WeaponConfig abTool;
    [Tooltip("FB_ 欄位配置")]
    public WeaponConfig fbTool;

    [Header("追憶三欄 (NM_Normal / NM_Attack / NM_Parry)")]
    [Tooltip("NM_Normal 常態追憶")]
    public RemembranceConfig nmNormal;
    [Tooltip("NM_Attack 攻擊追憶")]
    public RemembranceConfig nmAttack;
    [Tooltip("NM_Parry 格擋追憶")]
    public RemembranceConfig nmParry;

    public event Action<LoadoutConfig> OnLoadoutApplied;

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
        Debug.Log($"<color=green>[Loadout] 已於休息點套用配置：{name}（NB:{nbTool?.name ?? "無"} / AB:{abTool?.name ?? "無"} / FB:{fbTool?.name ?? "無"} | 常態:{nmNormal?.name ?? "無"} / 攻擊:{nmAttack?.name ?? "無"} / 格擋:{nmParry?.name ?? "無"}）</color>");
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

    /// <summary>
    /// 依索引 (0=NM_Normal, 1=NM_Attack, 2=NM_Parry) 取得追憶設定
    /// </summary>
    public RemembranceConfig GetRemembranceByIndex(int slotIndex)
    {
        return slotIndex switch
        {
            0 => nmNormal,
            1 => nmAttack,
            2 => nmParry,
            _ => null
        };
    }

    /// <summary>
    /// 依索引 (0=NM_Normal, 1=NM_Attack, 2=NM_Parry) 設定追憶
    /// </summary>
    public void SetRemembranceByIndex(int slotIndex, RemembranceConfig remembrance)
    {
        switch (slotIndex)
        {
            case 0:
                nmNormal = remembrance;
                break;
            case 1:
                nmAttack = remembrance;
                break;
            case 2:
                nmParry = remembrance;
                break;
        }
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

    public string GetRemembranceSlotLabel(int slotIndex)
    {
        return slotIndex switch
        {
            0 => "常態追憶",
            1 => "攻擊追憶",
            2 => "格擋追憶",
            _ => "未知追憶"
        };
    }

    public string GetToolDisplayName(int slotIndex)
    {
        WeaponConfig tool = GetToolByIndex(slotIndex);
        return tool != null ? tool.name : "無";
    }

    public string GetRemembranceDisplayName(int slotIndex)
    {
        RemembranceConfig rem = GetRemembranceByIndex(slotIndex);
        return rem != null ? rem.name : "無";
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