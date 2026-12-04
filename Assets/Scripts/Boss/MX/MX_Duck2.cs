using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Duck2 : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private MX_Duck baseDuck;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

        [Header("死亡之勾（Death Hook）設定")]
        [SerializeField] private float hookWindupDuration = 0.8f;
        [SerializeField] private float hookPullSpeed = 16f;
        [SerializeField] private float hookDamage = 15f;
        [SerializeField] private GameObject hookVisualPrefab;

        private bool isDuck2Active = false;
        private bool hasLoggedDuck2Result = false;
        private bool hookHitAnyTarget = false;
        private Coroutine duck2Routine;

        public bool IsDuck2Active => isDuck2Active;
        public event Action OnDuck2Started;
        public event Action<Vector3> OnDeathHookLaunched;
        public event Action OnDuck2Ended;

        private void Awake()
        {
            if (baseDuck == null) baseDuck = GetComponent<MX_Duck>();
            if (directionResolver == null) directionResolver = GetComponent<BossDirectionResolver>() ?? GetComponentInParent<BossDirectionResolver>();
            if (bossTransform == null)
            {
                BossController boss = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
                if (boss != null) bossTransform = boss.transform;
            }
        }

        [ContextMenu("測試：啟動 Duck2（含死亡之勾）")]
        public void StartDuck2()
        {
            StopDuck2();
            isDuck2Active = true;
            hasLoggedDuck2Result = false;
            hookHitAnyTarget = false;
            OnDuck2Started?.Invoke();

            if (directionResolver != null)
            {
                directionResolver.CaptureWarningContext();
            }

            if (baseDuck != null)
            {
                baseDuck.StartDuckGame();
            }

            duck2Routine = StartCoroutine(Duck2HookRoutine());
        }

        public void StopDuck2()
        {
            if (duck2Routine != null)
            {
                StopCoroutine(duck2Routine);
                duck2Routine = null;
            }

            if (baseDuck != null && baseDuck.IsRunning)
            {
                baseDuck.StopDuckGame();
            }

            if (isDuck2Active)
            {
                isDuck2Active = false;
                RecordDuck2Result("Stopped");
                OnDuck2Ended?.Invoke();
            }
        }

        private IEnumerator Duck2HookRoutine()
        {
            yield return new WaitForSeconds(hookWindupDuration);

            Vector3 origin = bossTransform != null ? bossTransform.position : transform.position;
            Vector3 targetPos = GetHookTargetPosition();
            OnDeathHookLaunched?.Invoke(targetPos);

            if (hookVisualPrefab != null)
            {
                Instantiate(hookVisualPrefab, origin, Quaternion.identity);
            }

            Transform player = FindPlayerTransform();
            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "Launch",
                targetName: player != null ? player.name : "None",
                hit: false,
                damage: 0f,
                detail: $"Origin=({origin.x:F2},{origin.y:F2}),TargetPos=({targetPos.x:F2},{targetPos.y:F2})"
            );

            if (player != null)
            {
                float timer = 0f;
                while (timer < 0.35f && player != null)
                {
                    timer += Time.deltaTime;
                    player.position = Vector3.MoveTowards(player.position, targetPos, hookPullSpeed * Time.deltaTime);
                    yield return null;
                }

                if (player != null)
                {
                    hookHitAnyTarget = true;
                    ApplyDamageSafe(player.gameObject, hookDamage);
                    DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                        phaseOrAction: "HitAndPull",
                        targetName: player.name,
                        hit: true,
                        damage: hookDamage,
                        detail: $"EndPos=({player.position.x:F2},{player.position.y:F2})"
                    );
                }
            }
            else
            {
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "Missed",
                    targetName: "None",
                    hit: false,
                    damage: 0f,
                    detail: $"TargetPos=({targetPos.x:F2},{targetPos.y:F2})"
                );
            }

            while (baseDuck != null && baseDuck.IsRunning)
            {
                yield return null;
            }

            isDuck2Active = false;
            duck2Routine = null;
            RecordDuck2Result(hookHitAnyTarget ? "HookHit" : "HookMissed");
            OnDuck2Ended?.Invoke();
        }

        private void RecordDuck2Result(string outcome)
        {
            if (hasLoggedDuck2Result) return;
            hasLoggedDuck2Result = true;

            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: "MX_Duck2",
                outcome: outcome,
                value: hookHitAnyTarget ? hookDamage : 0f,
                detail: $"HookHit={hookHitAnyTarget},PullSpeed={hookPullSpeed:F1}"
            );
        }

        private Vector3 GetHookTargetPosition()
        {
            if (directionResolver != null)
            {
                return directionResolver.GetPositionForSide(RelativeSide.Near, nearOffset: 1.5f);
            }
            return bossTransform != null ? bossTransform.position : transform.position;
        }

        private static Transform FindPlayerTransform()
        {
            GameObject[] objs = UnityEngine.Object.FindObjectsByType<GameObject>();
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] == null) continue;
                string lower = objs[i].name.ToLowerInvariant();
                if (lower.Contains("player") || lower.Contains("penelope") || lower.Contains("佩妮洛普"))
                {
                    return objs[i].transform;
                }
            }
            return null;
        }

        private static void ApplyDamageSafe(GameObject target, float damage)
        {
            if (target == null) return;
            MonoBehaviour[] behaviours = target.GetComponentsInChildren<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;
                MethodInfo m = mb.GetType().GetMethod("TakeDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float) }, null);
                if (m != null)
                {
                    m.Invoke(mb, new object[] { damage });
                    return;
                }
            }
        }
    }
}