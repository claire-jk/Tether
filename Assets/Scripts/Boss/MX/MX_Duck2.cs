using System;
using System.Collections;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Duck2 : MX_Duck
    {
        [Header("MX_Duck2 死亡之勾設定（3.0s 施放）")]
        [SerializeField] private float deathHookTriggerTime = 3.0f;
        [SerializeField] private float hookPullSpeed = 15f;
        [SerializeField] private float hookStopDistance = 1.5f;
        [SerializeField] private float hookSlashDamage = 20f;
        [SerializeField] private float hookStunDuration = 0.8f;

        private bool isDuck2Active = false;
        private bool hasLoggedDuck2Result = false;
        private bool hookTriggered = false;
        private Coroutine duck2HookCoroutine;
        private BossHarpoonPullState harpoonRunner;

        public bool IsDuck2Active => isDuck2Active;
        public event Action OnDuck2Started;
        public event Action<Vector3> OnDeathHookLaunched;
        public event Action OnDuck2Ended;

        protected override void Awake()
        {
            base.Awake();
        }

        private void OnDestroy()
        {
            if (duck2HookCoroutine != null)
            {
                StopCoroutine(duck2HookCoroutine);
                duck2HookCoroutine = null;
            }
            if (harpoonRunner != null)
            {
                harpoonRunner.Exit();
                harpoonRunner = null;
            }
        }

        [ContextMenu("測試：啟動 Duck2（繼承 MX_Duck + 3.0s 完整死亡之勾）")]
        public void StartDuck2()
        {
            StopDuck2();

            if (bossController == null)
            {
                bossController = GetComponent<BossController>()
                    ?? GetComponentInParent<BossController>()
                    ?? FindAnyObjectByType<BossController>();
            }

            isDuck2Active = true;
            hasLoggedDuck2Result = false;
            hookTriggered = false;
            OnDuck2Started?.Invoke();

            StartDuckGame();
            duck2HookCoroutine = StartCoroutine(Duck2TimedDeathHookRoutine());
        }

        public void StopDuck2()
        {
            if (duck2HookCoroutine != null)
            {
                StopCoroutine(duck2HookCoroutine);
                duck2HookCoroutine = null;
            }

            if (harpoonRunner != null)
            {
                harpoonRunner.Exit();
                harpoonRunner = null;
            }

            if (IsRunning)
            {
                StopDuckGame();
            }

            if (isDuck2Active)
            {
                isDuck2Active = false;
                RecordDuck2Result("Stopped");
                OnDuck2Ended?.Invoke();
            }
        }

        private IEnumerator Duck2TimedDeathHookRoutine()
        {
            float elapsed = 0f;
            while (elapsed < deathHookTriggerTime)
            {
                if (!IsRunning)
                {
                    duck2HookCoroutine = null;
                    yield break;
                }
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (!IsRunning)
            {
                duck2HookCoroutine = null;
                yield break;
            }

            hookTriggered = true;
            Vector3 launchOrigin = bossController != null ? bossController.transform.position : transform.position;
            OnDeathHookLaunched?.Invoke(launchOrigin);

            if (bossController != null)
            {
                harpoonRunner = new BossHarpoonPullState(bossController);
                harpoonRunner.ConfigureParameters(
                    pullSpeedValue: hookPullSpeed,
                    stopDistanceValue: hookStopDistance,
                    slashDamageValue: hookSlashDamage,
                    stunDurationValue: hookStunDuration
                );
                harpoonRunner.Enter();

                while (harpoonRunner != null && !harpoonRunner.IsFinished)
                {
                    if (!IsRunning)
                    {
                        harpoonRunner.Exit();
                        harpoonRunner = null;
                        duck2HookCoroutine = null;
                        yield break;
                    }
                    harpoonRunner.LogicUpdate();
                    yield return null;
                }

                if (harpoonRunner != null)
                {
                    harpoonRunner.Exit();
                    harpoonRunner = null;
                }
            }

            while (IsRunning)
            {
                yield return null;
            }

            isDuck2Active = false;
            duck2HookCoroutine = null;
            RecordDuck2Result("HookExecuted");
            OnDuck2Ended?.Invoke();
        }

        private void FixedUpdate()
        {
            if (harpoonRunner != null && !harpoonRunner.IsFinished)
            {
                harpoonRunner.PhysicsUpdate();
            }
        }

        private void RecordDuck2Result(string outcome)
        {
            if (hasLoggedDuck2Result) return;
            hasLoggedDuck2Result = true;

            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: "MX_Duck2",
                outcome: outcome,
                value: hookTriggered ? hookSlashDamage : 0f,
                detail: $"HookTriggered={hookTriggered},PullSpeed={hookPullSpeed:F1},SlashDamage={hookSlashDamage:F1},Stun={hookStunDuration:F1}",
                firstBrokenDuckLane: FirstBrokenDuckLaneLabel
            );
        }
    }
}