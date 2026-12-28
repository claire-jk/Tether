using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 一個角色的攻擊特效清單。特效綁在「動作名稱＋動作時間」上，招式變速、跳段、命中停頓都會自動對齊。
    /// 播放中修改數值，下一次出招就會生效。
    /// </summary>
    [CreateAssetMenu(menuName = "Tether/角色攻擊特效", fileName = "NewRigFxSet")]
    public class RigFxSet : ScriptableObject
    {
        /// <summary>弧形斬擊。長度與位置的單位和 RigSet 相同：unit、腳底中央為原點、x 朝角色前方、未乘 Display Scale。</summary>
        [Serializable]
        public class Slash
        {
            [Header("時機（動作時間，秒）")]
            [Tooltip("對應的動作名稱，例如 swing")]
            public string clip;
            [Tooltip("開始展開的時間")]
            public float startTime;
            [Tooltip("完全展開的時間")]
            public float endTime = 0.1f;

            [Header("弧線（0 度＝正前方，90 度＝正上方）")]
            public Vector2 center;
            public float outerRadius = 1f;
            public float innerRadius = 0.6f;
            public float startAngle = 90f;
            public float endAngle = -60f;
            [Tooltip("武器在 startTime 到 endTime 之間等距取樣的進度（0–1）；由 ArtSource/Effects/slash_path.py 算出。留空＝等速")]
            public float[] progress = Array.Empty<float>();

            [Header("外觀")]
            public Material material;
            [Tooltip("水平筆觸：左＝尾、右＝頭、上緣＝外側")]
            public Texture2D stroke;
            [Tooltip("顏色；A 是最高不透明度")]
            public Color color = Color.white;
            public int sortingOrder = 6;

            [Header("消散（秒）")]
            [Tooltip("展開後停留的時間")]
            public float hold = 0.03f;
            [Tooltip("從尾端開始破碎到消失的時間")]
            public float dissolve = 0.11f;
            [Tooltip("展開時跟著角色移動；展開完一律留在原地")]
            public bool followWhileRevealing = true;

            /// <summary>某個動作時間的展開進度（0–1）。</summary>
            public float ProgressAt(float time)
            {
                float t = Mathf.InverseLerp(startTime, endTime, time);
                if (progress == null || progress.Length < 2) return t;
                float index = t * (progress.Length - 1);
                int i = Mathf.Min((int)index, progress.Length - 2);
                return Mathf.Clamp01(Mathf.Lerp(progress[i], progress[i + 1], index - i));
            }
        }

        public Slash[] slashes = Array.Empty<Slash>();
    }
}
