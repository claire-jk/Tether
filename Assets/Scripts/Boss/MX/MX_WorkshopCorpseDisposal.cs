using System;
using System.Collections;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_WorkshopCorpseDisposal : MonoBehaviour
    {
        [Header("工坊屍體處理設定")]
        [SerializeField] private MX_Workshop workshop;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private float processInterval = 0.35f;
        [SerializeField] private int maxDisposalsPerActivation = 6;
        [SerializeField] private string[] corpseKeywords = { "bag", "corpse", "屍袋", "屍體" };

        private bool isDisposing = false;
        private int disposedCount = 0;
        private bool hasLoggedCompletion = false;
        private Coroutine disposeCoroutine;

        public bool IsDisposing => isDisposing;
        public int DisposedCount => disposedCount;

        public event Action OnDisposalStarted;
        public event Action<GameObject> OnCorpseDisposed;
        public event Action<int> OnDisposalCompleted;

        private void Awake()
        {
            if (workshop == null) workshop = GetComponent<MX_Workshop>() ?? GetComponentInParent<MX_Workshop>();
            if (directionResolver == null) directionResolver = GetComponent<BossDirectionResolver>() ?? GetComponentInParent<BossDirectionResolver>();
        }

        [ContextMenu("測試：啟動工坊屍體處理")]
        public void StartCorpseDisposal()
        {
            StopCorpseDisposal();
            isDisposing = true;
            disposedCount = 0;
            hasLoggedCompletion = false;
            OnDisposalStarted?.Invoke();

            if (directionResolver != null)
            {
                directionResolver.CaptureWarningContext();
            }

            if (workshop != null && !workshop.IsFullPowerActive)
            {
                workshop.StartFullPowerWorkshop();
            }

            disposeCoroutine = StartCoroutine(DisposeRoutine());
        }

        public void StopCorpseDisposal()
        {
            if (disposeCoroutine != null)
            {
                StopCoroutine(disposeCoroutine);
                disposeCoroutine = null;
            }
            if (isDisposing)
            {
                isDisposing = false;
                RecordHybridMechanicResult("Stopped");
                OnDisposalCompleted?.Invoke(disposedCount);
            }
        }

        private IEnumerator DisposeRoutine()
        {
            while (disposedCount < maxDisposalsPerActivation)
            {
                GameObject target = FindNextCorpseObject();
                if (target == null)
                {
                    break;
                }

                string targetName = target.name;
                disposedCount++;
                OnCorpseDisposed?.Invoke(target);
                Destroy(target);

                DevToolsGMAndCsvLogger.Instance?.LogCorpseBagEnded(
                    bagId: targetName,
                    endReason: "WorkshopDisposed",
                    remainingBags: -1,
                    damageDealt: 0f
                );

                yield return new WaitForSeconds(processInterval);
            }

            isDisposing = false;
            disposeCoroutine = null;
            string outcome = disposedCount > 0 ? "Success" : "NoTarget";
            RecordHybridMechanicResult(outcome);
            OnDisposalCompleted?.Invoke(disposedCount);
        }

        private void RecordHybridMechanicResult(string outcome)
        {
            if (hasLoggedCompletion) return;
            hasLoggedCompletion = true;

            string workshopState = workshop != null ? (workshop.IsFullPowerActive ? "FullPower" : "Normal") : "None";
            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: "MX_WorkshopCorpseDisposal",
                outcome: outcome,
                value: disposedCount,
                detail: $"Disposed={disposedCount}/{maxDisposalsPerActivation},Workshop={workshopState}"
            );
        }

        private GameObject FindNextCorpseObject()
        {
            MonoBehaviour[] behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null || mb.gameObject == null) continue;

                string typeLower = mb.GetType().Name.ToLowerInvariant();
                string objLower = mb.gameObject.name.ToLowerInvariant();

                bool match = typeLower.Contains("oc_bag") || typeLower.Contains("bag") || typeLower.Contains("corpse");
                if (!match && corpseKeywords != null)
                {
                    for (int k = 0; k < corpseKeywords.Length; k++)
                    {
                        if (!string.IsNullOrEmpty(corpseKeywords[k]) && objLower.Contains(corpseKeywords[k].ToLowerInvariant()))
                        {
                            match = true;
                            break;
                        }
                    }
                }

                if (match) return mb.gameObject;
            }
            return null;
        }
    }
}