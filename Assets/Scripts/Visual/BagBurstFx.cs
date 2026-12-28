using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 屍袋爆炸的瞬間（只有外觀，不做判定）：噴流先衝出，氣浪撐滿傷害範圍後從中心碎開，破片與屍塊噴飛落下。
    /// 參數在 Assets/Effects/Resources/BagBurstFxSet。
    /// </summary>
    public class BagBurstFx : MonoBehaviour
    {
        private const string ResourceName = "BagBurstFxSet";
        private const float BaseRadius = 2f;   // 參數以小屍袋的半徑為準
        private static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly Rect FullFrame = new Rect(0f, 0f, 1f, 1f);

        private struct Scrap
        {
            public BagBurstFxSet.Scraps def;
            public Rect frame;
            public Vector2 position, velocity;
            public float width, angle, spin, life;
        }

        private BagBurstFxSet set;
        private float radius;
        private float turn;
        private float age;
        private float endAge;
        private QuadBatch gas, jets, bits;
        private Scrap[] items;

        /// <summary>播放；沒有設定特效時回傳 false。</summary>
        public static bool Play(Vector3 center, float radius)
        {
            BagBurstFxSet set = Resources.Load<BagBurstFxSet>(ResourceName);
            if (set == null || set.gas.material == null || set.jets.material == null || set.scrapMaterial == null || radius <= 0f) return false;

            BagBurstFx fx = new GameObject("BagBurstFx").AddComponent<BagBurstFx>();
            fx.set = set;
            fx.radius = radius;
            fx.Build(new Vector3(center.x, center.y, 0f));
            return true;
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy()
        {
            gas?.View.Destroy();
            jets?.View.Destroy();
            bits?.View.Destroy();
        }

        private void Build(Vector3 center)
        {
            turn = Random.Range(0f, Mathf.PI * 2f);   // 每次轉個角度，連續爆炸才不會都一樣
            gas = CreateWave("BagBurstGas", set.gas, 0.03f);
            jets = CreateWave("BagBurstJets", set.jets, 0.02f);
            endAge = Mathf.Max(set.gas.fadeEnd, set.jets.fadeEnd);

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
            items = list.ToArray();
            bits = new QuadBatch("BagBurstScraps", Mathf.Max(1, items.Length * 2));
            bits.View.Renderer.sharedMaterial = set.scrapMaterial;

            Rebuild();
            gas.View.Show(center, Vector2.one, set.gasSortingOrder);
            jets.View.Show(center, Vector2.one, set.sortingOrder);
            bits.View.Show(center, Vector2.one, set.sortingOrder);
        }

        private static QuadBatch CreateWave(string name, BagBurstFxSet.Wave wave, float depth)
        {
            var batch = new QuadBatch(name, 1, depth);
            batch.View.UseInstance(wave.material);   // 溶解進度各自不同，要用副本
            batch.View.Material.SetFloat(SeedId, Random.value);
            return batch;
        }

        private void Tick(float dt)
        {
            if (gas == null || !gas.View.Alive || dt <= 0f) return;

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
            DrawWave(gas, set.gas);
            DrawWave(jets, set.jets);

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

        private void DrawWave(QuadBatch batch, BagBurstFxSet.Wave wave)
        {
            float open = Mathf.Clamp01(age / Mathf.Max(0.01f, wave.openTime));
            float size = radius * 2f * Mathf.Lerp(wave.startScale, 1f, 1f - (1f - open) * (1f - open));
            batch.Clear();
            batch.Add(new Vector2(0f, 0f), size, size, turn, FullFrame, wave.color, age < wave.fadeEnd ? wave.alpha : 0f);
            batch.Apply();
            batch.View.Material.SetFloat(DissolveId, Mathf.InverseLerp(wave.fadeStart, wave.fadeEnd, age));
        }
    }
}
