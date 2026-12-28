using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>依命中的攻擊挑出規則並播放特效；用過的物件會重複使用。</summary>
    public class HitFxEmitter
    {
        private readonly HitFxSet set;
        private readonly List<StampFx> stamps = new List<StampFx>();
        private readonly List<ParticleFx> particles = new List<ParticleFx>();
        private readonly Dictionary<long, float> lastTimes = new Dictionary<long, float>();

        public HitFxEmitter(HitFxSet set)
        {
            this.set = set;
        }

        /// <param name="point">命中位置</param>
        /// <param name="groundY">目標腳下的高度；碎屑落到這裡消失</param>
        /// <returns>套用的規則；沒有符合或間隔太短時為 null</returns>
        public HitFxSet.Rule Emit(string attackId, DamageSourceType source, int targetId, Vector3 point, float groundY, Vector2 direction, float time)
        {
            int index = System.Array.FindIndex(set.rules, r => r.Matches(attackId, source));
            if (index < 0) return null;
            HitFxSet.Rule rule = set.rules[index];

            if (rule.minInterval > 0f)
            {
                long key = ((long)targetId << 8) | (uint)(index & 0xff);
                if (lastTimes.TryGetValue(key, out float last) && time - last < rule.minInterval) return null;
                if (lastTimes.Count > 64) lastTimes.Clear();
                lastTimes[key] = time;
            }

            if (direction.sqrMagnitude < 0.0001f) direction = Vector2.up;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            float side = direction.x < 0f ? -1f : 1f;

            foreach (RigFxSet.Stamp def in rule.stamps)
            {
                if (def.material != null && def.image != null) RigFxPlayer.Rent(stamps).Begin(def, point, Vector2.one, angle);
            }
            foreach (RigFxSet.Particles def in rule.particles)
            {
                if (def.material == null || def.count <= 0 || def.frames.Length == 0) continue;
                var foot = new Vector3(point.x, groundY, point.z);
                RigFxPlayer.Rent(particles).Begin(def, foot, new Vector2(def.directional ? 1f : side, 1f), new Vector2(0f, point.y - groundY), angle * Mathf.Deg2Rad);
            }
            return rule;
        }

        public void Tick(float dt)
        {
            foreach (StampFx fx in stamps) fx.Tick(dt, null, Vector3.zero, Vector2.one, null);
            foreach (ParticleFx fx in particles) fx.Tick(dt);
        }

        public void Destroy()
        {
            foreach (StampFx fx in stamps) fx.Destroy();
            foreach (ParticleFx fx in particles) fx.Destroy();
            stamps.Clear();
            particles.Clear();
        }
    }
}
