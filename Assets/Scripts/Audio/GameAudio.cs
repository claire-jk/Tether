using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tether.Audio
{
    /// <summary>
    /// 音效與配樂播放器。場景載入後自動建立，參數在 Assets/Audio/Resources/SfxSet；找不到就全部靜音。
    /// 只負責播放；什麼時候播由 CombatAudio 與各機關的程式決定。
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        private const string ResourceName = "SfxSet";
        private const float LoopFadeSeconds = 0.08f;

        private sealed class Voice
        {
            public AudioSource source;
            public SfxSet.Entry entry;
            public float gain;
            public float fade;
            public float fadeSpeed;     // 每秒減少的比例；0 = 不淡出
            public float stopAfter;     // 播幾秒後淡出；<= 0 = 播完
            public float startedAt;
            public bool paused;
            public bool Active => entry != null;
        }

        private struct Pending
        {
            public string name;
            public float delay;
            public float db;
            public float pitch;
            public Vector3? at;
        }

        private static GameAudio instance;

        private SfxSet set;
        private readonly Dictionary<string, SfxSet.Entry> entries = new Dictionary<string, SfxSet.Entry>();
        private readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();
        private readonly List<Voice> voices = new List<Voice>();
        private readonly List<Pending> pending = new List<Pending>();
        private readonly Dictionary<string, HashSet<Behaviour>> loopOwners = new Dictionary<string, HashSet<Behaviour>>();
        private readonly Dictionary<string, Voice> loopVoices = new Dictionary<string, Voice>();
        private float warningTimer;
        private float priorityTimer;
        private float warningDuck;   // 0 = 沒有壓低，1 = 完全壓低
        private float priorityDuck;

        private readonly AudioSource[] music = new AudioSource[2];
        private int musicIndex;
        private double nextLoopAt;
        private bool musicOn;
        private float musicFade;
        private float musicFadeSpeed;

        private static bool Paused => Time.timeScale <= 0.0001f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Ensure()
        {
            if (instance != null) return;
            SfxSet loaded = Resources.Load<SfxSet>(ResourceName);
            if (loaded == null) return;
            var go = new GameObject("[GameAudio]");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<GameAudio>();
            instance.Setup(loaded);
            go.AddComponent<CombatAudio>();
        }

        #region 對外

        /// <param name="at">發聲位置，只用來決定左右；null 為正中</param>
        /// <param name="db">額外音量</param>
        public static void Play(string name, Vector3? at = null, float db = 0f, float pitch = 1f)
        {
            if (instance != null) instance.Begin(name, at, db, pitch, 0f);
        }

        /// <summary>只播前幾秒。</summary>
        public static void PlayPart(string name, float seconds, Vector3? at = null)
        {
            if (instance != null) instance.Begin(name, at, 0f, 1f, seconds);
        }

        /// <summary>延遲播放，依遊戲時間計算；可用 Stop 取消。</summary>
        public static void PlayAfter(float delay, string name, Vector3? at = null, float db = 0f, float pitch = 1f)
        {
            if (instance == null) return;
            if (delay <= 0f) instance.Begin(name, at, db, pitch, 0f);
            else instance.pending.Add(new Pending { name = name, delay = delay, db = db, pitch = pitch, at = at });
        }

        public static void PlayOneOf(string[] names, Vector3? at = null, float db = 0f)
        {
            Play(names[Random.Range(0, names.Length)], at, db);
        }

        /// <summary>停掉這個音效，包含還沒播的。</summary>
        public static void Stop(string name, float fadeSeconds = 0.08f)
        {
            if (instance == null) return;
            instance.pending.RemoveAll(p => p.name == name);
            foreach (Voice v in instance.voices)
            {
                if (v.Active && v.entry.name == name) FadeOut(v, fadeSeconds);
            }
        }

        /// <summary>只取消還沒播的，已經在播的不動。</summary>
        public static void CancelPending(string name)
        {
            if (instance != null) instance.pending.RemoveAll(p => p.name == name);
        }

        /// <summary>循環音，多個物件共用一路。最後一個 owner 消失或停用時自動淡出，不用另外關。</summary>
        public static void Loop(string name, Behaviour owner)
        {
            if (instance == null || owner == null) return;
            if (!instance.loopOwners.TryGetValue(name, out HashSet<Behaviour> owners))
            {
                owners = new HashSet<Behaviour>();
                instance.loopOwners[name] = owners;
            }
            owners.Add(owner);
        }

        public static void StopLoop(string name, Behaviour owner)
        {
            if (instance != null && instance.loopOwners.TryGetValue(name, out HashSet<Behaviour> owners)) owners.Remove(owner);
        }

        /// <summary>淡出所有戰鬥音效（死亡、離場）；介面音不受影響。</summary>
        public static void FadeOutBattle(float seconds)
        {
            if (instance == null) return;
            instance.pending.Clear();
            instance.loopOwners.Clear();
            foreach (Voice v in instance.voices)
            {
                if (v.Active && v.entry.group != SfxGroup.UI) FadeOut(v, seconds);
            }
        }

        public static void StartMusic()
        {
            if (instance != null) instance.BeginMusic();
        }

        public static void FadeOutMusic(float seconds)
        {
            if (instance != null) instance.musicFadeSpeed = 1f / Mathf.Max(0.01f, seconds);
        }

        #endregion

        private void Setup(SfxSet loaded)
        {
            set = loaded;
            foreach (SfxSet.Entry entry in set.entries)
            {
                if (entry != null && entry.clip != null) entries[entry.name] = entry;
            }
            for (int i = 0; i < music.Length; i++)
            {
                music[i] = CreateSource();
                music[i].priority = 0;
            }
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDestroy() => SceneManager.sceneLoaded -= HandleSceneLoaded;

        /// <summary>重新開始：舊場景的聲音全部停掉。</summary>
        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive) return;
            pending.Clear();
            loopOwners.Clear();
            loopVoices.Clear();
            lastPlayed.Clear();
            foreach (Voice v in voices)
            {
                if (v.Active && v.entry.group != SfxGroup.UI) Release(v);
            }
            StopMusic();
        }

        private AudioSource CreateSource()
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            return source;
        }

        private Voice Begin(string name, Vector3? at, float db, float pitch, float stopAfter, bool loop = false)
        {
            if (!entries.TryGetValue(name, out SfxSet.Entry entry)) return null;
            float now = Time.unscaledTime;
            if (!loop && lastPlayed.TryGetValue(name, out float last) && now - last < entry.minInterval) return null;
            lastPlayed[name] = now;

            Voice voice = PickVoice(entry);
            voice.entry = entry;
            voice.gain = DbToGain(entry.volumeDb + db);
            voice.fade = 1f;
            voice.fadeSpeed = 0f;
            voice.stopAfter = stopAfter;
            voice.startedAt = now;
            voice.paused = false;

            AudioSource s = voice.source;
            s.clip = entry.clip;
            s.loop = loop;
            s.pitch = pitch * (1f + Random.Range(-entry.pitchJitter, entry.pitchJitter));
            s.panStereo = Pan(at);
            s.priority = entry.group >= SfxGroup.Warning ? 32 : 128;

            if (entry.group == SfxGroup.Warning) warningTimer = set.duckSeconds;
            if (entry.group == SfxGroup.Priority) priorityTimer = set.duckSeconds;
            ApplyVolume(voice);
            s.Play();
            return voice;
        }

        private Voice PickVoice(SfxSet.Entry entry)
        {
            Voice free = null, oldest = null;
            int same = 0;
            foreach (Voice v in voices)
            {
                if (!v.Active) { free ??= v; continue; }
                if (v.entry != entry) continue;
                same++;
                if (oldest == null || v.startedAt < oldest.startedAt) oldest = v;
            }
            if (same >= Mathf.Max(1, entry.maxVoices))
            {
                Release(oldest);
                return oldest;
            }
            if (free != null) return free;
            free = new Voice { source = CreateSource() };
            voices.Add(free);
            return free;
        }

        private void Update()
        {
            float real = Time.unscaledDeltaTime;
            bool paused = Paused;
            if (!paused)
            {
                TickPending(Time.deltaTime);
                TickLoops();
            }
            TickDuck(real);

            foreach (Voice v in voices)
            {
                if (!v.Active) continue;
                bool hold = paused && v.entry.group != SfxGroup.UI;
                if (hold != v.paused)
                {
                    v.paused = hold;
                    if (hold) v.source.Pause();
                    else v.source.UnPause();
                }
                if (hold) continue;

                if (v.stopAfter > 0f && v.source.time >= v.stopAfter && v.fadeSpeed <= 0f) FadeOut(v, 0.05f);
                v.fade -= v.fadeSpeed * real;
                if (v.fade <= 0f || !v.source.isPlaying)
                {
                    Release(v);
                    continue;
                }
                ApplyVolume(v);
            }

            TickMusic(real, paused);
        }

        private void TickPending(float dt)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending p = pending[i];
                p.delay -= dt;
                if (p.delay > 0f)
                {
                    pending[i] = p;
                    continue;
                }
                pending.RemoveAt(i);
                Begin(p.name, p.at, p.db, p.pitch, 0f);
            }
        }

        private void TickLoops()
        {
            foreach (KeyValuePair<string, HashSet<Behaviour>> pair in loopOwners)
            {
                pair.Value.RemoveWhere(o => o == null || !o.isActiveAndEnabled);
                bool playing = loopVoices.TryGetValue(pair.Key, out Voice v) && v.Active && v.entry.name == pair.Key && v.fadeSpeed <= 0f;
                if (pair.Value.Count > 0 && !playing)
                {
                    Voice started = Begin(pair.Key, null, 0f, 1f, 0f, true);
                    if (started != null) loopVoices[pair.Key] = started;
                }
                else if (pair.Value.Count == 0 && playing)
                {
                    FadeOut(v, LoopFadeSeconds);
                }
            }
        }

        private void TickDuck(float dt)
        {
            warningTimer -= dt;
            priorityTimer -= dt;
            // 壓下去快、放回來慢，聽起來才不會一頓一頓
            warningDuck = Mathf.MoveTowards(warningDuck, warningTimer > 0f ? 1f : 0f, dt * (warningTimer > 0f ? 50f : 6f));
            priorityDuck = Mathf.MoveTowards(priorityDuck, priorityTimer > 0f ? 1f : 0f, dt * (priorityTimer > 0f ? 50f : 6f));
        }

        private void ApplyVolume(Voice v)
        {
            float db = 0f;
            SfxGroup g = v.entry.group;
            if (g == SfxGroup.Shot || g == SfxGroup.PartnerAI) db += set.warningDuckDb * warningDuck;
            // 預警不壓低：受傷的當下也要聽得到下一刀
            if (g < SfxGroup.Warning) db += set.priorityDuckDb * priorityDuck;
            v.source.volume = Mathf.Clamp01(v.gain * DbToGain(db) * Mathf.Clamp01(v.fade) * set.sfxVolume);
        }

        private float Pan(Vector3? at)
        {
            Camera cam = Camera.main;
            if (at == null || cam == null) return 0f;
            float half = Mathf.Max(0.1f, cam.orthographicSize * cam.aspect);
            return Mathf.Clamp((at.Value.x - cam.transform.position.x) / half, -1f, 1f) * set.stereoWidth;
        }

        private static void FadeOut(Voice v, float seconds) => v.fadeSpeed = Mathf.Max(v.fadeSpeed, 1f / Mathf.Max(0.01f, seconds));

        private static void Release(Voice v)
        {
            v.source.Stop();
            v.source.clip = null;
            v.entry = null;
        }

        private static float DbToGain(float db) => Mathf.Pow(10f, db / 20f);

        #region 配樂

        private void BeginMusic()
        {
            if (set.battleMusic == null || (musicOn && musicFadeSpeed <= 0f)) return;
            StopMusic();
            musicOn = true;
            musicFade = 1f;
            musicFadeSpeed = 0f;
            foreach (AudioSource s in music) s.clip = set.battleMusic;
            double start = AudioSettings.dspTime + 0.1;
            music[musicIndex].PlayScheduled(start);
            nextLoopAt = start + LoopSeconds;
        }

        private double LoopSeconds => set.musicLoopSeconds > 1f && set.musicLoopSeconds < set.battleMusic.length
            ? set.musicLoopSeconds
            : set.battleMusic.length;

        private void TickMusic(float dt, bool paused)
        {
            if (!musicOn) return;

            // 提早一秒把另一個音源排好，用音訊時鐘接，拍子才不會跑掉；舊的那路自己播完尾韻
            double now = AudioSettings.dspTime;
            if (now > nextLoopAt - 1.0)
            {
                musicIndex = 1 - musicIndex;
                double at = System.Math.Max(nextLoopAt, now + 0.05);
                music[musicIndex].Stop();
                music[musicIndex].PlayScheduled(at);
                nextLoopAt = at + LoopSeconds;
            }

            musicFade -= musicFadeSpeed * dt;
            if (musicFade <= 0f)
            {
                StopMusic();
                return;
            }
            float volume = set.musicVolume * musicFade * (paused ? set.pausedMusicScale : 1f);
            foreach (AudioSource s in music) s.volume = volume;
        }

        private void StopMusic()
        {
            musicOn = false;
            foreach (AudioSource s in music) s.Stop();
        }

        #endregion
    }
}
