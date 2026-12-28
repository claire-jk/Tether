using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// 屍袋的吊鍊：從袋口一路接到畫面上緣外；屍袋消失後鐵鍊往上收出畫面。只有表現，不具判定。
    /// 不掛在屍袋底下，屍袋銷毀後才能留下來播放收回。
    /// </summary>
    public class BagHangChain : MonoBehaviour
    {
        private const float KnotDepth = 0.3f;       // 袋口的結距離圖片上緣
        private const float ScreenTopMargin = 1f;   // 超出畫面的長度，鏡頭晃動時不露出端點
        private const float FallbackTopY = 10f;
        private const float RetractSpeed = 14f;

        private SpriteRenderer bag;
        private SpriteRenderer chain;

        public static void Attach(SpriteRenderer bagRenderer, Sprite chainSprite)
        {
            if (bagRenderer == null || chainSprite == null) return;

            GameObject go = new GameObject("BagHangChain");
            BagHangChain hang = go.AddComponent<BagHangChain>();
            hang.bag = bagRenderer;
            hang.chain = go.AddComponent<SpriteRenderer>();
            hang.chain.sprite = chainSprite;
            hang.chain.drawMode = SpriteDrawMode.Tiled;
            hang.chain.tileMode = SpriteTileMode.Continuous;
            hang.chain.sortingLayerID = bagRenderer.sortingLayerID;
            hang.chain.sortingOrder = bagRenderer.sortingOrder - 1; // 鍊尾藏在袋口後面
            hang.LateUpdate();
        }

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            float topY = (cam != null ? cam.transform.position.y + cam.orthographicSize : FallbackTopY) + ScreenTopMargin;

            if (bag != null && bag.enabled && bag.gameObject.activeInHierarchy)
            {
                Bounds bounds = bag.bounds;
                transform.position = new Vector3(bounds.center.x, bounds.max.y - KnotDepth, bag.transform.position.z);
            }
            else
            {
                transform.position += Vector3.up * (RetractSpeed * Time.deltaTime);
                if (transform.position.y >= topY)
                {
                    Destroy(gameObject);
                    return;
                }
            }

            // pivot 在鍊尾，往上鋪到畫面外；鍊節花紋跟著鍊尾移動
            float length = topY - transform.position.y;
            chain.enabled = length > 0f;
            if (chain.enabled) chain.size = new Vector2(chain.sprite.bounds.size.x, length);
        }
    }
}
