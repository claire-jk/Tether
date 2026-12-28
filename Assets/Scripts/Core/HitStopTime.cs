using UnityEngine;

namespace Tether.Core
{
    /// <summary>
    /// 全場頓幀：玩家受傷或重擊命中時讓整個遊戲短暫幾乎停住，敵我一起停，所以不影響招式時序。
    /// 不會降到 0，避免被當成暫停；暫停選單開啟前要先呼叫 Cancel。
    /// </summary>
    public class HitStopTime : MonoBehaviour
    {
        private const float FrozenScale = 0.04f;
        private const float MaxSeconds = 0.2f;
        // 連續命中時不要一直停
        private const float MinGap = 0.15f;

        private static HitStopTime instance;

        private bool active;
        private float restoreScale = 1f;
        private float appliedScale;
        private float remaining;
        private float lastStart = float.NegativeInfinity;

        /// <param name="seconds">真實秒數，不受時間倍率影響</param>
        public static void Freeze(float seconds)
        {
            if (seconds <= 0f || Time.timeScale <= 0.0001f) return;
            if (instance == null)
            {
                var go = new GameObject("[HitStopTime]");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<HitStopTime>();
            }
            instance.Begin(Mathf.Min(seconds, MaxSeconds));
        }

        /// <summary>立刻恢復原本的時間倍率。</summary>
        public static void Cancel()
        {
            if (instance != null) instance.End();
        }

        private void Begin(float seconds)
        {
            if (active || Time.unscaledTime - lastStart < MinGap) return;
            active = true;
            lastStart = Time.unscaledTime;
            remaining = seconds;
            restoreScale = Time.timeScale;
            Time.timeScale = restoreScale * FrozenScale;
            appliedScale = Time.timeScale;
        }

        private void Update()
        {
            if (!active) return;
            remaining -= Time.unscaledDeltaTime;
            if (remaining <= 0f) End();
        }

        private void End()
        {
            if (!active) return;
            active = false;
            // 途中被別人改過（重新開始、GM 調速）就以對方的為準
            if (Mathf.Approximately(Time.timeScale, appliedScale)) Time.timeScale = restoreScale;
        }

        private void OnDisable() => End();
    }
}
