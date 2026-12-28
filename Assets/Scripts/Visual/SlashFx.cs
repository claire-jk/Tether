using UnityEngine;

namespace Tether.Visual
{
    /// <summary>一道弧形斬擊：把水平筆觸彎成弧形，前端跟著武器展開，最後從尾端破碎消失。可重複使用。</summary>
    public class SlashFx : IPooledFx
    {
        private const int Segments = 48;

        private readonly Vector3[] vertices = new Vector3[(Segments + 1) * 2];
        private readonly FxMesh view = new FxMesh("SlashFx", 0.04f);
        private RigFxSet.Slash def;
        private Vector2 scale;
        private bool released;
        private float elapsed;

        public bool Active { get; private set; }

        public SlashFx()
        {
            var uv = new Vector2[vertices.Length];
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
            view.Mesh.vertices = vertices;
            view.Mesh.uv = uv;
            view.Mesh.triangles = triangles;
        }

        public void Begin(RigFxSet.Slash slash, Vector3 foot, Vector2 rigScale)
        {
            if (!view.Alive) return;
            def = slash;
            scale = rigScale;
            Active = true;
            released = false;
            elapsed = 0f;
            BuildArc();
            view.UseInstance(slash.material);
            FxStroke.Setup(view.Material, slash.stroke, slash.color, 0f);
            view.Show(foot, scale, slash.sortingOrder);
        }

        public void Reveal(float progress, Vector3 foot)
        {
            if (!Active || !view.Alive) return;
            view.Material.SetFloat(FxStroke.Front, progress);
            if (def.followWhileRevealing) view.Place(foot, scale, 0f);
        }

        /// <summary>不再跟著動作，開始停留與消散。</summary>
        public void Release(bool completed)
        {
            if (!Active || !view.Alive) return;
            released = true;
            if (completed) view.Material.SetFloat(FxStroke.Front, 1f);
            else elapsed = def.hold;
        }

        public void Tick(float dt, Vector3 foot)
        {
            if (!Active || !released || !view.Alive) return;
            if (def.followUntilEnd) view.Place(foot, scale, 0f);
            elapsed += dt;
            float t = (elapsed - def.hold) / Mathf.Max(0.01f, def.dissolve);
            if (t >= 1f)
            {
                Active = false;
                view.Hide();
                return;
            }
            view.Material.SetFloat(FxStroke.Dissolve, Mathf.Clamp01(t));
        }

        public void Destroy()
        {
            Active = false;
            view.Destroy();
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
            view.Mesh.vertices = vertices;
            view.Mesh.RecalculateBounds();
        }
    }

    /// <summary>Tether/FX/Stroke 的參數。</summary>
    public static class FxStroke
    {
        public static readonly int Front = Shader.PropertyToID("_Front");
        public static readonly int Dissolve = Shader.PropertyToID("_Dissolve");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int Color = Shader.PropertyToID("_Color");
        private static readonly int Seed = Shader.PropertyToID("_Seed");

        public static void Setup(Material material, Texture2D image, Color color, float front)
        {
            material.SetTexture(MainTex, image);
            material.SetColor(Color, color);
            material.SetFloat(Front, front);
            material.SetFloat(Dissolve, 0f);
            material.SetFloat(Seed, Random.value);
        }
    }
}
