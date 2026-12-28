using UnityEngine;

namespace Tether.Visual
{
    /// <summary>吊著的東西突然不見時，斷掉的鐵鍊甩動著往上收，出畫面後刪除。</summary>
    public class ChainRecoil : MonoBehaviour
    {
        private const float RetractSpeed = 13f, SwingDegrees = 5f, SwingRate = 17f;

        private float length, ceiling, swing, age, anchorX;

        /// <summary>接手這條鍊子：pivot 在鍊尾、往上鋪；ceilingY 是固定端的高度。</summary>
        public static void Release(SpriteRenderer chain, float ceilingY, float direction)
        {
            if (chain == null) return;
            chain.transform.SetParent(null, true);
            ChainRecoil recoil = chain.gameObject.AddComponent<ChainRecoil>();
            recoil.length = Mathf.Max(0.1f, chain.size.y);
            recoil.ceiling = ceilingY;
            recoil.anchorX = chain.transform.position.x;
            recoil.swing = direction < 0f ? -1f : 1f;
        }

        private void LateUpdate()
        {
            age += Time.deltaTime;
            float hang = length - RetractSpeed * age * Mathf.Clamp01(age * 4f);
            if (hang <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            // 固定端不動，鍊尾甩動；整條往上移，超出天花板的部分在畫面外
            float angle = swing * SwingDegrees * Mathf.Sin(age * SwingRate) * Mathf.Exp(-age * 2.5f) * Mathf.Deg2Rad;
            transform.SetPositionAndRotation(new Vector3(anchorX + Mathf.Sin(angle) * hang, ceiling - Mathf.Cos(angle) * hang, transform.position.z),
                                             Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg));
        }
    }
}
