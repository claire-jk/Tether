using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>
    /// 子彈的外觀：彈頭貼著子彈，碎光沿飛過的路徑留在原地（轉彎時會跟著彎）。
    /// 子彈消失時彈頭立刻不見，碎光散掉後才刪除。參數在 Assets/Effects/Resources/BulletFxSet。
    /// </summary>
    public class BulletFx : MonoBehaviour
    {
        private const string ResourceName = "BulletFxSet";
        private const int MaxShards = 24;

        private struct Shard
        {
            public Vector2 position, direction;
            public float age, side, length, width;
        }

        private readonly List<Shard> shards = new List<Shard>(MaxShards);
        private BulletFxSet set;
        private BulletFxSet.Style style;
        private QuadBatch batch;
        private Transform bullet;
        private Vector2 last;
        private float speed;
        private float travelled;
        private float nextShard;

        /// <summary>接到子彈上；沒有設定外觀時回傳 false，子彈照舊顯示原本的圖。</summary>
        public static bool Attach(Transform bullet, string styleId, float speed)
        {
            BulletFxSet set = Resources.Load<BulletFxSet>(ResourceName);
            BulletFxSet.Style style = set != null ? set.Find(styleId) : null;
            if (style == null || set.material == null) return false;

            // 不放在子彈底下：子彈有縮放，而且命中後碎光要留著
            BulletFx fx = new GameObject("BulletFx").AddComponent<BulletFx>();
            fx.set = set;
            fx.style = style;
            fx.bullet = bullet;
            fx.speed = speed;
            fx.last = new Vector2(bullet.position.x, bullet.position.y);
            fx.nextShard = style.spacing;
            fx.batch = new QuadBatch("BulletFxMesh", MaxShards + 2);
            fx.batch.View.Renderer.sharedMaterial = set.material;
            fx.Rebuild();
            fx.batch.View.Show(new Vector3(0f, 0f, bullet.position.z), Vector2.one, set.sortingOrder);
            return true;
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        private void OnDestroy() => batch?.View.Destroy();

        private void Tick(float dt)
        {
            if (batch == null || !batch.View.Alive || dt <= 0f) return;

            bool flying = bullet != null;
            float step = flying ? dt : dt * 0.45f;   // 命中後慢一點散掉，才看得到
            for (int i = shards.Count - 1; i >= 0; i--)
            {
                Shard s = shards[i];
                s.age += step;
                if (s.age >= style.life) shards.RemoveAt(i);
                else shards[i] = s;
            }

            if (flying) Emit();
            else if (shards.Count == 0)
            {
                Destroy(gameObject);
                return;
            }
            Rebuild();
        }

        private void Emit()
        {
            Vector2 now = new Vector2(bullet.position.x, bullet.position.y);
            Vector2 move = now - last;
            float distance = move.magnitude;
            if (distance < 0.0001f) return;

            Vector2 direction = move * (1f / distance);
            float end = travelled + distance;
            while (nextShard <= end)
            {
                float back = end - nextShard;   // 這一片是多久以前留下的
                float age = back / Mathf.Max(0.01f, speed);
                if (age < style.life && shards.Count < MaxShards)
                {
                    shards.Add(new Shard
                    {
                        position = now - direction * back,
                        direction = direction,
                        age = age,
                        side = Random.Range(-1f, 1f) * style.side,
                        length = style.shard.x * Random.Range(0.6f, 1.15f),
                        width = style.shard.y * Random.Range(0.7f, 1.2f),
                    });
                }
                nextShard += style.spacing;
            }
            travelled = end;
            last = now;
        }

        private void Rebuild()
        {
            batch.Clear();
            foreach (Shard s in shards)
            {
                float q = s.age / style.life;
                float length = s.length * (1f - 0.45f * q);
                float side = s.side * Mathf.Min(1f, q * 2.2f);
                // 被子彈帶著往前一小段，看起來像剝落而不是停在空中
                float ahead = 0.3f * speed * s.age * (1f - 0.3f * q) - length * 0.15f - style.head.x * 0.3f;
                Vector2 across = new Vector2(-s.direction.y, s.direction.x);
                batch.Add(s.position + s.direction * ahead + across * side, length, s.width * Mathf.Pow(1f - q, 0.8f),
                          Mathf.Atan2(s.direction.y, s.direction.x), set.shardFrame,
                          q < 0.45f ? style.trailNear : style.trailFar, Mathf.Clamp01((1f - q) * 2.2f));
            }

            if (bullet != null)
            {
                float angle = bullet.eulerAngles.z * Mathf.Deg2Rad;
                Vector2 forward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 center = new Vector2(bullet.position.x, bullet.position.y);
                float w = style.head.x, h = style.head.y;
                if (style.capsule)
                {
                    batch.Add(center, w, h, angle, set.capsuleGlass, style.inner, 1f);
                    batch.Add(center, w, h, angle, set.capsuleMetal, style.outer, 1f);
                }
                else
                {
                    w = Mathf.Min(w, 0.15f + travelled);   // 剛離開槍口時從短變長，不會蓋住槍身
                    batch.Add(center, w, h, angle, set.headFrame, style.outer, 1f);
                    batch.Add(center + forward * (w * 0.11f), w * 0.65f, h * 0.54f, angle, set.headFrame, style.inner, 1f);
                }
            }
            batch.Apply();
        }
    }
}
