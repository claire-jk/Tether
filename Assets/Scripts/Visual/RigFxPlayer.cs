using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>依角色目前的動作與時間播放 RigFxSet 裡的特效。由 RigVisual 建立並每格更新。</summary>
    public class RigFxPlayer
    {
        // 掉格時觸發點可能被跳過，超過這麼久以內仍補播
        private const float LateSpawnWindow = 0.1f;
        // 同一個動作倒回超過這麼多，才算重新出招；更小的是程式在校正時間
        private const float RestartThreshold = 0.1f;

        private readonly RigFxSet set;
        private readonly Transform muzzle;
        private readonly Func<Vector2, bool> hasGround;
        private readonly bool[] slashPlayed;
        private readonly bool[] stampPlayed;
        private readonly bool[] particlesPlayed;
        private readonly SlashFx[] revealing;
        // 用過的特效物件留著重複使用，戰鬥中不會一直建立與刪除
        private readonly List<SlashFx> slashPool = new List<SlashFx>();
        private readonly List<StampFx> stampPool = new List<StampFx>();
        private readonly List<ParticleFx> particlePool = new List<ParticleFx>();
        private string lastClip;
        private float lastTime;

        public RigFxPlayer(RigFxSet set, Transform muzzle, Func<Vector2, bool> hasGround)
        {
            this.set = set;
            this.muzzle = muzzle;
            this.hasGround = hasGround;
            slashPlayed = new bool[set.slashes.Length];
            stampPlayed = new bool[set.stamps.Length];
            particlesPlayed = new bool[set.particles.Length];
            revealing = new SlashFx[set.slashes.Length];
        }

        /// <summary>在 LateUpdate 呼叫：這時動作時間與角色位置都已經是這一格的結果。</summary>
        public void Tick(RigAnimator rig, Vector3 foot, Vector2 scale, bool visible, float dt)
        {
            string clip = rig.Current;
            float time = rig.Time;
            bool restarted = clip != lastClip || time < lastTime - RestartThreshold;
            lastClip = clip;
            lastTime = time;

            for (int i = 0; i < slashPlayed.Length && i < set.slashes.Length; i++)
            {
                RigFxSet.Slash def = set.slashes[i];
                bool playing = clip == def.clip;
                if (restarted) StopRevealing(i, false);
                if (Triggered(slashPlayed, i, playing, restarted, time, def.startTime, def.endTime) && visible
                    && def.material != null && def.stroke != null)
                {
                    revealing[i] = Rent(slashPool);
                    revealing[i].Begin(def, foot, scale);
                }

                if (revealing[i] == null) continue;
                if (playing && time < def.endTime) revealing[i].Reveal(def.ProgressAt(time), foot);
                else StopRevealing(i, playing);   // 正常揮完就補滿；被打斷則從目前長度直接消散
            }

            for (int i = 0; i < stampPlayed.Length && i < set.stamps.Length; i++)
            {
                RigFxSet.Stamp def = set.stamps[i];
                if (!Triggered(stampPlayed, i, clip == def.clip, restarted, time, def.startTime, def.startTime)) continue;
                if (!visible || def.material == null || def.image == null) continue;
                if (def.requireGround && !hasGround(ToWorld(def.position, foot, scale))) continue;
                Rent(stampPool).Begin(def, foot, scale);
            }

            for (int i = 0; i < particlesPlayed.Length && i < set.particles.Length; i++)
            {
                RigFxSet.Particles def = set.particles[i];
                if (!Triggered(particlesPlayed, i, clip == def.clip, restarted, time, def.startTime, def.startTime)) continue;
                if (!visible || def.material == null || def.count <= 0 || def.frames.Length == 0) continue;
                if (def.requireGround && !hasGround(ToWorld(def.position, foot, scale))) continue;
                Rent(particlePool).Begin(def, foot, scale);
            }

            foreach (SlashFx fx in slashPool) fx.Tick(dt, foot);
            foreach (StampFx fx in stampPool) fx.Tick(dt, clip, foot, scale, muzzle);
            foreach (ParticleFx fx in particlePool) fx.Tick(dt);
        }

        public void Destroy()
        {
            foreach (SlashFx fx in slashPool) fx.Destroy();
            foreach (StampFx fx in stampPool) fx.Destroy();
            foreach (ParticleFx fx in particlePool) fx.Destroy();
            slashPool.Clear();
            stampPool.Clear();
            particlePool.Clear();
        }

        /// <summary>這一格是否要出現。每次出招只會成立一次。</summary>
        private static bool Triggered(bool[] played, int i, bool playing, bool restarted, float time, float start, float end)
        {
            if (!playing || restarted || time < start) played[i] = false;
            if (!playing || played[i] || time < start) return false;
            played[i] = true;
            return time <= end + LateSpawnWindow;
        }

        private void StopRevealing(int i, bool completed)
        {
            if (revealing[i] == null) return;
            revealing[i].Release(completed);
            revealing[i] = null;
        }

        private static Vector2 ToWorld(Vector2 local, Vector3 foot, Vector2 scale) =>
            new Vector2(foot.x + local.x * scale.x, foot.y + local.y * scale.y);

        internal static T Rent<T>(List<T> pool) where T : IPooledFx, new()
        {
            foreach (T fx in pool)
            {
                if (!fx.Active) return fx;
            }
            var created = new T();
            pool.Add(created);
            return created;
        }
    }

    public interface IPooledFx
    {
        bool Active { get; }
    }
}
