using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// 爆炸範圍的顯示（只有外觀，不做判定）。半徑由呼叫端傳入，跟實際判定用同一個數值。
    /// - Idle：淡淡的外圈，讓玩家先知道打破後會炸多大。
    /// - Warn：外圈變亮，內圈在預警時間內由中心填滿，填滿的瞬間爆炸。
    /// - Burst：爆炸當下整個範圍閃一下後淡出。
    /// </summary>
    public class ExplosionRangeVisual : MonoBehaviour
    {
        private const int FillOrder = 4;      // 在角色上面、半透明
        private const int RingOrder = 18;
        private const float RingWidth = 0.07f;
        private const float BurstDuration = 0.35f;

        private static readonly Color DangerColor = new Color(1f, 0.22f, 0.15f, 1f);
        private static readonly Color WeakPointColor = new Color(1f, 0.85f, 0.2f, 1f);
        private static readonly Color BurstColor = new Color(1f, 0.75f, 0.35f, 1f);
        private static readonly Dictionary<Transform, ExplosionRangeVisual> Active = new Dictionary<Transform, ExplosionRangeVisual>();
        private static readonly Dictionary<int, Sprite> RingSprites = new Dictionary<int, Sprite>();
        private static Sprite discSprite;

        private enum Mode { Idle, Warn, Burst, WeakPoint }

        private Mode mode;
        private Transform target;
        private Vector2 offset;
        private float radius;
        private float duration;
        private float age;
        private SpriteRenderer area;
        private SpriteRenderer fill;
        private SpriteRenderer ring;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active.Clear();
            RingSprites.Clear();
            discSprite = null;
        }

        /// <summary>平常的範圍提示，跟著 target；target 消失時自動移除。</summary>
        public static void Idle(Transform target, float radius) => Follow(target, radius, 0f, Mode.Idle);

        /// <summary>爆炸預警，seconds 秒後會爆。同一個 target 已有提示時會取代。</summary>
        public static void Warn(Transform target, float radius, float seconds) => Follow(target, radius, seconds, Mode.Warn);

        /// <summary>過載弱點：黃色，跟爆炸的紅色區別；seconds 為蓄力時間。</summary>
        public static void WeakPoint(Transform target, Vector2 offset, float radius, float seconds) => Follow(target, radius, seconds, Mode.WeakPoint, offset);

        /// <summary>爆炸瞬間；不需要 target。</summary>
        public static void Burst(Vector3 center, float radius)
        {
            if (radius <= 0f) return;
            ExplosionRangeVisual v = Create(radius, Mode.Burst);
            v.transform.position = new Vector3(center.x, center.y, 0f);
            v.duration = BurstDuration;
            v.Refresh();
            // 範圍越大震越強（半徑 6 左右到頂）
            Tether.Core.CameraShakeAndTilt.Shake(Mathf.Lerp(0.14f, 0.32f, radius / 6f), 0.35f);
        }

        public static void Clear(Transform target)
        {
            if (target != null && Active.TryGetValue(target, out ExplosionRangeVisual v) && v != null) Destroy(v.gameObject);
        }

        private static void Follow(Transform target, float radius, float seconds, Mode mode, Vector2 offset = default)
        {
            if (target == null || radius <= 0f) return;
            Clear(target);
            ExplosionRangeVisual v = Create(radius, mode);
            v.target = target;
            v.offset = offset;
            v.duration = Mathf.Max(0.01f, seconds);
            Active[target] = v;
            v.Refresh();
        }

        private static ExplosionRangeVisual Create(float radius, Mode mode)
        {
            // 不掛在屍袋底下：屍袋有縮放，而且爆炸後就被刪除
            var v = new GameObject("ExplosionRange").AddComponent<ExplosionRangeVisual>();
            v.radius = radius;
            v.mode = mode;
            v.area = v.AddRenderer("Area", DiscSprite(), FillOrder);
            v.fill = v.AddRenderer("Fill", DiscSprite(), FillOrder + 1);
            v.ring = v.AddRenderer("Ring", RingSprite(radius), RingOrder);
            return v;
        }

        private SpriteRenderer AddRenderer(string childName, Sprite sprite, int order)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);
            var r = child.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            return r;
        }

        private void LateUpdate()
        {
            if (mode != Mode.Burst && target == null)
            {
                Destroy(gameObject);
                return;
            }

            age += Time.deltaTime;
            if (mode == Mode.Burst && age >= duration)
            {
                Destroy(gameObject);
                return;
            }
            Refresh();
        }

        private void OnDestroy()
        {
            // target 可能已被刪除，改用自己找回登記的項目
            Transform key = null;
            bool found = false;
            foreach (KeyValuePair<Transform, ExplosionRangeVisual> pair in Active)
            {
                if (!ReferenceEquals(pair.Value, this)) continue;
                key = pair.Key;
                found = true;
                break;
            }
            if (found) Active.Remove(key);
        }

        private void Refresh()
        {
            if (target != null) transform.position = new Vector3(target.position.x + offset.x, target.position.y + offset.y, 0f);

            float t = Mathf.Clamp01(age / Mathf.Max(0.01f, duration));
            float areaScale = 1f, fillScale = 0f, areaAlpha, fillAlpha = 0f, ringAlpha;
            Color color = DangerColor;

            switch (mode)
            {
                case Mode.Idle:
                    areaAlpha = 0.04f;
                    ringAlpha = 0.3f + 0.08f * Mathf.Sin(Time.time * 3f);
                    break;
                case Mode.Warn:
                    areaAlpha = 0.16f;
                    fillScale = t;
                    fillAlpha = 0.24f;
                    ringAlpha = 0.95f;
                    break;
                case Mode.WeakPoint:
                    color = WeakPointColor;
                    areaAlpha = 0.1f;
                    fillScale = t;
                    fillAlpha = 0.22f;
                    ringAlpha = 0.75f + 0.25f * Mathf.Sin(age * 10f);
                    break;
                default:
                    color = Color.Lerp(BurstColor, DangerColor, t);
                    areaAlpha = 0.6f * (1f - t) * (1f - t);
                    ringAlpha = 1f - t;
                    break;
            }

            Apply(area, areaScale, color, areaAlpha);
            Apply(fill, fillScale, color, fillAlpha);
            Apply(ring, 1f, color, ringAlpha);
        }

        private void Apply(SpriteRenderer r, float scale, Color color, float alpha)
        {
            color.a = alpha;
            r.color = color;
            r.enabled = alpha > 0.001f && scale > 0.001f;
            // 圖的直徑是 1 unit
            float s = radius * 2f * scale;
            r.transform.localScale = new Vector3(s, s, 1f);
        }

        private static Sprite DiscSprite()
        {
            if (discSprite == null) discSprite = MakeCircle(256, 0f);
            return discSprite;
        }

        /// <summary>外圈粗細大致固定，不隨半徑等比變粗，所以每種半徑各做一張。</summary>
        private static Sprite RingSprite(float radius)
        {
            int key = Mathf.RoundToInt(radius * 20f);
            if (!RingSprites.TryGetValue(key, out Sprite sprite) || sprite == null)
            {
                sprite = MakeCircle(512, 1f - Mathf.Max(RingWidth, radius * 0.013f) / radius);
                RingSprites[key] = sprite;
            }
            return sprite;
        }

        private static Sprite MakeCircle(int size, float inner)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(half - d);
                    if (inner > 0f) a = Mathf.Min(a, Mathf.Clamp01(d - half * inner + 1f));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }
    }
}
