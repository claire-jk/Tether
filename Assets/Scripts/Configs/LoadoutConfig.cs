using System;
using UnityEngine;

public interface IRestPointProvider
{
    bool IsAtRestPoint { get; }
}

[CreateAssetMenu(fileName = "NewLoadoutConfig", menuName = "Tether/06 Config/Loadout Config (屍鍛工具與追憶配置表)")]
public class LoadoutConfig : ScriptableObject
{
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
        Debug.Log($"<color=green>[Loadout] 已於休息點套用配置：{name}（NB:{nbTool?.name ?? "無"} / AB:{abTool?.name ?? "無"} / FB:{fbTool?.name ?? "無"}）</color>");
        return true;
    }
}