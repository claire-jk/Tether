using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_BecomeMaterial : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

        [Header("你也來成為素材吧 參數")]
        [SerializeField] private float telegraphDuration = 1.2f;
        [SerializeField] private float conversionDuration = 2.5f;
        [SerializeField] private float materialDamage = 20f;
        [SerializeField] private GameObject materialMarkerPrefab;

        private bool isActive = false;
        private GameObject activeMarker;
        private Coroutine routine;

        public bool IsActive => isActive;
        public event Action OnBecomeMaterialStarted;
        public event Action OnMaterialConverted;
        public event Action OnBecomeMaterialEnded;

        private void Awake()
        {
            if (directionResolver == null) directionResolver = GetComponent<BossDirectionResolver>() ?? GetComponentInParent<BossDirectionResolver>();
            if (bossTransform == null)
            {
                BossController boss = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
                if (boss != null) bossTransform = boss.transform;
            }
        }

        [ContextMenu("測試：啟動 你也來成為素材吧")]
        public void StartBecomeMaterial()
        {
            StopBecomeMaterial();
            isActive = true;
            OnBecomeMaterialStarted?.Invoke();

            if (directionResolver != null)
            {
                directionResolver.CaptureWarningContext();
            }

            routine = StartCoroutine(BecomeMaterialRoutine());
        }

        public void StopBecomeMaterial()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
            if (activeMarker != null)
            {
                Destroy(activeMarker);
                activeMarker = null;
            }
            if (isActive)
            {
                isActive = false;
                OnBecomeMaterialEnded?.Invoke();
            }
        }

        private IEnumerator BecomeMaterialRoutine()
        {
            Vector3 targetPos = directionResolver != null
                ? directionResolver.GetPositionForSide(RelativeSide.Near, nearOffset: 0f)
                : (bossTransform != null ? bossTransform.position : transform.position);

            if (materialMarkerPrefab != null)
            {
                activeMarker = Instantiate(materialMarkerPrefab, targetPos, Quaternion.identity);
            }

            yield return new WaitForSeconds(telegraphDuration);

            OnMaterialConverted?.Invoke();
            ApplyDamageToPlayer(materialDamage);

            yield return new WaitForSeconds(conversionDuration);

            StopBecomeMaterial();
        }

        private static void ApplyDamageToPlayer(float damage)
        {
            GameObject[] objs = UnityEngine.Object.FindObjectsByType<GameObject>();
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] == null) continue;
                string lower = objs[i].name.ToLowerInvariant();
                if (lower.Contains("player") || lower.Contains("penelope") || lower.Contains("佩妮洛普"))
                {
                    MonoBehaviour[] behaviours = objs[i].GetComponentsInChildren<MonoBehaviour>();
                    for (int b = 0; b < behaviours.Length; b++)
                    {
                        if (behaviours[b] == null) continue;
                        MethodInfo m = behaviours[b].GetType().GetMethod("TakeDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float) }, null);
                        if (m != null)
                        {
                            m.Invoke(behaviours[b], new object[] { damage });
                            return;
                        }
                    }
                }
            }
        }
    }
}