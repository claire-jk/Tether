using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// 死亡之勾瞄準線（B1.7 美術需求，暫代用的程式繪製版本）。只有表現，不具判定。
    /// 瞄準期間：細紅線跟隨操控角色。鎖定瞬間：線變粗、變不透明並停止跟隨，讓玩家看出方向已固定。
    /// 長度為勾爪射程，從發射點畫出。
    /// </summary>
    public class HookAimLine : MonoBehaviour
    {
        private static readonly Color AimColor = new Color(1f, 0.15f, 0.15f, 0.55f);
        private static readonly Color LockedColor = new Color(1f, 0.1f, 0.1f, 1f);
        private const float AimWidth = 0.04f;
        private const float LockedWidth = 0.08f;
        private const int SortingOrder = 19;

        private static Sprite pixelSprite;

        private Transform anchor;
        private float originOffset;
        private float length;
        private Vector2 direction = Vector2.right;
        private bool locked;
        private SpriteRenderer lineRenderer;

        public static HookAimLine Spawn(Transform anchor, float originOffset, float length)
        {
            if (anchor == null) return null;
            GameObject obj = new GameObject("OC_Hookshot_AimLine");
            HookAimLine line = obj.AddComponent<HookAimLine>();
            line.anchor = anchor;
            line.originOffset = originOffset;
            line.length = Mathf.Max(0.1f, length);

            GameObject quad = new GameObject("Line");
            quad.transform.SetParent(obj.transform, false);
            line.lineRenderer = quad.AddComponent<SpriteRenderer>();
            line.lineRenderer.sprite = GetPixelSprite();
            line.lineRenderer.sortingOrder = SortingOrder;
            line.ApplyStyle();
            return line;
        }

        /// <summary>每幀由施放者呼叫：瞄準方向，以及是否已進入鎖定。鎖定後不再接受新方向。</summary>
        public void SetAim(Vector2 dir, bool isLocked)
        {
            if (this == null) return;
            if (!locked && dir.sqrMagnitude > 0.0001f)
            {
                direction = dir.normalized;
            }
            if (isLocked && !locked)
            {
                locked = true;
                ApplyStyle();
            }
            UpdatePose();
        }

        public void Release()
        {
            if (this != null) Destroy(gameObject);
        }

        private void LateUpdate()
        {
            if (anchor == null)
            {
                Destroy(gameObject);
                return;
            }
            UpdatePose();
        }

        private void ApplyStyle()
        {
            lineRenderer.color = locked ? LockedColor : AimColor;
        }

        private void UpdatePose()
        {
            if (anchor == null || lineRenderer == null) return;

            Vector2 origin = (Vector2)anchor.position + direction * originOffset;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            Transform t = lineRenderer.transform;
            t.SetPositionAndRotation(origin + direction * (length * 0.5f), Quaternion.Euler(0f, 0f, angle));
            t.localScale = new Vector3(length, locked ? LockedWidth : AimWidth, 1f);
        }

        private static Sprite GetPixelSprite()
        {
            if (pixelSprite == null)
            {
                Texture2D tex = Texture2D.whiteTexture;
                pixelSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
            }
            return pixelSprite;
        }
    }
}
