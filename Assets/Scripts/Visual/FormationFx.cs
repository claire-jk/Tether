using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 陣勢範圍的粒子（只有外觀，不做判定）。沒有邊框：粒子在外緣較密，而且整顆都不會超出判定半徑。
    /// 參數在 Assets/Effects/Resources/FormationFxSet。
    /// </summary>
    public class FormationFx : MonoBehaviour
    {
        private const string ResourceName = "FormationFxSet";

        private struct Particle
        {
            public FormationFxSet.Layer layer;
            public float width, height, alpha, life, age;
            public float radius, limit, angle, side;   // limit：中心離落點最遠多少，整顆才不會超出範圍
            public float leave;                        // 結束後第幾秒開始消失（0–1，乘上 endTime）
        }

        private FormationFxSet set;
        private FxMesh view;
        private Particle[] items;
        private Vector3[] vertices;
        private Color[] colors;
        private float age;
        private float endAge = -1f;

        /// <summary>開始播放；沒有設定這種陣勢時回傳 null。</summary>
        public static FormationFx Play(FormationEffectType type, Vector3 center, float radius)
        {
            FormationFxSet set = Resources.Load<FormationFxSet>(ResourceName);
            FormationFxSet.Formation formation = set != null ? set.Find(type) : null;
            if (formation == null || set.material == null || radius <= 0f) return null;

            FormationFx fx = new GameObject("FormationFx").AddComponent<FormationFx>();
            fx.set = set;
            fx.Build(formation, center, radius);
            return fx;
        }

        /// <summary>陣勢結束：粒子各自消失，全部消失後刪除。</summary>
        public void End()
        {
            if (endAge < 0f) endAge = 0f;
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy() => view?.Destroy();

        private void Build(FormationFxSet.Formation formation, Vector3 center, float radius)
        {
            var list = new List<Particle>();
            var uv = new List<Vector2>();
            foreach (FormationFxSet.Layer layer in formation.layers)
            {
                if (layer.frames.Length == 0) continue;
                int count = Mathf.RoundToInt(layer.density * Mathf.PI * radius * radius);
                for (int i = 0; i < count; i++)
                {
                    Rect f = layer.frames[i % layer.frames.Length];
                    float width = Random.Range(layer.width.x, layer.width.y);
                    var p = new Particle
                    {
                        layer = layer,
                        width = width,
                        height = width * f.height / Mathf.Max(0.0001f, f.width),   // 圖集是正方形
                        alpha = Random.Range(layer.alpha.x, layer.alpha.y),
                        life = Mathf.Max(0.05f, Random.Range(layer.life.x, layer.life.y)),
                        limit = Mathf.Max(0f, radius - width * 0.5f * Mathf.Sqrt(1f + f.height * f.height / Mathf.Max(0.0001f, f.width * f.width))),   // 扣掉半條對角線
                        leave = Random.value,
                    };
                    p.age = Random.value * p.life;   // 錯開，才不會同時出現與消失
                    Place(ref p);
                    list.Add(p);
                    uv.Add(new Vector2(f.xMin, f.yMin));
                    uv.Add(new Vector2(f.xMax, f.yMin));
                    uv.Add(new Vector2(f.xMin, f.yMax));
                    uv.Add(new Vector2(f.xMax, f.yMax));
                }
            }

            items = list.ToArray();
            vertices = new Vector3[items.Length * 4];
            colors = new Color[items.Length * 4];
            view = new FxMesh("FormationFxMesh", 0f);
            view.Mesh.vertices = vertices;
            view.Mesh.uv = uv.ToArray();
            view.Mesh.triangles = FxMesh.QuadTriangles(items.Length);
            view.Renderer.sharedMaterial = set.material;
            Rebuild();
            view.Show(center, Vector2.one, set.sortingOrder);
        }

        private static void Place(ref Particle p)
        {
            bool rim = Random.value < p.layer.rimShare;
            p.radius = p.limit * (rim ? Random.Range(0.86f, 1f) : Mathf.Sqrt(Random.value));   // 開根號才會平均分布
            p.angle = Random.Range(0f, Mathf.PI * 2f);
            p.side = Random.Range(-1f, 1f);
        }

        private void Tick(float dt)
        {
            if (view == null || !view.Alive || dt <= 0f) return;

            age += dt;
            if (endAge >= 0f)
            {
                endAge += dt;
                if (endAge >= set.endTime)
                {
                    Destroy(gameObject);
                    return;
                }
            }

            for (int i = 0; i < items.Length; i++)
            {
                ref Particle p = ref items[i];
                p.age += dt;
                if (p.age < p.life) continue;
                p.age %= p.life;
                Place(ref p);
            }
            Rebuild();
        }

        private void Rebuild()
        {
            float open = Mathf.Clamp01(age / Mathf.Max(0.01f, set.spreadTime));
            open = 1f - (1f - open) * (1f - open) * (1f - open);   // 一開始衝得快，接近邊緣時慢下來

            for (int i = 0; i < items.Length; i++)
            {
                Particle p = items[i];
                FormationFxSet.Layer layer = p.layer;
                float t = p.age / p.life;
                Vector2 position;
                float turn;
                if (layer.motion == FormationFxSet.Motion.Orbit)
                {
                    float a = p.angle - t * layer.orbit * Mathf.Deg2Rad;
                    position = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * p.radius;
                    turn = a - Mathf.PI * 0.5f;   // 圖朝右，轉成順時針的前進方向
                }
                else
                {
                    float sway = Mathf.Sin(t * Mathf.PI * 2f + p.angle) * 0.12f;
                    position = new Vector2(Mathf.Cos(p.angle) * p.radius + sway + p.side * layer.drift.x * t,
                                           Mathf.Sin(p.angle) * p.radius + layer.drift.y * (t - 0.5f));
                    position = Vector2.ClampMagnitude(position, p.limit);
                    turn = p.angle + p.side * layer.spin * Mathf.Deg2Rad * t;
                }
                position *= open;

                float w = p.width * 0.5f, h = p.height * 0.5f, c = Mathf.Cos(turn), s = Mathf.Sin(turn);
                vertices[i * 4] = Corner(position, -w, -h, c, s);
                vertices[i * 4 + 1] = Corner(position, w, -h, c, s);
                vertices[i * 4 + 2] = Corner(position, -w, h, c, s);
                vertices[i * 4 + 3] = Corner(position, w, h, c, s);

                Color color = layer.color.linear;   // 頂點色不會自動轉成線性
                color.a = p.alpha * Mathf.Clamp01(Mathf.Min(t * 4f, (1f - t) * 3f));
                if (endAge >= 0f)
                {
                    float end = endAge / Mathf.Max(0.01f, set.endTime);
                    color.a *= 1f - Mathf.Clamp01((end - p.leave * 0.6f) / 0.4f);
                }
                for (int k = 0; k < 4; k++) colors[i * 4 + k] = color;
            }
            view.Mesh.vertices = vertices;
            view.Mesh.colors = colors;
            view.Mesh.RecalculateBounds();
        }

        private static Vector3 Corner(Vector2 origin, float x, float y, float c, float s) =>
            new Vector3(origin.x + x * c - y * s, origin.y + x * s + y * c, 0f);
    }
}
