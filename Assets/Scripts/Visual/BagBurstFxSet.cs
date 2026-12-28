using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>屍袋爆炸：腐敗氣體撐破袋子，帶塑膠破片與屍塊。長度單位是場景 unit。</summary>
    [CreateAssetMenu(menuName = "Tether/屍袋爆炸特效", fileName = "BagBurstFxSet")]
    public class BagBurstFxSet : ScriptableObject
    {
        [Serializable]
        public class Wave
        {
            public Material material;
            public Color color = Color.white;
            [Range(0f, 1f)] public float alpha = 1f;
            [Tooltip("一開始的大小，1 是傷害範圍")]
            [Range(0f, 1f)] public float startScale = 0.3f;
            [Tooltip("撐到傷害範圍的秒數")]
            public float openTime = 0.15f;
            [Tooltip("第幾秒開始碎開")]
            public float fadeStart = 0.25f;
            [Tooltip("第幾秒完全消失")]
            public float fadeEnd = 0.8f;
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
            [Tooltip("寬度的最小與最大值")]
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

        [Tooltip("氣浪的順序；角色是 1～3，放後面才不會蓋住角色")]
        public int gasSortingOrder;
        [Tooltip("噴流與碎片的順序")]
        public int sortingOrder = 6;
        public Wave gas = new Wave();
        public Wave jets = new Wave();
        public Material scrapMaterial;
        public Rect smearFrame;
        public Scraps[] scraps = Array.Empty<Scraps>();
    }
}
