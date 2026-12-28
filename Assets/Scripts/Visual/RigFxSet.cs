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
            [Tooltip("展開時跟著角色移動")]
            public bool followWhileRevealing = true;
            [Tooltip("展開後也繼續跟著，直到消失。邊衝邊砍的招式要勾，否則斬痕會被甩在身後")]
            public bool followUntilEnd;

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

        /// <summary>單張圖的瞬間特效：快速放大、停留、破碎消失。用於砸地、敲擊、噴射。</summary>
        [Serializable]
        public class Stamp
        {
            [Header("時機（動作時間，秒）")]
            public string clip;
            public float startTime;

            [Header("位置")]
            [Tooltip("素材基準點的位置（腳底為原點、x 朝前）；有勾 Follow Muzzle 時不使用")]
            public Vector2 position;
            [Tooltip("基準點貼著槍口，跟著後座力移動")]
            public bool followMuzzle;
            [Tooltip("Follow Muzzle 時，噴射軸線一律指向這個點，才會落在傷害範圍內")]
            public Vector2 aimPoint;
            [Tooltip("一直貼著角色移動（衝刺的破風痕）；招式提早結束時會跟著消散")]
            public bool followBody;
            [Tooltip("position 底下沒有地面就不出現（空中）")]
            public bool requireGround;

            [Header("外觀")]
            public Material material;
            public Texture2D image;
            [Tooltip("素材的基準點（0–1，左下為原點）；由 build.py 印出")]
            public Vector2 pivot = new Vector2(0.5f, 0f);
            [Tooltip("完全展開時的寬、高；寬填負數就左右翻轉")]
            public Vector2 size = Vector2.one;
            [Tooltip("一開始的大小比例")]
            public Vector2 startScale = new Vector2(0.4f, 0.4f);
            [Tooltip("素材要轉的角度（度）；命中特效以受力方向為 0 度")]
            public float angle;
            [Tooltip("每次隨機多轉的範圍（正負，度）")]
            public float angleJitter;
            [Tooltip("顏色；A 是最高不透明度")]
            public Color color = Color.white;
            [Tooltip("和角色相同數字時，畫在角色後面")]
            public int sortingOrder = 6;

            [Header("時間（秒）")]
            public float expand = 0.04f;
            public float hold = 0.04f;
            public float dissolve = 0.1f;
        }

        /// <summary>一次噴出一群小圖：煙塵、碎石、殘留氣流。</summary>
        [Serializable]
        public class Particles
        {
            [Header("時機（動作時間，秒）")]
            public string clip;
            public float startTime;

            [Header("出生位置")]
            public Vector2 position;
            [Tooltip("位置隨機偏移的範圍（正負）")]
            public Vector2 spread;
            public bool requireGround;

            [Header("外觀")]
            public Material material;
            [Tooltip("圖集中的範圍（0–1，左下為原點），逐顆輪流使用；由 build.py 印出")]
            public Rect[] frames = Array.Empty<Rect>();
            [Tooltip("往後飛的左右翻轉（有方向性的煙塵用）")]
            public bool mirrorByDirection;
            [Tooltip("基準點在圖的底部（貼地的煙塵），否則在中心")]
            public bool pivotAtBottom;
            public Color color = Color.white;
            public int sortingOrder = 6;

            [Header("數量與運動")]
            [Min(0)] public int count = 6;
            [Tooltip("前後交替往兩側飛；不勾則全部往前")]
            public bool bothSides = true;
            [Tooltip("以受力方向為前方噴出，圖也朝著飛行方向（子彈碎光、火花用）；只有命中特效有作用")]
            public bool directional;
            [Tooltip("初速範圍：x 往外、y 往上")]
            public Vector2 speedMin;
            public Vector2 speedMax = Vector2.one;
            [Tooltip("空氣阻力，越大越快停下")]
            public float drag;
            public float gravity;
            [Tooltip("初始角度範圍（正負，度）")]
            public float angle;
            [Tooltip("旋轉速度範圍（正負，度/秒）")]
            public float spin;

            [Header("大小與生命（最小, 最大）")]
            [Tooltip("寬度")]
            public Vector2 width = new Vector2(0.2f, 0.4f);
            [Tooltip("消失時放大到幾倍")]
            public float growth = 1f;
            public Vector2 life = new Vector2(0.3f, 0.5f);
            [Tooltip("生命的前面多少比例維持不透明，之後淡出")]
            [Range(0f, 1f)] public float fadeStart = 0.4f;
        }

        public Slash[] slashes = Array.Empty<Slash>();
        public Stamp[] stamps = Array.Empty<Stamp>();
        public Particles[] particles = Array.Empty<Particles>();
    }
}
