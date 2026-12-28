using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>屍袋爆炸：腐敗氣體撐破袋子，帶塑膠破片與屍塊。</summary>
    [CreateAssetMenu(menuName = "Tether/屍袋爆炸特效", fileName = "BagBurstFxSet")]
    public class BagBurstFxSet : ScriptableObject
    {
        /// <summary>一層氣團。長度以傷害半徑為 1，所以大小屍袋共用；每一團各自飛、轉、變淡。</summary>
        [Serializable]
        public class Puffs
        {
            [Tooltip("給人看的名稱")]
            public string name;
            [Tooltip("畫在角色前面；濃的氣團放後面，才不會蓋住角色")]
            public bool inFront;
            [Tooltip("圖集裡的範圍")]
            public Rect[] frames = Array.Empty<Rect>();
            [Tooltip("半徑 2 的小屍袋有幾團；半徑變大時依平方根增加")]
            public int count = 10;
            [Tooltip("撐開後的寬度")]
            public Vector2 width = new Vector2(0.5f, 0.8f);
            [Tooltip("衝到離中心多遠；超出傷害範圍的會自動收回")]
            public Vector2 reach = new Vector2(0.5f, 0.8f);
            [Tooltip("衝到定位的大約秒數，越小越猛")]
            public float push = 0.12f;
            [Tooltip("出現的時間差")]
            public float delay = 0.05f;
            [Tooltip("存在秒數")]
            public Vector2 life = new Vector2(0.6f, 1f);
            [Tooltip("剛噴出時的大小，1 是撐開後")]
            [Range(0f, 1f)] public float startScale = 0.25f;
            [Tooltip("撐開後一生再膨脹多少")]
            public float swell = 0.25f;
            [Tooltip("每秒最多轉幾度，會越轉越慢")]
            public float spin = 90f;
            [Tooltip("一生往上飄多遠")]
            public float rise;
            [Tooltip("固定朝外，不隨機轉（噴流用）")]
            public bool alignOutward;
            public Color startColor = Color.white;
            public Color endColor = Color.gray;
            public Vector2 alpha = new Vector2(0.5f, 0.8f);
            [Tooltip("從一生的哪裡開始散掉")]
            [Range(0f, 1f)] public float fadeStart = 0.3f;
        }

        [Serializable]
        public class Scraps
        {
            [Tooltip("給人看的名稱")]
            public string name;
            [Tooltip("圖集裡的範圍")]
            public Rect[] frames = Array.Empty<Rect>();
            public Color color = Color.white;
            [Tooltip("半徑 2 的小屍袋噴幾片；半徑變大時依半徑等比增加")]
            public int count = 6;
            [Tooltip("寬度的最小與最大值（場景 unit）")]
            public Vector2 width = new Vector2(0.2f, 0.4f);
            [Tooltip("噴出速度的最小與最大值；依半徑的平方根增加")]
            public Vector2 speed = new Vector2(4f, 8f);
            [Tooltip("存在秒數的最小與最大值")]
            public Vector2 life = new Vector2(0.7f, 1.1f);
            public float gravity = 14f;
            [Tooltip("每秒最多轉幾度")]
            public float spin = 500f;
            [Tooltip("飛行時後面拖的濺痕長度，0 代表沒有")]
            public float smear;
        }

        /// <summary>爆炸前的鼓脹與漏氣。兩個數字的欄位若註明小／大，前者是半徑 2、後者是半徑 6.2 的屍袋。</summary>
        [Serializable]
        public class SwellSettings
        {
            [Tooltip("爆炸前往兩側鼓多少（小／大），0.3 是寬 30%")]
            public Vector2 amount = new Vector2(0.35f, 0.9f);
            [Tooltip("一鼓一縮的幅度")]
            public float pulse = 0.22f;
            [Tooltip("每秒鼓縮幾次（開始／爆炸前）")]
            public Vector2 pulseRate = new Vector2(2f, 7f);
            [Tooltip("左右抖動的距離")]
            public float shake = 0.03f;
            [Tooltip("破口數（小／大）")]
            public Vector2 holes = new Vector2(2f, 5f);
            [Tooltip("氣體噴多遠，場景 unit（小／大）")]
            public Vector2 leakReach = new Vector2(0.9f, 2.4f);
            [Tooltip("每個破口每秒噴幾團")]
            public float leakRate = 34f;
            [Tooltip("噴出方向的偏差（度）")]
            public float spread = 14f;
            [Tooltip("氣團寬度，相對於噴出距離")]
            public Vector2 leakWidth = new Vector2(0.35f, 0.7f);
            public Vector2 leakLife = new Vector2(0.3f, 0.6f);
            public Vector2 leakAlpha = new Vector2(0.32f, 0.58f);
            [Tooltip("其中多少是細長的噴流")]
            [Range(0f, 1f)] public float jetShare = 0.25f;
            public Color startColor = Color.white;
            public Color endColor = Color.gray;
            public Rect[] gasFrames = Array.Empty<Rect>();
            public Rect[] jetFrames = Array.Empty<Rect>();
        }

        [Tooltip("畫在後面的順序；角色是 1～3")]
        public int backSortingOrder;
        [Tooltip("畫在前面的順序，碎片也用這個")]
        public int sortingOrder = 6;
        public Material gasMaterial;
        [Tooltip("氣團輪廓的不規則程度，0 是正圓")]
        [Range(0f, 1f)] public float uneven = 0.3f;
        [Tooltip("停在中心附近的氣團，壽命縮短到幾成（中心先被推空）")]
        [Range(0f, 1f)] public float centerLife = 0.45f;
        [Tooltip("由下往上畫")]
        public Puffs[] gas = Array.Empty<Puffs>();
        [Tooltip("爆炸前的預警")]
        public SwellSettings swell = new SwellSettings();
        public Material scrapMaterial;
        public Rect smearFrame;
        public Scraps[] scraps = Array.Empty<Scraps>();
    }
}
