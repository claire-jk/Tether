using System.Collections.Generic;
using Tether.Boss;
using UnityEngine;

namespace Tether.Core
{
    /// <summary>
    /// 圓形前景物件（場地右下的鋸片）：角色靠近時變淡，離開後恢復，避免擋住戰鬥。
    /// 判定對象是佩妮洛普、諾拉、老卡爾與小怪；子彈與場地物件不會觸發。
    /// 判定範圍 = Sprite 半徑 + margin，圓心是物件的樞紐，所以物件旋轉也不受影響。
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class ForegroundFade : MonoBehaviour
    {
        [Tooltip("角色靠近時的透明度（0 = 完全看不見，1 = 不變淡）")]
        [SerializeField, Range(0f, 1f)] private float fadedAlpha = 0.3f;
        [Tooltip("離物件邊緣多近就開始變淡（world unit）")]
        [SerializeField] private float margin = 0.6f;
        [Tooltip("變淡所需秒數")]
        [SerializeField] private float fadeOutTime = 0.15f;
        [Tooltip("恢復所需秒數")]
        [SerializeField] private float fadeInTime = 0.4f;

        private readonly List<Collider2D> hits = new List<Collider2D>();
        private SpriteRenderer sr;
        private ContactFilter2D filter;
        private float baseAlpha;
        private bool characterNear;

        private float Radius
        {
            get
            {
                if (sr == null || sr.sprite == null) return margin;
                return sr.sprite.bounds.extents.x * Mathf.Abs(transform.lossyScale.x) + margin;
            }
        }

        private void Awake()
        {
            sr = GetComponent<SpriteRenderer>();
            baseAlpha = sr.color.a;
            // 諾拉的碰撞體是觸發器，要一併納入
            filter = new ContactFilter2D { useTriggers = true };
        }

        private void FixedUpdate()
        {
            characterNear = false;
            Physics2D.OverlapCircle(transform.position, Radius, filter, hits);
            for (int i = 0; i < hits.Count; i++)
            {
                if (!IsCharacter(hits[i])) continue;
                characterNear = true;
                break;
            }
        }

        private void Update()
        {
            Color c = sr.color;
            float target = characterNear ? baseAlpha * fadedAlpha : baseAlpha;
            if (Mathf.Approximately(c.a, target)) return;

            float duration = Mathf.Max(characterNear ? fadeOutTime : fadeInTime, 0.0001f);
            float range = baseAlpha * (1f - fadedAlpha);
            c.a = Mathf.MoveTowards(c.a, target, range / duration * Time.deltaTime);
            sr.color = c;
        }

        private static bool IsCharacter(Collider2D col)
        {
            return col.GetComponentInParent<PlayerController>() != null
                || col.GetComponentInParent<PartnerController>() != null
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<MinionController>() != null;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (sr == null) sr = GetComponent<SpriteRenderer>();
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, Radius);
        }
#endif
    }
}
