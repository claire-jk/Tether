using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>佩妮洛普子彈的外觀。長度單位是場景 unit；只有外觀，不影響命中判定。</summary>
    [CreateAssetMenu(menuName = "Tether/子彈外觀", fileName = "BulletFxSet")]
    public class BulletFxSet : ScriptableObject
    {
        [Serializable]
        public class Style
        {
            [Tooltip("普攻填屍鍛工具的 Weapon Id；功能彈是 Functional；陣勢彈是 FB_Normal、FB_Haste、FB_Heal")]
            public string id;
            [Tooltip("勾選時畫成培養膠囊，否則是能量彈")]
            public bool capsule;
            [Tooltip("彈頭的長與寬")]
            public Vector2 head = new Vector2(0.42f, 0.15f);
            [Tooltip("能量彈的外層；膠囊的金屬部分")]
            public Color outer = Color.white;
            [Tooltip("能量彈的亮核；膠囊裡的菌")]
            public Color inner = Color.white;

            [Header("拖尾碎光")]
            public Color trailNear = Color.white;
            public Color trailFar = Color.gray;
            [Tooltip("每飛多遠留下一片")]
            public float spacing = 0.15f;
            [Tooltip("每片的長與寬")]
            public Vector2 shard = new Vector2(0.32f, 0.085f);
            [Tooltip("往兩側散開的距離")]
            public float side = 0.055f;
            [Tooltip("每片存在幾秒")]
            public float life = 0.075f;
        }

        public Material material;
        [Tooltip("角色是 1～3")]
        public int sortingOrder = 4;
        [Header("圖集裡的範圍")]
        public Rect headFrame;
        public Rect shardFrame;
        public Rect capsuleMetal;
        public Rect capsuleGlass;
        [Tooltip("找不到對應的 id 時用第一個")]
        public Style[] styles = Array.Empty<Style>();

        public Style Find(string id)
        {
            foreach (Style s in styles)
            {
                if (s.id == id) return s;
            }
            return styles.Length > 0 ? styles[0] : null;
        }
    }
}
