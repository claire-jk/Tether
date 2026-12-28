using UnityEngine;

namespace Tether.Boss
{
    /// <summary>屍袋的吊繩：從袋口的結一路接到畫面上緣外。只有表現，不具判定。</summary>
    public class BagHangRope : MonoBehaviour
    {
        private const float RopeScale = 0.5f;       // 與勾爪繩同粗細
        private const float KnotDepth = 0.3f;       // 袋口的結距離圖片上緣
        private const float ScreenTopMargin = 1f;   // 超出畫面的長度，鏡頭晃動時不露出端點
        private const float FallbackTopY = 10f;

        private SpriteRenderer bag;
        private SpriteRenderer rope;

        public static void Attach(SpriteRenderer bagRenderer, Sprite ropeSprite)
        {
            if (bagRenderer == null || ropeSprite == null) return;

            GameObject go = new GameObject("HangRope");
            go.transform.SetParent(bagRenderer.transform, false);
            BagHangRope hang = go.AddComponent<BagHangRope>();
            hang.bag = bagRenderer;
            hang.rope = go.AddComponent<SpriteRenderer>();
            hang.rope.sprite = ropeSprite;
            hang.rope.drawMode = SpriteDrawMode.Tiled;
            hang.rope.tileMode = SpriteTileMode.Continuous;
            hang.rope.sortingLayerID = bagRenderer.sortingLayerID;
            hang.rope.sortingOrder = bagRenderer.sortingOrder - 1; // 繩子藏在袋子後面
            hang.LateUpdate();
        }

        private void LateUpdate()
        {
            if (bag == null || rope == null) return;

            Camera cam = Camera.main;
            float topY = (cam != null ? cam.transform.position.y + cam.orthographicSize : FallbackTopY) + ScreenTopMargin;
            Bounds bounds = bag.bounds;
            float startY = bounds.max.y - KnotDepth;
            float length = topY - startY;
            rope.enabled = bag.enabled && length > 0f;
            if (!rope.enabled) return;

            // 繩圖是橫的、pivot 在左端，轉 90 度往上接
            transform.SetPositionAndRotation(new Vector3(bounds.center.x, startY, bag.transform.position.z), Quaternion.Euler(0f, 0f, 90f));
            Vector3 parentScale = transform.parent.lossyScale;
            transform.localScale = new Vector3(RopeScale / Mathf.Abs(parentScale.x), RopeScale / Mathf.Abs(parentScale.y), 1f);
            rope.size = new Vector2(length / RopeScale, rope.sprite.bounds.size.y);
        }
    }
}
