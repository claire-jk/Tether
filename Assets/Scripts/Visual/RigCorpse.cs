using UnityEngine;

namespace Tether.Visual
{
    /// <summary>角色物件銷毀後留下的外觀：播完倒下動作、停留、淡出，最後自行銷毀。沒有碰撞與判定。</summary>
    public class RigCorpse : MonoBehaviour
    {
        private RigAnimator rig;
        private SpriteRenderer[] parts;
        private float fadeStart;
        private float fadeDuration;
        private float elapsed;

        public void Begin(RigAnimator animator, SpriteRenderer[] renderers, float visibleSeconds, float fadeSeconds)
        {
            rig = animator;
            parts = renderers;
            fadeStart = visibleSeconds;
            fadeDuration = Mathf.Max(0.01f, fadeSeconds);
            foreach (SpriteRenderer sr in parts)
            {
                if (sr != null) sr.color = Color.white;
            }
        }

        private void Update()
        {
            if (rig == null) return;
            elapsed += Time.deltaTime;
            rig.Tick(Time.deltaTime);
            if (elapsed <= fadeStart) return;

            float alpha = 1f - (elapsed - fadeStart) / fadeDuration;
            if (alpha <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            var color = new Color(1f, 1f, 1f, alpha);
            foreach (SpriteRenderer sr in parts)
            {
                if (sr != null) sr.color = color;
            }
        }

        private void OnDestroy()
        {
            rig?.Destroy();
            rig = null;
        }
    }
}
