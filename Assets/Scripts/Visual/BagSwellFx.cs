using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 屍袋爆炸前的預警（只有外觀）：袋子越鼓越大、抖動越來越快，破口漏出氣體。
    /// 爆炸半徑越大，鼓得越多、漏得越遠。只縮放屍袋的圖，不動碰撞框。參數在 BagBurstFxSet 的 Swell。
    /// </summary>
    public class BagSwellFx : MonoBehaviour
    {
        private const string ResourceName = "BagBurstFxSet";
        private const float SmallRadius = 2f, LargeRadius = 6.2f;
        private const int MaxPuffs = 140;

        private struct Puff
        {
            public Rect frame;
            public Vector2 origin, direction;
            public float reach, width, height, angle, spin, alpha, seed, age, life;
            public bool jet;
        }

        private static readonly Dictionary<SpriteRenderer, BagSwellFx> Active = new Dictionary<SpriteRenderer, BagSwellFx>();

        private readonly List<Puff> puffs = new List<Puff>(MaxPuffs);
        private BagBurstFxSet.SwellSettings set;
        private SpriteRenderer bag;
        private Transform body;
        private Vector3 baseScale, basePosition;
        private float top;            // 圖的中心到袋口的距離（子物件座標）
        private Vector2 half;         // 還沒鼓脹時的半寬與半高（場景 unit）
        private float power;          // 0 小屍袋、1 大屍袋
        private float progress, rate;
        private float phase;
        private float[] holes;        // 每個破口的方向（弧度）
        private float[] nextPuff;
        private QuadBatch batch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active.Clear();

        /// <summary>seconds 秒後會爆。已經在鼓脹時，從目前的大小接著加速到爆炸。</summary>
        public static void Begin(SpriteRenderer bag, float radius, float seconds)
        {
            if (bag == null || seconds <= 0f) return;
            if (!Active.TryGetValue(bag, out BagSwellFx fx) || fx == null)
            {
                BagBurstFxSet source = Resources.Load<BagBurstFxSet>(ResourceName);
                if (source == null || source.gasMaterial == null) return;
                fx = new GameObject("BagSwellFx").AddComponent<BagSwellFx>();
                fx.Setup(source, bag, radius);
                Active[bag] = fx;
            }
            fx.rate = (1f - fx.progress) / seconds;
        }

        private void Setup(BagBurstFxSet source, SpriteRenderer target, float radius)
        {
            set = source.swell;
            bag = target;
            body = target.transform;
            baseScale = body.localScale;
            basePosition = body.localPosition;
            Bounds bounds = target.bounds;
            half = new Vector2(bounds.extents.x, bounds.extents.y);
            float parentScale = body.parent != null ? body.parent.lossyScale.y : 1f;
            top = half.y / Mathf.Max(0.01f, Mathf.Abs(parentScale));
            power = Mathf.InverseLerp(SmallRadius, LargeRadius, radius);

            int count = Mathf.RoundToInt(Mathf.Lerp(set.holes.x, set.holes.y, power));
            holes = new float[count];
            nextPuff = new float[count];
            float start = Random.Range(-0.4f, 0.4f);
            for (int i = 0; i < count; i++)
            {
                // 左右輪流、避開上方的袋口
                float tilt = Mathf.Lerp(-0.9f, 0.5f, count > 1 ? i / (count - 1f) : 0.5f) + start * 0.5f;
                holes[i] = i % 2 == 0 ? tilt : Mathf.PI - tilt;
            }

            batch = new QuadBatch("BagSwellGas", MaxPuffs, -0.02f, true);   // 比屍袋靠近鏡頭一點
            batch.View.Renderer.sharedMaterial = source.gasMaterial;
            batch.Apply();
            batch.View.Show(new Vector3(0f, 0f, 0f), Vector2.one, source.backSortingOrder);
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy()
        {
            batch?.View.Destroy();
            if (!ReferenceEquals(bag, null) && Active.TryGetValue(bag, out BagSwellFx fx) && ReferenceEquals(fx, this)) Active.Remove(bag);
        }

        private void Tick(float dt)
        {
            if (batch == null || !batch.View.Alive || dt <= 0f) return;

            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                Puff p = puffs[i];
                p.age += dt;
                if (p.age >= p.life) puffs.RemoveAt(i);
                else puffs[i] = p;
            }

            if (bag != null)
            {
                progress = Mathf.Min(1f, progress + rate * dt);
                Swell(dt);
                Leak(dt);
            }
            else if (puffs.Count == 0)
            {
                Destroy(gameObject);
                return;
            }
            Draw();
        }

        private void Swell(float dt)
        {
            phase += Mathf.Lerp(set.pulseRate.x, set.pulseRate.y, progress) * Mathf.PI * 2f * dt;
            float amount = Mathf.Lerp(set.amount.x, set.amount.y, power);
            float s = amount * progress * (1f + set.pulse * Mathf.Sin(phase));
            float x = 1f + s, y = 1f + s * 0.4f;   // 主要往兩側鼓
            float shake = set.shake * progress * progress * Mathf.Sin(phase * 2.7f);
            body.localScale = new Vector3(baseScale.x * x, baseScale.y * y, baseScale.z);
            // 袋口綁在鍊子上不動，往下撐大
            body.localPosition = new Vector3(basePosition.x + shake, basePosition.y - top * (y - 1f), basePosition.z);
        }

        private void Leak(float dt)
        {
            Bounds bounds = bag.bounds;
            float reach = Mathf.Lerp(set.leakReach.x, set.leakReach.y, power) * Mathf.Lerp(0.55f, 1f, progress);
            for (int i = 0; i < holes.Length; i++)
            {
                if (progress < 0.75f * i / holes.Length) continue;   // 破口一個接一個出現
                nextPuff[i] -= dt * set.leakRate * Mathf.Lerp(0.5f, 1.3f, progress);
                while (nextPuff[i] <= 0f)
                {
                    nextPuff[i] += 1f;
                    Emit(holes[i], bounds, reach);
                }
            }
        }

        private void Emit(float hole, Bounds bounds, float reach)
        {
            Vector2 origin = new Vector2(bounds.center.x + Mathf.Cos(hole) * bounds.extents.x * 0.75f,
                                         bounds.center.y + Mathf.Sin(hole) * bounds.extents.y * 0.6f);
            bool jet = Random.value < set.jetShare;
            Rect[] frames = jet ? set.jetFrames : set.gasFrames;
            if (frames.Length == 0 || puffs.Count >= MaxPuffs) return;

            float a = hole + Random.Range(-set.spread, set.spread) * Mathf.Deg2Rad;
            Rect frame = frames[Random.Range(0, frames.Length)];
            float width = reach * (jet ? Random.Range(0.45f, 0.75f) : Random.Range(set.leakWidth.x, set.leakWidth.y));
            float life = Random.Range(set.leakLife.x, set.leakLife.y);
            puffs.Add(new Puff
            {
                frame = frame,
                origin = origin,
                direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a)),
                reach = reach * Random.Range(0.6f, 1f),
                width = width,
                height = width * frame.height / Mathf.Max(0.0001f, frame.width),
                angle = jet ? a : Random.Range(0f, Mathf.PI * 2f),
                spin = jet ? 0f : Random.Range(-2.5f, 2.5f),
                alpha = Random.Range(set.leakAlpha.x, set.leakAlpha.y) * (jet ? 1.5f : 1f),
                seed = Random.value,
                life = jet ? life * 0.35f : life,
                jet = jet,
            });
        }

        private void Draw()
        {
            batch.Clear();
            foreach (Puff p in puffs)
            {
                float t = p.age / p.life;
                float push = 1f - Mathf.Exp(-p.age / 0.18f);
                float size = p.jet ? Mathf.Lerp(0.5f, 1f, push) : Mathf.Lerp(0.2f, 1f, push) * (1f + 0.4f * t);
                // 噴流的尾端貼著破口
                float forward = p.jet ? p.width * size * 0.5f + p.reach * 0.25f * push : p.reach * push;
                Vector2 position = p.origin + p.direction * forward + new Vector2(0f, p.jet ? 0f : 0.25f * t * t);
                float fade = Mathf.InverseLerp(0.1f, 1f, t);
                batch.AddGas(position, p.width * size, p.height * size, p.angle + p.spin * p.age, p.frame,
                             Color.Lerp(set.startColor, set.endColor, Mathf.Sqrt(t)), Mathf.Clamp01(p.alpha * (1f - fade * fade)), fade, p.seed);
            }
            batch.Apply();
        }
    }
}
