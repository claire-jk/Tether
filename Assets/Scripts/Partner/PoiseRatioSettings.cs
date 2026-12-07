using UnityEngine;

[CreateAssetMenu(fileName = "PoiseRatioSettings", menuName = "Tether/06 Config/Poise Ratio Settings (削韌比設定)")]
public class PoiseRatioSettings : ScriptableObject
{
    public const float DefaultPoiseRatio = 1.875f;

    [Header("全域削韌比設定（傷害 ÷ 削韌比 = 削韌值）")]
    [Tooltip("企劃可調削韌比（預設 1.875）。數值越大，相同傷害造成的削韌越低。")]
    [Min(0.01f)]
    [SerializeField] private float poiseRatio = DefaultPoiseRatio;

    private static float runtimePoiseRatio = DefaultPoiseRatio;
    private static PoiseRatioSettings activeAsset;

    public static float CurrentRatio
    {
        get
        {
            if (activeAsset != null)
            {
                return Mathf.Max(0.01f, activeAsset.poiseRatio);
            }
            return Mathf.Max(0.01f, runtimePoiseRatio);
        }
        set
        {
            float clamped = Mathf.Max(0.01f, value);
            runtimePoiseRatio = clamped;
            if (activeAsset != null)
            {
                activeAsset.poiseRatio = clamped;
            }
        }
    }

    public float PoiseRatio
    {
        get => Mathf.Max(0.01f, poiseRatio);
        set
        {
            poiseRatio = Mathf.Max(0.01f, value);
            runtimePoiseRatio = poiseRatio;
            activeAsset = this;
        }
    }

    public static float CalculatePoise(float damage, float customRatio = 0f)
    {
        if (damage <= 0f) return 0f;
        float ratio = customRatio > 0f ? customRatio : CurrentRatio;
        return damage / Mathf.Max(0.01f, ratio);
    }

    private void OnEnable()
    {
        activeAsset = this;
        runtimePoiseRatio = Mathf.Max(0.01f, poiseRatio);
    }

    private void OnValidate()
    {
        poiseRatio = Mathf.Max(0.01f, poiseRatio);
        if (activeAsset == this)
        {
            runtimePoiseRatio = poiseRatio;
        }
    }
}