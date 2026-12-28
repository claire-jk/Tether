using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>命中特效清單。由上往下找第一個符合的規則。長度單位是場景 unit，原點是命中位置。</summary>
    [CreateAssetMenu(menuName = "Tether/命中特效", fileName = "HitFxSet")]
    public class HitFxSet : ScriptableObject
    {
        [Serializable]
        public class Rule
        {
            [Tooltip("給人看的名稱")]
            public string name;
            [Tooltip("攻擊編號的開頭，例如 OC_SWING；留空代表不限")]
            public string[] attackIds = Array.Empty<string>();
            [Tooltip("傷害來源；留空代表不限")]
            public DamageSourceType[] sources = Array.Empty<DamageSourceType>();
            [Tooltip("同一個目標至少隔幾秒才再出現一次（連射、多顆彈丸用）")]
            public float minInterval;
            [Tooltip("敵人閃白的強度；0 代表不閃")]
            [Range(0f, 1f)] public float flashStrength;
            [Tooltip("敵人閃白淡掉的秒數")]
            public float flashDuration = 0.1f;
            public RigFxSet.Stamp[] stamps = Array.Empty<RigFxSet.Stamp>();
            public RigFxSet.Particles[] particles = Array.Empty<RigFxSet.Particles>();

            public bool Matches(string attackId, DamageSourceType source)
            {
                if (sources.Length > 0 && Array.IndexOf(sources, source) < 0) return false;
                if (attackIds.Length == 0) return true;
                foreach (string prefix in attackIds)
                {
                    if (attackId != null && attackId.StartsWith(prefix, StringComparison.Ordinal)) return true;
                }
                return false;
            }
        }

        [Header("敵人受擊閃白")]
        public Material flashMaterial;
        public Color flashColor = Color.white;

        public Rule[] rules = Array.Empty<Rule>();
    }
}
