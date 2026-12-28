using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Tether.Visual
{
    /// <summary>
    /// 把一張圖切成不規則碎片：順著撞擊方向飛出，落地彈一下、停在地上，再淡掉。只有外觀，沒有碰撞。
    /// 每次切法都不同；越靠近撞擊點切得越碎、飛得越快。
    /// </summary>
    public class ShatterFx : MonoBehaviour
    {
        [Serializable]
        public class Settings
        {
            [Tooltip("圖裡實際有東西的範圍（0–1，左下為原點），各自切開；圖有大片透明時要設，碎片才會貼著地面")]
            public Rect[] regions = { new Rect(0f, 0f, 1f, 1f) };
            [Tooltip("大約切成幾片")]
            [Range(4, 40)] public int pieces = 24;
            [Tooltip("撞擊點附近往前飛的速度（最小, 最大）")]
            public Vector2 speed = new Vector2(7f, 15f);
            [Tooltip("撞擊點附近往上飛的速度（最小, 最大）")]
            public Vector2 lift = new Vector2(1f, 7f);
            [Tooltip("離撞擊點多遠（unit）時，力道只剩一半")]
            public float falloff = 2.2f;
            public float gravity = 26f;
            [Tooltip("每秒最多轉幾度；小片轉得比較快")]
            public float spin = 420f;
            [Tooltip("落地後反彈的比例")]
            [Range(0f, 0.8f)] public float bounce = 0.28f;
            [Tooltip("留在場上的秒數（最小, 最大），含最後淡掉的時間")]
            public Vector2 life = new Vector2(1.5f, 2.2f);
            public float fadeTime = 0.45f;
        }

        private struct Piece
        {
            public int first, count;      // 在頂點陣列中的範圍
            public Vector2 position, velocity;
            public float angle, spin, age, life, radius;
            public bool resting;
        }

        private Settings set;
        private FxMesh view;
        private Piece[] pieces;
        private Vector2[] local;          // 各碎片以自己的中心為原點
        private Vector3[] vertices;
        private Color[] colors;
        private float ground, left, right;

        /// <param name="source">要打碎的圖，讀取目前的位置與翻面</param>
        /// <param name="contact">撞擊點</param>
        /// <param name="direction">碎片往哪邊飛，正數為右</param>
        /// <param name="material">Tether/FX/Sprite 的材質，會複製一份換上這張圖</param>
        public static void Play(SpriteRenderer source, Material material, Settings settings, Vector2 contact, float direction, float groundY, float leftX, float rightX)
        {
            if (source == null || source.sprite == null || material == null) return;
            ShatterFx fx = new GameObject("ShatterFx").AddComponent<ShatterFx>();
            fx.set = settings;
            fx.ground = groundY;
            fx.left = leftX;
            fx.right = rightX;
            fx.Build(source, material, contact, direction < 0f ? -1f : 1f);
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy() => view?.Destroy();

        private void Build(SpriteRenderer source, Material material, Vector2 contact, float direction)
        {
            Sprite sprite = source.sprite;
            // 用整張圖的範圍，不用 sprite.bounds：它可能已經裁掉透明邊
            Rect rect = sprite.rect;
            float unit = 1f / sprite.pixelsPerUnit;
            Vector2 min = sprite.pivot * -unit, size = new Vector2(rect.width, rect.height) * unit;
            Matrix4x4 toWorld = source.transform.localToWorldMatrix;
            Vector3 hit = source.transform.InverseTransformPoint(new Vector3(contact.x, contact.y, source.transform.position.z));

            var cells = new List<List<Vector2>>();
            float total = 0f;
            foreach (Rect r in set.regions) total += r.width * r.height;
            foreach (Rect r in set.regions)
            {
                Vector2 corner = new Vector2(min.x + r.x * size.x, min.y + r.y * size.y), extent = new Vector2(r.width * size.x, r.height * size.y);
                int count = Mathf.Max(2, Mathf.RoundToInt(set.pieces * r.width * r.height / total));
                // 切點：一半由下往上平均分，才不會留下一整條；另一半集中在撞擊點附近，那一帶碎得比較細
                var seeds = new List<Vector2>();
                for (int i = 0; i < count; i++)
                {
                    Vector2 seed = new Vector2(corner.x + extent.x * Random.value, corner.y + extent.y * (i + Random.value) / count);
                    if (i % 3 == 0) seed.y = Mathf.Clamp(hit.y + Random.Range(-0.2f, 0.2f) * size.y, corner.y, corner.y + extent.y);
                    seeds.Add(seed);
                }
                for (int i = 0; i < seeds.Count; i++) cells.Add(Cell(seeds, i, corner, extent));
            }

            float tw = sprite.texture.width, th = sprite.texture.height;
            var points = new List<Vector2>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var list = new List<Piece>();
            foreach (List<Vector2> cell in cells)
            {
                if (cell.Count < 3) continue;

                Vector2 center = new Vector2(0f, 0f);
                var world = new Vector2[cell.Count];
                for (int k = 0; k < cell.Count; k++)
                {
                    Vector3 w = toWorld.MultiplyPoint3x4(new Vector3(cell[k].x, cell[k].y, 0f));
                    world[k] = new Vector2(w.x, w.y);
                    center += world[k] * (1f / cell.Count);
                }
                float radius = 0f;
                int first = points.Count;
                for (int k = 0; k < cell.Count; k++)
                {
                    points.Add(world[k] - center);
                    radius = Mathf.Max(radius, (world[k] - center).magnitude);
                    uv.Add(new Vector2((rect.x + (cell[k].x - min.x) / size.x * rect.width) / tw,
                                       (rect.y + (cell[k].y - min.y) / size.y * rect.height) / th));
                    if (k >= 2)
                    {
                        triangles.Add(first);
                        triangles.Add(first + k - 1);
                        triangles.Add(first + k);
                    }
                }

                float force = 1f / (1f + (center - contact).magnitude / Mathf.Max(0.01f, set.falloff));
                float spin = set.spin * Random.Range(0.3f, 1f) * Mathf.Clamp01(0.9f / Mathf.Max(0.3f, radius)) * -direction;
                list.Add(new Piece
                {
                    first = first,
                    count = cell.Count,
                    position = center + new Vector2(direction * 0.04f, 0f) + (center - contact) * 0.03f,   // 頓幀時先看得到裂縫
                    velocity = new Vector2(direction * Random.Range(set.speed.x, set.speed.y) * force,
                                           Random.Range(set.lift.x, set.lift.y) * force),
                    spin = (Random.value < 0.2f ? -spin : spin) * Mathf.Deg2Rad,
                    radius = radius,
                    life = Random.Range(set.life.x, set.life.y),
                });
            }

            pieces = list.ToArray();
            local = points.ToArray();
            vertices = new Vector3[local.Length];
            colors = new Color[local.Length];
            view = new FxMesh("ShatterFxMesh", 0f);
            view.Mesh.vertices = vertices;
            view.Mesh.uv = uv.ToArray();
            view.Mesh.triangles = triangles.ToArray();
            view.UseInstance(material);
            view.Material.mainTexture = sprite.texture;
            Rebuild();
            view.Show(new Vector3(0f, 0f, source.transform.position.z), Vector2.one, source.sortingOrder);
        }

        /// <summary>離第 index 個切點最近的那塊範圍（凸多邊形）：從整張圖開始，逐一切掉靠近其他切點的一側。</summary>
        private static List<Vector2> Cell(List<Vector2> seeds, int index, Vector2 min, Vector2 size)
        {
            var cell = new List<Vector2>
            {
                min, new Vector2(min.x, min.y + size.y), new Vector2(min.x + size.x, min.y + size.y), new Vector2(min.x + size.x, min.y)
            };
            Vector2 self = seeds[index];
            for (int i = 0; i < seeds.Count && cell.Count >= 3; i++)
            {
                if (i == index) continue;
                Vector2 normal = seeds[i] - self, middle = (seeds[i] + self) * 0.5f;
                var next = new List<Vector2>();
                for (int k = 0; k < cell.Count; k++)
                {
                    Vector2 a = cell[k], b = cell[(k + 1) % cell.Count];
                    float da = Vector2.Dot(a - middle, normal), db = Vector2.Dot(b - middle, normal);
                    if (da <= 0f) next.Add(a);
                    if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) next.Add(a + (b - a) * (da / (da - db)));
                }
                cell = next;
            }
            return cell;
        }

        private void Tick(float dt)
        {
            if (view == null || !view.Alive || dt <= 0f) return;

            bool any = false;
            for (int i = 0; i < pieces.Length; i++)
            {
                ref Piece p = ref pieces[i];
                p.age += dt;
                if (p.age >= p.life) continue;
                any = true;
                if (p.resting) continue;

                p.velocity.y -= set.gravity * dt;
                p.position += p.velocity * dt;
                p.angle += p.spin * dt;
                if ((p.position.x < left && p.velocity.x < 0f) || (p.position.x > right && p.velocity.x > 0f)) p.velocity.x *= -0.3f;

                float low = Lowest(p, out float touchLeft, out float touchRight);
                float sink = ground - (p.position.y + low);
                if (sink < 0f) continue;
                p.position.y += sink;
                if (p.velocity.y < -2.5f)
                {
                    p.velocity = new Vector2(p.velocity.x * 0.6f, -p.velocity.y * set.bounce);
                    p.spin *= 0.5f;
                    continue;
                }

                // 停在地上：重心不在支撐點上方就繼續倒，直到有一邊貼平
                p.velocity.y = 0f;
                p.velocity.x *= Mathf.Exp(-7f * dt);
                if (touchLeft <= 0f && touchRight >= 0f)
                {
                    p.resting = Mathf.Abs(p.velocity.x) < 0.1f;
                    p.spin = 0f;
                    continue;
                }
                float lean = touchLeft > 0f ? touchLeft : touchRight;
                p.spin = p.spin * Mathf.Exp(-2f * dt) + lean * set.gravity / Mathf.Max(0.02f, p.radius * p.radius * 1.3f) * dt;
            }

            if (!any)
            {
                Destroy(gameObject);
                return;
            }
            Rebuild();
        }

        /// <summary>最低點相對中心的高度，以及碰到地面的左右範圍（相對中心的 x）。</summary>
        private float Lowest(in Piece p, out float touchLeft, out float touchRight)
        {
            float c = Mathf.Cos(p.angle), s = Mathf.Sin(p.angle), low = float.MaxValue;
            for (int k = p.first; k < p.first + p.count; k++) low = Mathf.Min(low, local[k].x * s + local[k].y * c);

            touchLeft = float.MaxValue;
            touchRight = float.MinValue;
            float slack = p.radius * 0.06f;
            for (int k = p.first; k < p.first + p.count; k++)
            {
                if (local[k].x * s + local[k].y * c > low + slack) continue;
                float x = local[k].x * c - local[k].y * s;
                touchLeft = Mathf.Min(touchLeft, x);
                touchRight = Mathf.Max(touchRight, x);
            }
            return low;
        }

        private void Rebuild()
        {
            foreach (Piece p in pieces)
            {
                float c = Mathf.Cos(p.angle), s = Mathf.Sin(p.angle);
                Color color = Color.white;
                color.a = Mathf.Clamp01((p.life - p.age) / Mathf.Max(0.01f, set.fadeTime));
                for (int k = p.first; k < p.first + p.count; k++)
                {
                    vertices[k] = new Vector3(p.position.x + local[k].x * c - local[k].y * s, p.position.y + local[k].x * s + local[k].y * c, 0f);
                    colors[k] = color;
                }
            }
            view.Mesh.vertices = vertices;
            view.Mesh.colors = colors;
            view.Mesh.RecalculateBounds();
        }
    }
}
