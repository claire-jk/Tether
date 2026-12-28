using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 一群一次噴出的小圖（煙塵、碎石、殘留氣流），整群只有一個網格。可重複使用。
    /// 不用 ParticleSystem：煙塵要依飛行方向翻面，煙塵與碎石也能共用同一張圖集與材質。
    /// </summary>
    public class ParticleFx : IPooledFx
    {
        private struct Particle
        {
            public Vector2 position;
            public Vector2 velocity;
            public float angle, spin;
            public float width, height;
            public float age, life;
            public bool mirror;
        }

        private readonly FxMesh view = new FxMesh("ParticleFx", 0.06f);
        private RigFxSet.Particles def;
        private Particle[] items = new Particle[0];
        private Vector3[] vertices;
        private Color[] colors;
        private Vector2[] uv;

        public bool Active { get; private set; }

        /// <param name="direction">受力方向（弧度），只有勾 directional 的會用到</param>
        public void Begin(RigFxSet.Particles particles, Vector3 foot, Vector2 scale, Vector2 offset = default, float direction = 0f)
        {
            if (!view.Alive) return;
            float turnCos = Mathf.Cos(direction), turnSin = Mathf.Sin(direction);
            def = particles;
            Active = true;
            if (items.Length != def.count) Allocate(def.count);

            for (int i = 0; i < items.Length; i++)
            {
                Rect frame = def.frames[i % def.frames.Length];
                float side = def.bothSides && i % 2 == 1 ? -1f : 1f;
                float width = Random.Range(def.width.x, def.width.y);
                items[i] = new Particle
                {
                    position = def.position + offset + new Vector2(Random.Range(-def.spread.x, def.spread.x), Random.Range(-def.spread.y, def.spread.y)),
                    velocity = new Vector2(side * Random.Range(def.speedMin.x, def.speedMax.x), Random.Range(def.speedMin.y, def.speedMax.y)),
                    angle = Random.Range(-def.angle, def.angle),
                    spin = Random.Range(-def.spin, def.spin),
                    width = width,
                    height = width * frame.height / Mathf.Max(0.0001f, frame.width),   // 圖集是正方形
                    life = Mathf.Max(0.02f, Random.Range(def.life.x, def.life.y)),
                    mirror = def.mirrorByDirection && side < 0f,
                };

                if (def.directional)
                {
                    items[i].velocity = Turn(items[i].velocity, turnCos, turnSin);
                    items[i].position = offset + Turn(items[i].position - offset, turnCos, turnSin);
                }

                float x0 = items[i].mirror ? frame.xMax : frame.xMin, x1 = items[i].mirror ? frame.xMin : frame.xMax;
                uv[i * 4] = new Vector2(x0, frame.yMin);
                uv[i * 4 + 1] = new Vector2(x1, frame.yMin);
                uv[i * 4 + 2] = new Vector2(x0, frame.yMax);
                uv[i * 4 + 3] = new Vector2(x1, frame.yMax);
            }

            view.Mesh.uv = uv;
            view.Renderer.sharedMaterial = def.material;
            Rebuild();
            view.Show(foot, scale, def.sortingOrder);
        }

        public void Tick(float dt)
        {
            if (!Active || !view.Alive || dt <= 0f) return;

            bool any = false;
            float damping = Mathf.Exp(-def.drag * dt);
            for (int i = 0; i < items.Length; i++)
            {
                ref Particle p = ref items[i];
                p.age += dt;
                if (p.age >= p.life) continue;
                any = true;
                p.velocity.y -= def.gravity * dt;
                p.velocity *= damping;
                p.position += p.velocity * dt;
                p.angle += p.spin * dt;
                // 有重力的（碎石）碰到地面就消失，不會掉進地板裡
                if (def.gravity > 0f && p.position.y <= 0f && p.velocity.y < 0f) p.age = p.life;
            }

            if (!any)
            {
                Active = false;
                view.Hide();
                return;
            }
            Rebuild();
        }

        public void Destroy()
        {
            Active = false;
            view.Destroy();
        }

        private void Allocate(int count)
        {
            items = new Particle[count];
            vertices = new Vector3[count * 4];
            colors = new Color[count * 4];
            uv = new Vector2[count * 4];
            view.Mesh.Clear();
            view.Mesh.vertices = vertices;
            view.Mesh.triangles = FxMesh.QuadTriangles(count);
        }

        private void Rebuild()
        {
            for (int i = 0; i < items.Length; i++)
            {
                Particle p = items[i];
                float t = Mathf.Clamp01(p.age / p.life);
                float size = p.age >= p.life ? 0f : Mathf.Lerp(1f, def.growth, 1f - (1f - t) * (1f - t));
                float w = p.width * size * 0.5f, h = p.height * size;
                float bottom = def.pivotAtBottom ? 0f : -h * 0.5f, top = bottom + h;
                float a = def.directional ? Mathf.Atan2(p.velocity.y, p.velocity.x) : p.angle * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
                vertices[i * 4] = Corner(p.position, -w, bottom, c, s);
                vertices[i * 4 + 1] = Corner(p.position, w, bottom, c, s);
                vertices[i * 4 + 2] = Corner(p.position, -w, top, c, s);
                vertices[i * 4 + 3] = Corner(p.position, w, top, c, s);

                Color color = def.color.linear;   // 頂點色不會自動轉成線性
                color.a *= 1f - Mathf.InverseLerp(def.fadeStart, 1f, t);
                for (int k = 0; k < 4; k++) colors[i * 4 + k] = color;
            }
            view.Mesh.vertices = vertices;
            view.Mesh.colors = colors;
            view.Mesh.RecalculateBounds();
        }

        private static Vector2 Turn(Vector2 v, float c, float s) => new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);

        private static Vector3 Corner(Vector2 origin, float x, float y, float c, float s) =>
            new Vector3(origin.x + x * c - y * s, origin.y + x * s + y * c, 0f);
    }
}
