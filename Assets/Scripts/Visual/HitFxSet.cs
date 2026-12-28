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
            [Tooltip("全場頓幀秒數，敵我一起停。0 代表不停")]
            [Range(0f, 0.2f)] public float worldStop;
            [Tooltip("敵人自己多停的秒數，停完會追回進度。0 代表不停")]
            [Range(0f, 0.15f)] public float hitStop;
            [Tooltip("敵人被打退的距離（unit）；只動外觀，實際位置與判定不變")]
            [Range(0f, 0.5f)] public float recoil;
            [Tooltip("鏡頭震動的最大位移（unit）")]
            [Range(0f, 0.6f)] public float shake;
            [Tooltip("鏡頭震動秒數")]
            public float shakeDuration = 0.2f;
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

        [Header("整體強度")]
        [Tooltip("頓幀、打退、震動一起乘上這個倍率；覺得太弱或太強先調這個，0 = 全關")]
        [Range(0f, 2f)] public float impactScale = 1f;

        [Header("敵人受擊閃白")]
        public Material flashMaterial;
        public Color flashColor = Color.white;

        public Rule[] rules = Array.Empty<Rule>();
    }
}
