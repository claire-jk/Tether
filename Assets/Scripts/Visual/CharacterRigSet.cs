using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 一個角色的綁骨外觀資料：Prefab、全部動作、腳底與槍口位置。
    /// 由「Tether > 角色動畫 > 產生選取角色的動畫」自動產生／更新，請勿手改。
    /// </summary>
    public class CharacterRigSet : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string name;
            public AnimationClip clip;
            [Tooltip("走跑動作對齊地面的速度（unit/s）；0 代表不是移動動作")]
            public float speed;
        }

        [Serializable]
        public class OutlinePoint
        {
            public string bone;
            [Tooltip("該骨骼座標內的位置（unit）")]
            public Vector2 point;
        }

        public GameObject prefab;
        [Tooltip("角色之間的身高比例；由 animspec 的 displayScale 產生")]
        public float displayScale = 1f;
        public string rootBone;
        [Tooltip("靜止姿勢時，根骨骼離腳底的高度（unit）")]
        public float rootHeight;
        [Tooltip("靜止姿勢從腳底到頭頂的高度（unit，未乘 Display Scale）")]
        public float bodyHeight;
        [Tooltip("槍口所在的骨骼；沒有槍的角色留空")]
        public string muzzleBone;
        public Vector2 muzzleOffset;
        [Tooltip("平常不顯示、由動作控制的圖層")]
        public string[] hiddenLayers = Array.Empty<string>();
        [Tooltip("方框受擊範圍：中心離腳底的高度與大小（unit，未乘 Display Scale）；大小為 0 代表不使用")]
        public float hurtCenterY;
        public Vector2 hurtSize;
        [Tooltip("貼合外型的受擊外框；有設定時優先於方框")]
        public OutlinePoint[] hurtOutline = Array.Empty<OutlinePoint>();
        public Entry[] clips = Array.Empty<Entry>();
    }
}
