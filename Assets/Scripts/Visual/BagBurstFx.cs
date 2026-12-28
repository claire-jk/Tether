using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 屍袋爆炸的瞬間（只有外觀，不做判定）：噴流衝出，幾十團氣體各自往外翻滾、重疊、變淡，破片與屍塊噴飛落下。
    /// 參數在 Assets/Effects/Resources/BagBurstFxSet。
    /// </summary>
    public class BagBurstFx : MonoBehaviour
    {
        private const string ResourceName = "BagBurstFxSet";
        private const float BaseRadius = 2f;   // 數量以小屍袋的半徑為準

        private struct Puff
        {
            public BagBurstFxSet.Puffs def;
            public Rect frame;
            public Vector2 direction;
            public float width, height, reach, delay, life, angle, spin, alpha, seed;
        }

        private struct Scrap
        {
            public BagBurstFxSet.Scraps def;
            public Rect frame;
            public Vector2 position, velocity;
            public float width, angle, spin, life;
        }

        private BagBurstFxSet set;
        private float radius;
        private float age;
        private float endAge;
        private QuadBatch back, front, bits;
        private Puff[] puffs;
        private Scrap[] items;

        /// <summary>播放；沒有設定特效時回傳 false。</summary>
        public static bool Play(Vector3 center, float radius)
        {
            BagBurstFxSet set = Resources.Load<BagBurstFxSet>(ResourceName);
            if (set == null || set.gasMaterial == null || set.scrapMaterial == null || radius <= 0f) return false;

            BagBurstFx fx = new GameObject("BagBurstFx").AddComponent<BagBurstFx>();
            fx.set = set;
            fx.radius = radius;
            fx.Build(new Vector3(center.x, center.y, 0f));
            // 範圍越大震越強（半徑 6 左右到頂）
            Tether.Core.CameraShakeAndTilt.Shake(Mathf.Lerp(0.14f, 0.32f, radius / 6f), 0.35f);
            return true;
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy()
        {
            back?.View.Destroy();
            front?.View.Destroy();
            bits?.View.Destroy();
        }

        private void Build(Vector3 center)
        {
            puffs = CreatePuffs();
            items = CreateScraps();
            back = CreateGas("BagBurstGasBack");
            front = CreateGas("BagBurstGasFront");
            bits = new QuadBatch("BagBurstScraps", Mathf.Max(1, items.Length * 2));
            bits.View.Renderer.sharedMaterial = set.scrapMaterial;

            Rebuild();
            back.View.Show(center, Vector2.one, set.backSortingOrder);
            front.View.Show(center, Vector2.one, set.sortingOrder);
            bits.View.Show(center, Vector2.one, set.sortingOrder);
        }

        private QuadBatch CreateGas(string name)
        {
            var batch = new QuadBatch(name, Mathf.Max(1, puffs.Length), 0.03f, true);
            batch.View.Renderer.sharedMaterial = set.gasMaterial;
            return batch;
        }

        private Puff[] CreatePuffs()
        {
            var list = new List<Puff>();
            float bumpA = Random.Range(0f, Mathf.PI * 2f), bumpB = Random.Range(0f, Mathf.PI * 2f);
            foreach (BagBurstFxSet.Puffs def in set.gas)
            {
                if (def.frames.Length == 0) continue;
                int count = Mathf.RoundToInt(def.count * Mathf.Sqrt(radius / BaseRadius));
                float start = Random.Range(0f, Mathf.PI * 2f);
                for (int i = 0; i < count; i++)
                {
                    float a = start + (i + Random.Range(-0.45f, 0.45f)) / count * Mathf.PI * 2f;
                    Rect frame = def.frames[Random.Range(0, def.frames.Length)];
                    float width = Random.Range(def.width.x, def.width.y);
                    float height = width * frame.height / Mathf.Max(0.0001f, frame.width);   // 圖集是正方形
                    // 膨脹到最大時，外緣也不超出傷害範圍
                    float half = (def.alignOutward ? width : (width + height) * 0.5f) * 0.5f * (1f + def.swell);
                    float reach = Mathf.Min(Random.Range(def.reach.x, def.reach.y), 1f - half);
                    // 某些方向衝得比較遠，輪廓才不會是正圓
                    if (!def.alignOutward) reach *= 1f - set.uneven * (0.5f + 0.25f * Mathf.Sin(2f * a + bumpA) + 0.25f * Mathf.Sin(3f * a + bumpB));
                    reach = Mathf.Max(0f, reach);
                    float lifeScale = def.alignOutward ? 1f : Mathf.Lerp(set.centerLife, 1f, reach / 0.6f);
                    var p = new Puff
                    {
                        def = def,
                        frame = frame,
                        direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a)),
                        width = width * radius,
                        height = height * radius,
                        reach = reach * radius,
                        delay = Random.Range(0f, def.delay),
                        life = Mathf.Max(0.05f, Random.Range(def.life.x, def.life.y) * lifeScale),
                        angle = def.alignOutward ? a : Random.Range(0f, Mathf.PI * 2f),
                        spin = def.alignOutward ? 0f : Random.Range(-def.spin, def.spin) * Mathf.Deg2Rad,
                        alpha = Random.Range(def.alpha.x, def.alpha.y),
                        seed = Random.value,
                    };
                    endAge = Mathf.Max(endAge, p.delay + p.life);
                    list.Add(p);
                }
            }
            return list.ToArray();
        }

        private Scrap[] CreateScraps()
        {
            float grow = radius / BaseRadius;
            var list = new List<Scrap>();
            foreach (BagBurstFxSet.Scraps def in set.scraps)
            {
                if (def.frames.Length == 0) continue;
                int count = Mathf.RoundToInt(def.count * grow);
                float start = Random.Range(0f, Mathf.PI * 2f);
                for (int i = 0; i < count; i++)
                {
                    float a = start + (i + Random.Range(-0.4f, 0.4f)) / count * Mathf.PI * 2f;   // 平均分到四面八方
                    Vector2 direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    float life = Random.Range(def.life.x, def.life.y);
                    endAge = Mathf.Max(endAge, life);
                    list.Add(new Scrap
                    {
                        def = def,
                        frame = def.frames[i % def.frames.Length],
                        position = direction * 0.3f,
                        velocity = direction * (Random.Range(def.speed.x, def.speed.y) * Mathf.Sqrt(grow)) + new Vector2(0f, 1.5f),
                        width = Random.Range(def.width.x, def.width.y),
                        angle = Random.Range(0f, Mathf.PI * 2f),
                        spin = Random.Range(-def.spin, def.spin) * Mathf.Deg2Rad,
                        life = life,
                    });
                }
            }
            return list.ToArray();
        }

        private void Tick(float dt)
        {
            if (back == null || !back.View.Alive || dt <= 0f) return;

            age += dt;
            if (age >= endAge)
            {
                Destroy(gameObject);
                return;
            }
            for (int i = 0; i < items.Length; i++)
            {
                ref Scrap s = ref items[i];
                s.velocity.y -= s.def.gravity * dt;
                s.position += s.velocity * dt;
                s.angle += s.spin * dt;
            }
            Rebuild();
        }

        private void Rebuild()
        {
            back.Clear();
            front.Clear();
            foreach (Puff p in puffs) DrawPuff(p);
            back.Apply();
            front.Apply();

            bits.Clear();
            foreach (Scrap s in items)
            {
                float t = age / s.life;
                if (t >= 1f) continue;
                float alpha = 1f - Mathf.InverseLerp(0.7f, 1f, t);
                if (s.def.smear > 0f)
                {
                    float length = s.def.smear * (1f - t);
                    float heading = Mathf.Atan2(s.velocity.y, s.velocity.x);
                    Vector2 back = s.velocity * (length * 0.5f / Mathf.Max(0.01f, s.velocity.magnitude));
                    bits.Add(s.position - back, length, s.width * 0.45f, heading, set.smearFrame, s.def.color, alpha * 0.6f);
                }
                bits.Add(s.position, s.width, s.width * s.frame.height / Mathf.Max(0.0001f, s.frame.width), s.angle, s.frame, s.def.color, alpha);
            }
            bits.Apply();
        }

        private void DrawPuff(Puff p)
        {
            float time = age - p.delay;
            if (time < 0f || time >= p.life) return;

            BagBurstFxSet.Puffs def = p.def;
            float t = time / p.life;
            float push = 1f - Mathf.Exp(-time / Mathf.Max(0.01f, def.push));   // 高壓衝出，被空氣擋住後慢下來
            float size = Mathf.Lerp(def.startScale, 1f, push) * (1f + def.swell * t);
            float slowed = (1f - Mathf.Exp(-3f * time)) / 3f;                  // 越轉越慢
            Vector2 position = p.direction * (p.reach * push) + new Vector2(0f, def.rise * radius * t * t);

            float fade = Mathf.InverseLerp(def.fadeStart, 1f, t);
            float alpha = p.alpha * (1f - fade * fade);
            Color color = Color.Lerp(def.startColor, def.endColor, Mathf.Sqrt(t));
            (def.inFront ? front : back).AddGas(position, p.width * size, p.height * size, p.angle + p.spin * slowed,
                                               p.frame, color, alpha, fade, p.seed);
        }
    }
}
