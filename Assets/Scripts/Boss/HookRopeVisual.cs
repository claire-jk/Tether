using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// 死亡之勾（OC_Hookshot）的外觀：勾爪本體＋從老卡爾拉出的繩子。只有表現，不具判定。
    /// 勾爪尖端對齊判定位置；繩子從發射點接到勾爪尾端的掛環。
    /// 飛行中跟隨 HookShot；命中後改跟隨被勾中的角色（拉扯期間繩子縮短）；
    /// 跟隨對象消失（未命中／受阻）時自動移除。
    /// </summary>
    public class HookRopeVisual : MonoBehaviour
    {
        // 掛環中心距勾爪圖左端的比例（OC_Hookshot_Head.png）
        private const float RingFractionFromTail = 0.078f;
        private const int RopeSortingOrder = 20;
        private const int HeadSortingOrder = 21;

        private Transform anchor;
        private float originOffset;
        private Transform headFollow;
        private Vector2 fixedDirection = Vector2.right;
        private bool lockDirection;

        private SpriteRenderer headRenderer;
        private SpriteRenderer ropeRenderer;
        private float headLength;
        private float launchAge;

        // 剛射出時從槍口的位置與大小，很快過渡到判定位置與原尺寸（槍上的勾爪約為飛行時的六成大）
        private const float LaunchBlendDuration = 0.08f;
        private const float LaunchScale = 0.6f;

        // 繩索粗細（連同花紋等比例縮放，長度不受影響）
        private const float RopeScale = 0.5f;

        /// <summary>sprites 未設定時回傳 null（維持原本無外觀的行為）。</summary>
        public static HookRopeVisual Spawn(BossController boss, Transform anchor, float originOffset)
        {
            if (boss == null || boss.HookHeadSprite == null || boss.HookRopeSprite == null) return null;

            GameObject root = new GameObject("OC_Hookshot_Visual");
            HookRopeVisual visual = root.AddComponent<HookRopeVisual>();
            visual.Build(boss.HookHeadSprite, boss.HookRopeSprite);
            visual.anchor = anchor;
            visual.originOffset = originOffset;
            return visual;
        }

        /// <summary>飛行中：勾爪尖端跟隨 HookShot，方向固定為發射方向。</summary>
        public void FollowHook(Transform hook, Vector2 launchDirection)
        {
            headFollow = hook;
            fixedDirection = launchDirection.sqrMagnitude > 0.0001f ? launchDirection.normalized : Vector2.right;
            lockDirection = true;
            UpdatePose();
        }

        /// <summary>命中後：勾爪尖端跟隨被勾中的角色，方向為老卡爾指向角色。</summary>
        public void AttachTo(Transform target)
        {
            if (this == null) return; // 已被銷毀（?. 不會檢查 Unity 的假 null）
            headFollow = target;
            lockDirection = false;
            UpdatePose();
        }

        public void Release()
        {
            if (this != null) Destroy(gameObject);
        }

        private void Build(Sprite headSprite, Sprite ropeSprite)
        {
            GameObject rope = new GameObject("Rope");
            rope.transform.SetParent(transform, false);
            ropeRenderer = rope.AddComponent<SpriteRenderer>();
            ropeRenderer.sprite = ropeSprite;
            ropeRenderer.drawMode = SpriteDrawMode.Tiled;
            ropeRenderer.tileMode = SpriteTileMode.Continuous;
            ropeRenderer.sortingOrder = RopeSortingOrder;

            GameObject head = new GameObject("Head");
            head.transform.SetParent(transform, false);
            headRenderer = head.AddComponent<SpriteRenderer>();
            headRenderer.sprite = headSprite;
            headRenderer.sortingOrder = HeadSortingOrder;
            headLength = headSprite.bounds.size.x;
        }

        private void LateUpdate()
        {
            if (anchor == null || headFollow == null)
            {
                Destroy(gameObject);
                return;
            }
            launchAge += Time.deltaTime;
            UpdatePose();
        }

        private void UpdatePose()
        {
            if (anchor == null || headFollow == null) return;

            Vector2 anchorPos = anchor.position;
            Vector2 tip = headFollow.position;
            Vector2 dir = lockDirection ? fixedDirection : (tip - anchorPos);
            if (dir.sqrMagnitude < 0.0001f) dir = fixedDirection;
            dir.Normalize();

            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            Quaternion rot = Quaternion.Euler(0f, 0f, angle);

            float blend = originOffset > 0f ? 1f : Mathf.Clamp01(launchAge / LaunchBlendDuration);
            // 槍上的勾爪會隨角色大小縮放，起始大小要一致
            float launchScale = originOffset > 0f ? 1f : LaunchScale * Mathf.Abs(anchor.lossyScale.y);
            float scale = Mathf.Lerp(launchScale, 1f, blend);
            if (blend < 1f)
            {
                // 沿著飛行方向的距離不變，只把高低差從槍口平滑拉到判定線上
                Vector2 side = new Vector2(-dir.y, dir.x);
                tip += side * (Vector2.Dot(anchorPos - tip, side) * (1f - blend));
            }

            // 勾爪：pivot 在尖端
            headRenderer.transform.SetPositionAndRotation(tip, rot);
            headRenderer.transform.localScale = new Vector3(scale, scale, 1f);
            // 往左時上下翻轉，避免勾爪倒置後掛環的明暗顛倒
            headRenderer.flipY = dir.x < 0f;

            // 繩子：從發射點拉到掛環
            Vector2 origin = anchorPos + dir * originOffset;
            Vector2 ringPos = tip - dir * (headLength * scale * (1f - RingFractionFromTail));
            Vector2 toRing = ringPos - origin;
            float ropeLength = Vector2.Dot(toRing, dir) > 0f ? toRing.magnitude : 0f;
            bool showRope = ropeLength > 0.01f;
            ropeRenderer.enabled = showRope;
            if (showRope)
            {
                // 槍口與勾爪不一定同高，繩子直接連兩端
                float ropeAngle = Mathf.Atan2(toRing.y, toRing.x) * Mathf.Rad2Deg;
                ropeRenderer.transform.SetPositionAndRotation(origin, Quaternion.Euler(0f, 0f, ropeAngle));
                ropeRenderer.transform.localScale = new Vector3(RopeScale, RopeScale, 1f);
                ropeRenderer.size = new Vector2(ropeLength / RopeScale, ropeRenderer.sprite.bounds.size.y);
            }
        }
    }
}
