using UnityEngine;
using UnityEngine.Rendering;

namespace Tether.Visual
{
    /// <summary>一道弧形斬擊：把水平筆觸彎成弧形，前端跟著武器展開，最後從尾端破碎消失。可重複使用。</summary>
    public class SlashFx
    {
        private const int Segments = 48;

        private static readonly int StrokeId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int FrontId = Shader.PropertyToID("_Front");
        private static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");

        private readonly Vector3[] vertices = new Vector3[(Segments + 1) * 2];
        private GameObject root;
        private Mesh mesh;
        private MeshRenderer renderer;
        private Material material;
        private Material source;
        private RigFxSet.Slash def;
        private bool released;
        private float elapsed;

        public bool Active { get; private set; }

        public static SlashFx Create()
        {
            var fx = new SlashFx();
            // 不放在角色底下：角色有 SortingGroup，而且消散時要留在原地
            fx.root = new GameObject("SlashFx");
            fx.mesh = new Mesh { name = "SlashFx" };
            fx.mesh.MarkDynamic();

            var uv = new Vector2[fx.vertices.Length];
            var triangles = new int[Segments * 6];
            for (int i = 0; i <= Segments; i++)
            {
                float u = i / (float)Segments;
                uv[i * 2] = new Vector2(u, 1f);       // 外緣
                uv[i * 2 + 1] = new Vector2(u, 0f);   // 內緣
                if (i == Segments) break;
                int v = i * 2, t = i * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 2;
                triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            fx.mesh.vertices = fx.vertices;
            fx.mesh.uv = uv;
            fx.mesh.triangles = triangles;

            fx.root.AddComponent<MeshFilter>().sharedMesh = fx.mesh;
            fx.renderer = fx.root.AddComponent<MeshRenderer>();
            fx.renderer.shadowCastingMode = ShadowCastingMode.Off;
            fx.renderer.receiveShadows = false;
            fx.root.SetActive(false);
            return fx;
        }

        public void Begin(RigFxSet.Slash slash, Vector3 foot, Vector2 scale)
        {
            if (root == null) return;   // 場景卸載中
            def = slash;
            Active = true;
            released = false;
            elapsed = 0f;

            BuildArc();
            if (material == null || source != slash.material)
            {
                if (material != null) Object.Destroy(material);
                source = slash.material;
                material = new Material(source);
                renderer.sharedMaterial = material;
            }
            material.SetTexture(StrokeId, slash.stroke);
            material.SetColor(ColorId, slash.color);
            material.SetFloat(FrontId, 0f);
            material.SetFloat(DissolveId, 0f);
            material.SetFloat(SeedId, Random.value);

            renderer.sortingOrder = slash.sortingOrder;
            root.transform.position = foot;
            root.transform.localScale = new Vector3(scale.x, scale.y, 1f);
            root.SetActive(true);
        }

        public void Reveal(float progress, Vector3 foot)
        {
            if (!Active || root == null) return;
            material.SetFloat(FrontId, progress);
            if (def.followWhileRevealing) root.transform.position = foot;
        }

        /// <summary>不再跟著動作，開始停留與消散。</summary>
        public void Release(bool completed)
        {
            if (!Active || root == null) return;
            released = true;
            if (completed) material.SetFloat(FrontId, 1f);
            else elapsed = def.hold;
        }

        public void Tick(float dt)
        {
            if (!Active || !released || root == null) return;
            elapsed += dt;
            float t = (elapsed - def.hold) / Mathf.Max(0.01f, def.dissolve);
            if (t >= 1f)
            {
                Active = false;
                root.SetActive(false);
                return;
            }
            material.SetFloat(DissolveId, Mathf.Clamp01(t));
        }

        public void Destroy()
        {
            Active = false;
            if (material != null) Object.Destroy(material);
            if (mesh != null) Object.Destroy(mesh);
            if (root != null) Object.Destroy(root);
        }

        private void BuildArc()
        {
            for (int i = 0; i <= Segments; i++)
            {
                float angle = Mathf.Lerp(def.startAngle, def.endAngle, i / (float)Segments) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                vertices[i * 2] = def.center + dir * def.outerRadius;
                vertices[i * 2 + 1] = def.center + dir * def.innerRadius;
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
        }
    }
}
