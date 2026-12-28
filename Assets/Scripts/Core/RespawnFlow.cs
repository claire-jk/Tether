using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Tether.Core
{
    /// <summary>
    /// 玩家死亡後：倒下 → 淡黑 → 回到上個休息點。場景載入後自動建立，不用接。
    /// 休息過的地方由 RestPointZone 自動登記；休息點可以在別的場景，只要該場景已加進 Build Settings。
    /// 還沒休息過時，重新載入目前場景，等於回到入口，敵人也一併重置。
    /// </summary>
    public class RespawnFlow : MonoBehaviour
    {
        private const float DeathHoldSeconds = 1.6f;
        private const float FadeOutSeconds = 0.8f;
        private const float BlackSeconds = 0.3f;
        private const float FadeInSeconds = 0.7f;

        private static RespawnFlow instance;

        private string restScene;
        private string restPoint;
        private HealthSystem playerHealth;
        private Image curtain;
        private bool respawning;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("[RespawnFlow]");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<RespawnFlow>();
        }

        public static void RecordRestPoint(RestPointZone zone)
        {
            if (instance == null || zone == null) return;
            instance.restScene = zone.gameObject.scene.name;
            instance.restPoint = zone.gameObject.name;
        }

        private void Awake()
        {
            BuildCurtain();
            SceneManager.sceneLoaded += HandleSceneLoaded;
            Bind();
        }

        private void OnDestroy() => SceneManager.sceneLoaded -= HandleSceneLoaded;

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive) return;
            // 倒下途中從選單重新開始時，原本的流程作廢
            StopAllCoroutines();
            Bind();
            if (respawning)
            {
                respawning = false;
                PlaceAtRestPoint(scene);
            }
            if (curtain.color.a > 0f) StartCoroutine(Fade(0f, FadeInSeconds));
        }

        private void Bind()
        {
            if (playerHealth != null) playerHealth.OnDied -= HandlePlayerDied;
            PlayerController player = FindAnyObjectByType<PlayerController>();
            playerHealth = player != null ? player.GetComponentInChildren<HealthSystem>() : null;
            if (playerHealth != null) playerHealth.OnDied += HandlePlayerDied;
        }

        private void HandlePlayerDied()
        {
            StopAllCoroutines();
            StartCoroutine(RespawnRoutine());
        }

        private IEnumerator RespawnRoutine()
        {
            yield return new WaitForSecondsRealtime(DeathHoldSeconds);
            // 期間被測試工具救活就取消
            if (playerHealth == null || !playerHealth.IsDead) yield break;

            yield return Fade(1f, FadeOutSeconds);
            yield return new WaitForSecondsRealtime(BlackSeconds);

            HitStopTime.Cancel();
            Time.timeScale = 1f;
            respawning = true;
            if (HasRestScene) SceneManager.LoadScene(restScene);
            else SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private bool HasRestScene
        {
            get
            {
                if (string.IsNullOrEmpty(restScene)) return false;
                if (Application.CanStreamedLevelBeLoaded(restScene)) return true;
                Debug.LogWarning($"[重生] 休息點場景「{restScene}」沒有加進 Build Settings，改為重新載入目前場景");
                return false;
            }
        }

        private void PlaceAtRestPoint(Scene scene)
        {
            if (string.IsNullOrEmpty(restPoint) || scene.name != restScene) return;
            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RestPointZone zone in root.GetComponentsInChildren<RestPointZone>())
                {
                    if (zone.gameObject.name != restPoint) continue;
                    Vector3 at = zone.transform.position;
                    player.transform.position = new Vector3(at.x, at.y, player.transform.position.z);
                    zone.TriggerRest(player, forceRepeat: true);
                    return;
                }
            }
        }

        private void BuildCurtain()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            var rect = (RectTransform)new GameObject("Curtain", typeof(RectTransform)).transform;
            rect.SetParent(transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            curtain = rect.gameObject.AddComponent<Image>();
            curtain.raycastTarget = false;
            SetAlpha(0f);
        }

        private IEnumerator Fade(float target, float seconds)
        {
            float from = curtain.color.a;
            for (float t = 0f; t < seconds; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
            {
                SetAlpha(Mathf.Lerp(from, target, t / seconds));
                yield return null;
            }
            SetAlpha(target);
        }

        private void SetAlpha(float alpha)
        {
            curtain.color = new Color(0.02f, 0.015f, 0.02f, alpha);
            curtain.enabled = alpha > 0f;
        }
    }
}
