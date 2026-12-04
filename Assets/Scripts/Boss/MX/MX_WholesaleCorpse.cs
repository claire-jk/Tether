using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_WholesaleCorpse : MonoBehaviour
    {
        [Header("批發屍塊結算設定")]
        [SerializeField] private float settlementDuration = 18.0f;   // 18 秒結算
        [SerializeField] private float damagePerRemainingBag = 10f; // 每個剩餘屍袋 10 點全場傷害
        [SerializeField] private string[] bagObjectKeywords = { "bag", "corpse", "屍袋" };

        private bool isSettling = false;
        private float remainingTime = 0f;
        private bool hasLoggedSettlement = false;
        private Coroutine settleCoroutine;

        public bool IsSettling => isSettling;
        public float RemainingTime => remainingTime;

        public event Action OnWholesaleStarted;
        public event Action<int, float> OnWholesaleSettled; // (剩餘屍袋數, 總全場傷害)
        public event Action OnWholesaleEnded;

        [ContextMenu("測試：啟動批發屍塊（18 秒結算）")]
        public void StartWholesaleSettlement()
        {
            StopWholesaleSettlement();

            isSettling = true;
            remainingTime = settlementDuration;
            hasLoggedSettlement = false;
            OnWholesaleStarted?.Invoke();
            Debug.Log($"<color=yellow>[MX_WholesaleCorpse] 批發屍塊啟動！{settlementDuration:F0} 秒後結算，每個剩餘屍袋造成 {damagePerRemainingBag} 點全場傷害。</color>");

            settleCoroutine = StartCoroutine(SettlementRoutine());
        }

        public void StopWholesaleSettlement()
        {
            if (settleCoroutine != null)
            {
                StopCoroutine(settleCoroutine);
                settleCoroutine = null;
            }
            if (isSettling)
            {
                isSettling = false;
                remainingTime = 0f;
                OnWholesaleEnded?.Invoke();
            }
        }

        private IEnumerator SettlementRoutine()
        {
            remainingTime = settlementDuration;
            while (remainingTime > 0f)
            {
                remainingTime -= Time.deltaTime;
                yield return null;
            }

            remainingTime = 0f;
            int remainingBags = CountRemainingBags();
            float totalDamage = remainingBags * damagePerRemainingBag;

            Debug.Log($"<color=red>[MX_WholesaleCorpse] 18 秒結算！剩餘屍袋 {remainingBags} 個，造成 {totalDamage} 點全場傷害！</color>");

            if (totalDamage > 0f)
            {
                ApplyArenaWideDamage(totalDamage);
            }

            if (!hasLoggedSettlement)
            {
                hasLoggedSettlement = true;
                DevToolsGMAndCsvLogger.Instance?.LogCorpseBagEnded(
                    bagId: "WholesaleBatch_18s",
                    endReason: "WholesaleSettled",
                    remainingBags: remainingBags,
                    damageDealt: totalDamage
                );
                DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                    mechanicName: "MX_WholesaleCorpse",
                    outcome: totalDamage > 0f ? "DamageDealt" : "NoRemainingBags",
                    value: totalDamage,
                    detail: $"RemainingBags={remainingBags},DamagePerBag={damagePerRemainingBag:F1}"
                );
            }

            isSettling = false;
            settleCoroutine = null;
            OnWholesaleSettled?.Invoke(remainingBags, totalDamage);
            OnWholesaleEnded?.Invoke();
        }

        private int CountRemainingBags()
        {
            List<GameObject> matched = new List<GameObject>();
            MonoBehaviour[] behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>();

            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null || mb.gameObject == null) continue;

                string typeLower = mb.GetType().Name.ToLowerInvariant();
                string objLower = mb.gameObject.name.ToLowerInvariant();

                bool isBag = typeLower.Contains("oc_bag") || typeLower.Contains("bag");
                if (!isBag && bagObjectKeywords != null)
                {
                    for (int k = 0; k < bagObjectKeywords.Length; k++)
                    {
                        if (!string.IsNullOrEmpty(bagObjectKeywords[k]) && objLower.Contains(bagObjectKeywords[k].ToLowerInvariant()))
                        {
                            isBag = true;
                            break;
                        }
                    }
                }

                if (isBag && !matched.Contains(mb.gameObject))
                {
                    matched.Add(mb.gameObject);
                }
            }

            return matched.Count;
        }

        private static void ApplyArenaWideDamage(float damage)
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