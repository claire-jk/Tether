using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Tether.Visual
{
    /// <summary>
    /// 直接播放 AnimationClip 的播放器（不需要 Animator Controller）。
    /// 圖層：0 全身、1 瞄準（右手）、2 局部動作（取出陣勢彈）、3 疊加（後座力）。
    /// </summary>
    public class RigAnimator
    {
        private const int SlotCount = 4;

        private struct Slot
        {
            public AnimationClipPlayable playable;
            public float weight;
        }

        private readonly Dictionary<string, CharacterRigSet.Entry> clips = new Dictionary<string, CharacterRigSet.Entry>();
        private readonly Slot[] slots = new Slot[SlotCount];
        private PlayableGraph graph;
        private AnimationLayerMixerPlayable layers;
        private AnimationMixerPlayable baseMixer;
        private AnimationMixerPlayable aimMixer;
        private AnimationClipPlayable partial;
        private AnimationClipPlayable additive;
        private float[] aimAngles;
        private float partialLength;
        private float additiveLength;
        private float fadeSpeed;
        private float playSpeed = 1f;
        private float pauseTimer;
        // 頓幀後加速追回的倍率；追回後動作時間就和招式判定重新對齊
        private const float CatchUpRate = 1.6f;
        private bool catchUp;
        private float lag;
        private int current = -1;

        public string Current { get; private set; }
        public float Length { get; private set; }
        public bool Looping { get; private set; }
        public float Time => current >= 0 ? (float)slots[current].playable.GetTime() : 0f;
        public bool Finished => current >= 0 && !Looping && Time >= Length - 0.001f;

        public RigAnimator(Animator animator, CharacterRigSet set, string debugName)
        {
            foreach (CharacterRigSet.Entry entry in set.clips)
            {
                if (entry != null && entry.clip != null) clips[entry.name] = entry;
            }

            graph = PlayableGraph.Create(debugName);
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            layers = AnimationLayerMixerPlayable.Create(graph, 4);
            baseMixer = AnimationMixerPlayable.Create(graph, SlotCount);
            graph.Connect(baseMixer, 0, layers, 0);
            layers.SetInputWeight(0, 1f);
            layers.SetLayerAdditive(3, true);
            AnimationPlayableOutput.Create(graph, "Rig", animator).SetSourcePlayable(layers);
            graph.Play();
        }

        public bool Has(string name) => clips.ContainsKey(name);

        public float ClipSpeed(string name) => clips.TryGetValue(name, out CharacterRigSet.Entry e) ? e.speed : 0f;

        public float ClipLength(string name) => clips.TryGetValue(name, out CharacterRigSet.Entry e) ? e.clip.length : 0f;

        /// <summary>播放全身動作；已在播同一個動作時只更新速度，除非 restart。</summary>
        public void Play(string name, float speed = 1f, float fade = 0.08f, float startTime = 0f, bool restart = false)
        {
            if (!clips.TryGetValue(name, out CharacterRigSet.Entry entry)) return;

            if (name == Current && !restart)
            {
                SetSpeed(speed);
                return;
            }

            int next = PickSlot();
            if (slots[next].playable.IsValid())
            {
                graph.Disconnect(baseMixer, next);
                slots[next].playable.Destroy();
            }

            AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, entry.clip);
            playable.SetApplyFootIK(false);
            graph.Connect(playable, 0, baseMixer, next);
            slots[next] = new Slot { playable = playable, weight = 0f };

            bool instant = current < 0 || fade <= 0.001f;
            current = next;
            Current = name;
            Length = entry.clip.length;
            Looping = entry.clip.isLooping;
            fadeSpeed = instant ? float.PositiveInfinity : 1f / fade;
            SetSpeed(speed);
            Seek(startTime);
            ApplyWeights(0f);
        }

        /// <summary>跳到指定時間（連續技重新對時用）。</summary>
        public void Seek(float time)
        {
            if (current < 0) return;
            // 設兩次，避免把跳過的區間當成一次很大的位移
            slots[current].playable.SetTime(time);
            slots[current].playable.SetTime(time);
            lag = 0f;
            ApplySpeed();
        }

        public void SetSpeed(float speed)
        {
            playSpeed = speed;
            if (current >= 0) ApplySpeed();
        }

        /// <summary>命中停頓：只停這個角色的動作，不影響遊戲時間。</summary>
        /// <param name="thenCatchUp">停完後加速追回落後的時間；動作要對齊招式判定的角色（敵人）使用</param>
        public void HitStop(float seconds, bool thenCatchUp = false)
        {
            if (current < 0) return;
            pauseTimer = Mathf.Max(pauseTimer, seconds);
            catchUp = thenCatchUp;
            ApplySpeed();
        }

        private void ApplySpeed()
        {
            float speed = pauseTimer > 0f ? 0f : lag > 0f ? playSpeed * CatchUpRate : playSpeed;
            slots[current].playable.SetSpeed(speed);
        }

        private void TickHitStop(float dt)
        {
            if (current < 0) return;
            if (pauseTimer > 0f)
            {
                pauseTimer -= dt;
                if (pauseTimer <= 0f) ApplySpeed();
                else if (catchUp) lag += dt * playSpeed;
            }
            else if (lag > 0f)
            {
                lag -= dt * playSpeed * (CatchUpRate - 1f);
                if (lag <= 0f || playSpeed <= 0f)
                {
                    lag = 0f;
                    ApplySpeed();
                }
            }
        }

        public void SetupAim(string[] names, float[] angles)
        {
            foreach (string name in names)
            {
                if (!clips.ContainsKey(name)) return;
            }

            aimAngles = angles;
            aimMixer = AnimationMixerPlayable.Create(graph, names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                graph.Connect(AnimationClipPlayable.Create(graph, clips[names[i]].clip), 0, aimMixer, i);
            }
            graph.Connect(aimMixer, 0, layers, 1);
            layers.SetInputWeight(1, 0f);
            SetAim(0f, 0f);
        }

        /// <summary>瞄準角度（相對胸口，0 朝前、90 朝上）與混合權重。</summary>
        public void SetAim(float angle, float weight)
        {
            if (aimAngles == null) return;
            layers.SetInputWeight(1, Mathf.Clamp01(weight));
            angle = Mathf.Clamp(angle, aimAngles[0], aimAngles[aimAngles.Length - 1]);
            for (int i = 0; i < aimAngles.Length; i++)
            {
                float w = 0f;
                if (i > 0 && angle <= aimAngles[i] && angle >= aimAngles[i - 1])
                    w = Mathf.InverseLerp(aimAngles[i - 1], aimAngles[i], angle);
                else if (i < aimAngles.Length - 1 && angle >= aimAngles[i] && angle <= aimAngles[i + 1])
                    w = 1f - Mathf.InverseLerp(aimAngles[i], aimAngles[i + 1], angle);
                else if (Mathf.Approximately(angle, aimAngles[i]))
                    w = 1f;
                aimMixer.SetInputWeight(i, w);
            }
        }

        public void PlayPartial(string name) => PlayOnLayer(name, 2, ref partial, ref partialLength);

        public void PlayAdditive(string name) => PlayOnLayer(name, 3, ref additive, ref additiveLength);

        public void StopPartial()
        {
            partialLength = 0f;
            if (partial.IsValid()) layers.SetInputWeight(2, 0f);
        }

        private void PlayOnLayer(string name, int layer, ref AnimationClipPlayable playable, ref float length)
        {
            if (!clips.TryGetValue(name, out CharacterRigSet.Entry entry)) return;

            if (playable.IsValid())
            {
                graph.Disconnect(layers, layer);
                playable.Destroy();
            }
            playable = AnimationClipPlayable.Create(graph, entry.clip);
            length = entry.clip.length;
            graph.Connect(playable, 0, layers, layer);
            layers.SetInputWeight(layer, layer == 2 ? 0f : 1f);
        }

        public void Tick(float dt)
        {
            if (!graph.IsValid()) return;

            TickHitStop(dt);

            ApplyWeights(dt);

            if (partial.IsValid())
            {
                // 頭尾各 0.08 秒淡入淡出，避免跟底下的動作硬切
                float t = (float)partial.GetTime();
                float w = Mathf.Clamp01(Mathf.Min(t + dt, partialLength - t) / 0.08f);
                layers.SetInputWeight(2, w);
            }

            if (additive.IsValid() && additive.GetTime() >= additiveLength) layers.SetInputWeight(3, 0f);
        }

        public void Destroy()
        {
            if (graph.IsValid()) graph.Destroy();
        }

        private int PickSlot()
        {
            int best = -1;
            for (int i = 0; i < SlotCount; i++)
            {
                if (i == current) continue;
                if (!slots[i].playable.IsValid()) return i;
                if (best < 0 || slots[i].weight < slots[best].weight) best = i;
            }
            return best;
        }

        private void ApplyWeights(float dt)
        {
            if (current < 0) return;

            float target = float.IsPositiveInfinity(fadeSpeed) ? 1f : Mathf.MoveTowards(slots[current].weight, 1f, dt * fadeSpeed);
            float others = 0f;
            for (int i = 0; i < SlotCount; i++)
            {
                if (i != current) others += slots[i].weight;
            }

            // 只有這一個動作時直接給滿，否則權重不足會混進靜止姿勢
            if (others <= 0.0001f) target = 1f;
            float scale = others > 0.0001f ? (1f - target) / others : 0f;
            for (int i = 0; i < SlotCount; i++)
            {
                slots[i].weight = i == current ? target : slots[i].weight * scale;
                if (slots[i].playable.IsValid()) baseMixer.SetInputWeight(i, slots[i].weight);
            }
        }
    }
}
