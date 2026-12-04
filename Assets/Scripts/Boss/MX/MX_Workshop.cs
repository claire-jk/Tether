using System;
using System.Collections;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Workshop : MonoBehaviour
    {
        [Header("工坊全力運轉參數")]
        [SerializeField] private float fullPowerDuration = 8.0f;
        [SerializeField] private float cycleInterval = 2.0f;
        [SerializeField] private Transform[] workshopNodes;
        [SerializeField] private GameObject[] activeMachineryObjects;

        private bool isFullPowerActive = false;
        private int currentCycleCount = 0;
        private Coroutine workshopCoroutine;

        public bool IsFullPowerActive => isFullPowerActive;
        public int CurrentCycleCount => currentCycleCount;

        public event Action OnWorkshopStarted;
        public event Action<int> OnWorkshopCycleTick;
        public event Action OnWorkshopStopped;

        [ContextMenu("測試：啟動工坊全力運轉")]
        public void StartFullPowerWorkshop()
        {
            StopFullPowerWorkshop();

            isFullPowerActive = true;
            currentCycleCount = 0;
            SetMachineryActive(true);

            OnWorkshopStarted?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉啟動！</color>");

            workshopCoroutine = StartCoroutine(FullPowerRoutine());
        }

        [ContextMenu("測試：停止工坊全力運轉")]
        public void StopFullPowerWorkshop()
        {
            if (workshopCoroutine != null)
            {
                StopCoroutine(workshopCoroutine);
                workshopCoroutine = null;
            }

            if (!isFullPowerActive) return;

            isFullPowerActive = false;
            SetMachineryActive(false);
            OnWorkshopStopped?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉已停止。</color>");
        }

        private IEnumerator FullPowerRoutine()
        {
            float elapsed = 0f;
            float cycleTimer = 0f;

            while (elapsed < fullPowerDuration)
            {
                elapsed += Time.deltaTime;
                cycleTimer += Time.deltaTime;

                if (cycleTimer >= cycleInterval)
                {
                    cycleTimer -= cycleInterval;
                    currentCycleCount++;
                    OnWorkshopCycleTick?.Invoke(currentCycleCount);
                }

                yield return null;
            }

            StopFullPowerWorkshop();
        }

        private void SetMachineryActive(bool active)
        {
            if (activeMachineryObjects == null) return;
            for (int i = 0; i < activeMachineryObjects.Length; i++)
            {
                if (activeMachineryObjects[i] != null)
                {
                    activeMachineryObjects[i].SetActive(active);
                }
            }
        }
    }
}