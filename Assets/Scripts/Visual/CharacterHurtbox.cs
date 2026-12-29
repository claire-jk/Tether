using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 受擊框。把角色原本的碰撞框搬到子物件，繼續負責站地與撞牆（大小不變，移動手感不變；
    /// 放在 Ignore Raycast 圖層，攻擊的範圍查詢看不到它），角色物件上改成只負責受擊的觸發框：
    /// 主角用身體中央的方框，老卡爾用貼合外型、跟著骨架走的多邊形。
    /// 由 RigVisual 在執行時建立；沒有綁骨外觀的場景維持原本的碰撞框。
    /// </summary>
    public class CharacterHurtbox : MonoBehaviour
    {
        /// <summary>站地用的碰撞框所在圖層；會偵測所有圖層的攻擊要略過它。</summary>
        public const int IgnoreRaycastLayer = 2;
        private const float OutlineInterval = 0.1f;       // 外框最多每 0.1 秒更新一次
        private const float OutlineThreshold = 0.06f;     // 變化小於這個距離就不更新

        private BoxCollider2D box;
        private Vector2 originalSize;
        private Vector2 originalOffset;

        private PolygonCollider2D outline;
        private Transform[] bones;
        private Vector2[] points;
        private float minY;
        private float nextOutlineTime;
        private readonly List<Vector2> world = new List<Vector2>();
        private readonly List<Vector2> hull = new List<Vector2>();
        private readonly List<Vector2> applied = new List<Vector2>();

        public static CharacterHurtbox Create(GameObject owner)
        {
            var box = owner.GetComponent<BoxCollider2D>();
            if (box == null) return null;

            var hurtbox = owner.AddComponent<CharacterHurtbox>();
            hurtbox.box = box;
            hurtbox.originalSize = box.size;
            hurtbox.originalOffset = box.offset;
            // 夥伴原本就是觸發框，不負責站地
            if (!box.isTrigger) hurtbox.MoveBodyToChild();
            return hurtbox;
        }

        private void MoveBodyToChild()
        {
            var body = new GameObject("MoveCollider") { layer = IgnoreRaycastLayer };
            body.transform.SetParent(transform, false);
            var solid = body.AddComponent<BoxCollider2D>();
            solid.size = originalSize;
            solid.offset = originalOffset;
            solid.edgeRadius = box.edgeRadius;
            solid.sharedMaterial = box.sharedMaterial;
            box.isTrigger = true;
            Tether.Core.EnemyBodyPassThrough.RequestRescan();
        }

        /// <summary>方框受擊範圍（角色物件座標）。</summary>
        public void SetBox(Vector2 center, Vector2 size)
        {
            if (box.offset != center) box.offset = center;
            if (box.size != size) box.size = size;
        }

        public void RestoreBox() => SetBox(originalOffset, originalSize);

        /// <summary>改用外框：每個點固定在一根骨骼上，取所有點的凸包。</summary>
        public void UseOutline(Transform[] outlineBones, Vector2[] outlinePoints, float footY)
        {
            bones = outlineBones;
            points = outlinePoints;
            minY = footY + 0.02f;
            outline = gameObject.AddComponent<PolygonCollider2D>();
            outline.isTrigger = true;
            box.enabled = false;
            UpdateOutline(true);
        }

        public void UpdateOutline(bool force = false)
        {
            if (outline == null || !outline.enabled || (!force && Time.time < nextOutlineTime)) return;

            world.Clear();
            for (int i = 0; i < points.Length; i++)
            {
                if (bones[i] == null) continue;
                Vector2 p = transform.InverseTransformPoint(bones[i].TransformPoint(points[i]));
                p.y = Mathf.Max(p.y, minY);
                world.Add(p);
            }
            BuildHull();
            if (hull.Count < 3 || (!force && !Changed())) return;

            nextOutlineTime = Time.time + OutlineInterval;
            applied.Clear();
            applied.AddRange(hull);
            outline.SetPath(0, applied);
        }

        /// <summary>兩個外框在八個方向上的邊界有沒有明顯差異。</summary>
        private bool Changed()
        {
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                if (Mathf.Abs(Support(hull, dir) - Support(applied, dir)) > OutlineThreshold) return true;
            }
            return false;
        }

        private static float Support(List<Vector2> poly, Vector2 dir)
        {
            float best = float.NegativeInfinity;
            foreach (Vector2 p in poly) best = Mathf.Max(best, Vector2.Dot(p, dir));
            return best;
        }

        private void BuildHull()
        {
            world.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            hull.Clear();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                for (int i = 0; i < world.Count; i++)
                {
                    Vector2 p = world[pass == 0 ? i : world.Count - 1 - i];
                    while (hull.Count >= start + 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0.0001f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) =>
            (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
    }
}
