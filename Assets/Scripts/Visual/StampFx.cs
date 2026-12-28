using UnityEngine;

namespace Tether.Visual
{
    /// <summary>單張圖的瞬間特效：從基準點快速放大，停留後破碎消失。可重複使用。</summary>
    public class StampFx : IPooledFx
    {
        private readonly Vector3[] vertices = new Vector3[4];
        private readonly FxMesh view = new FxMesh("StampFx", 0.04f);
        private RigFxSet.Stamp def;
        private Vector3 origin;
        private Vector2 scale;
        private float elapsed;
        private float baseAngle;

        public bool Active { get; private set; }

        public StampFx()
        {
            view.Mesh.vertices = vertices;
            view.Mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            view.Mesh.triangles = FxMesh.QuadTriangles(1);
        }

        public void Begin(RigFxSet.Stamp stamp, Vector3 foot, Vector2 rigScale, float direction = 0f)
        {
            if (!view.Alive) return;
            def = stamp;
            scale = rigScale;
            origin = foot + new Vector3(def.position.x * scale.x, def.position.y * scale.y, 0f);
            elapsed = 0f;
            Active = true;
            baseAngle = direction + def.angle + Random.Range(-def.angleJitter, def.angleJitter);

            float left = -def.pivot.x * def.size.x, bottom = -def.pivot.y * def.size.y;
            vertices[0] = new Vector3(left, bottom);
            vertices[1] = new Vector3(left + def.size.x, bottom);
            vertices[2] = new Vector3(left, bottom + def.size.y);
            vertices[3] = new Vector3(left + def.size.x, bottom + def.size.y);
            view.Mesh.vertices = vertices;
            view.Mesh.RecalculateBounds();

            view.UseInstance(def.material);
            FxStroke.Setup(view.Material, def.image, def.color, 1f);
            view.Show(origin, scale * def.startScale, def.sortingOrder);   // 角度由同一格的 Tick 套用
        }

        public void Tick(float dt, string clip, Vector3 foot, Vector2 rigScale, Transform muzzle)
        {
            if (!Active || !view.Alive) return;

            // 跟著角色的特效不能比招式活得久
            if ((def.followBody || def.followMuzzle) && clip != def.clip) elapsed = Mathf.Max(elapsed, def.expand + def.hold);

            float grow = def.expand > 0f ? Mathf.Clamp01(elapsed / def.expand) : 1f;
            grow = 1f - (1f - grow) * (1f - grow);   // 先快後慢
            Vector2 size = Vector2.Lerp(def.startScale, Vector2.one, grow);
            float angle = scale.x < 0f ? -baseAngle : baseAngle;
            if (def.followBody)
            {
                scale = rigScale;
                origin = foot + new Vector3(def.position.x * scale.x, def.position.y * scale.y, 0f);
            }
            if (def.followMuzzle && muzzle != null)
            {
                scale = rigScale;
                origin = new Vector3(muzzle.position.x, muzzle.position.y, foot.z);
                var aim = new Vector2(foot.x + def.aimPoint.x * scale.x, foot.y + def.aimPoint.y * scale.y);
                // 面向左時圖已經用負的 x 縮放翻面，角度以角色前方為準再鏡像
                float side = scale.x < 0f ? -1f : 1f;
                angle = Mathf.Atan2(aim.y - origin.y, Mathf.Max(0.1f, (aim.x - origin.x) * side)) * Mathf.Rad2Deg * side;
            }
            view.Place(origin, new Vector2(scale.x * size.x, scale.y * size.y), angle);

            float fade = (elapsed - def.expand - def.hold) / Mathf.Max(0.01f, def.dissolve);
            if (fade >= 1f)
            {
                Active = false;
                view.Hide();
                return;
            }
            view.Material.SetFloat(FxStroke.Dissolve, Mathf.Clamp01(fade));
            elapsed += dt;   // 最後才加，出現的那一格一定是起始大小
        }

        public void Destroy()
        {
            Active = false;
            view.Destroy();
        }
    }
}
