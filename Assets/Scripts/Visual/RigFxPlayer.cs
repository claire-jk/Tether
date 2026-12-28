using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>依角色目前的動作與時間播放 RigFxSet 裡的特效。由 RigVisual 建立並每格更新。</summary>
    public class RigFxPlayer
    {
        // 掉格時整段揮動可能被跳過，超過結束時間這麼久以內仍補播
        private const float LateSpawnWindow = 0.1f;

        private readonly RigFxSet set;
        private readonly bool[] played;
        private readonly SlashFx[] current;
        private readonly List<SlashFx> pool = new List<SlashFx>();

        public RigFxPlayer(RigFxSet set)
        {
            this.set = set;
            played = new bool[set.slashes.Length];
            current = new SlashFx[set.slashes.Length];
            // 先建好一份，避免第一次出招時才配置
            if (set.slashes.Length > 0) pool.Add(SlashFx.Create());
        }

        /// <summary>在 LateUpdate 呼叫：這時動作時間與角色位置都已經是這一格的結果。</summary>
        public void Tick(RigAnimator rig, Vector3 foot, Vector2 scale, bool visible, float dt)
        {
            int count = Mathf.Min(set.slashes.Length, played.Length);
            for (int i = 0; i < count; i++)
            {
                RigFxSet.Slash def = set.slashes[i];
                bool playing = rig.Current == def.clip;
                float time = playing ? rig.Time : 0f;

                // 換動作或倒回揮動之前，才算新的一次出招；揮動途中的小幅校正不會重播
                if (!playing || time < def.startTime) played[i] = false;

                if (playing && !played[i] && time >= def.startTime)
                {
                    played[i] = true;
                    if (visible && def.material != null && def.stroke != null && time <= def.endTime + LateSpawnWindow)
                    {
                        current[i] = Rent();
                        current[i].Begin(def, foot, scale);
                    }
                }

                if (current[i] == null) continue;
                bool revealing = playing && time >= def.startTime && time < def.endTime;
                if (revealing)
                {
                    current[i].Reveal(def.ProgressAt(time), foot);
                }
                else
                {
                    // 正常揮完就補滿；被打斷則停在目前長度直接消散
                    bool completed = playing && time >= def.endTime;
                    current[i].Release(completed);
                    current[i] = null;
                }
            }

            foreach (SlashFx fx in pool) fx.Tick(dt);
        }

        public void Destroy()
        {
            foreach (SlashFx fx in pool) fx.Destroy();
            pool.Clear();
        }

        private SlashFx Rent()
        {
            foreach (SlashFx fx in pool)
            {
                if (!fx.Active) return fx;
            }
            SlashFx created = SlashFx.Create();
            pool.Add(created);
            return created;
        }
    }
}
