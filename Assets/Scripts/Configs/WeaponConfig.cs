using UnityEngine;

public enum CorpseToolSlotType
{
    NB_Normal,    // NB_ 屍鍛工具欄位
    AB_Ability,   // AB_ 屍鍛工具欄位
    FB_Function   // FB_ 屍鍛工具欄位
}

[CreateAssetMenu(fileName = "NewWeaponConfig", menuName = "Tether/06 Config/Weapon Config (屍鍛工具)")]
public class WeaponConfig : ScriptableObject
{
    [Header("屍鍛工具基本資訊")]
    public string weaponId = "NB_Default";
    public string displayName = "屍鍛工具";
    public CorpseToolSlotType slotType = CorpseToolSlotType.NB_Normal;
    [TextArea(2, 4)]
    public string description;

    [Header("彈藥與射擊設定")]
    public GameObject bulletPrefab;
    public float fireRate = 0.2f;
    public float damageMultiplier = 1f;
    public float poiseMultiplier = 1f;
}