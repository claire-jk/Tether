using System;
using UnityEngine;

namespace Tether.Audio
{
    /// <summary>壓低音量時的分組。</summary>
    public enum SfxGroup
    {
        Player,
        Shot,       // 連射；敵人預警時再壓低
        PartnerAI,  // 諾拉自動攻擊；敵人預警時再壓低
        Hit,
        Enemy,
        World,
        Warning,    // 預警：讓連射與諾拉讓路
        Priority,   // 格擋、玩家受傷、破韌：讓其他聲音讓路
        UI          // 不受暫停影響
    }

    /// <summary>所有音效與配樂的設定。檔案峰值已經調好，音量 0 dB 就是原始設計。</summary>
    [CreateAssetMenu(menuName = "Tether/音效表", fileName = "SfxSet")]
    public class SfxSet : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            [Tooltip("程式用這個名稱播放，不要改")]
            public string name;
            public AudioClip clip;
            [Range(-30f, 6f)] public float volumeDb;
            [Tooltip("音高隨機浮動，0.06 = 上下 6%")]
            [Range(0f, 0.3f)] public float pitchJitter;
            [Tooltip("至少隔幾秒才再播一次；同批的機關只留一聲")]
            public float minInterval = 0.05f;
            [Tooltip("最多同時幾聲，超過時停掉最舊的")]
            public int maxVoices = 3;
            public SfxGroup group;
        }

        [Header("總音量")]
        [Range(0f, 1f)] public float sfxVolume = 1f;
        [Range(0f, 1f)] public float musicVolume = 0.215f;
        [Tooltip("暫停時配樂剩下多少")]
        [Range(0f, 1f)] public float pausedMusicScale = 0.4f;

        [Header("配樂")]
        public AudioClip battleMusic;
        [Tooltip("播到第幾秒接回開頭。這首是 90 BPM，52 小節剛好 138.667 秒，後面是靜音")]
        public float musicLoopSeconds = 138.66667f;

        [Header("讓路")]
        [Range(-20f, 0f)] public float warningDuckDb = -4f;
        [Range(-20f, 0f)] public float priorityDuckDb = -5f;
        public float duckSeconds = 0.25f;
        [Tooltip("聲音依畫面左右偏移的程度")]
        [Range(0f, 1f)] public float stereoWidth = 0.35f;

        public Entry[] entries = Array.Empty<Entry>();
    }
}
