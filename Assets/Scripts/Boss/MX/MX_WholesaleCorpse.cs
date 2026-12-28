using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    /// <summary>
    /// 可重用的材料採集步驟執行器：負責完整驅動 BossHarvestState（含 LogicUpdate 與 PhysicsUpdate），
    /// 避免外部呼叫者只呼叫 LogicUpdate 導致衝刺位移與撞破屍袋失效。
    /// </summary>
    public sealed class HarvestStepExecutor
    {
        private readonly BossController bossController;
        private readonly float maxDuration;

        public HarvestStepExecutor(BossController bossController, float maxDuration = 4.0f)
        {
            this.bossController = bossController;
            this.maxDuration = Mathf.Max(0.1f, maxDuration);
        }

        public IEnumerator ExecuteRoutine()
        {
            if (bossController == null || !bossController.IsAlive) yield break;

            BossHarvestState harvest = new BossHarvestState(bossController) { RunAsSubStep = true };
            bool entered = false;

            try
            {
                harvest.Enter();
                entered = true;

                float elapsed = 0f;
                while (elapsed < maxDuration && bossController != null && bossController.IsAlive)
                {
                    harvest.LogicUpdate();

                    // 這裡的 CurrentState 是批發屍塊本身，不能拿來判斷，要看材料採集做完了沒
                    if (harvest.IsFinished || bossController.IsInBreakdown) break;

                    yield return new WaitForFixedUpdate();

                    if (bossController == null || !bossController.IsAlive) break;
                    harvest.PhysicsUpdate();

                    // 這裡的 CurrentState 是批發屍塊本身，不能拿來判斷，要看材料採集做完了沒
                    if (harvest.IsFinished || bossController.IsInBreakdown) break;

                    elapsed += Time.fixedDeltaTime;
                }
            }
            finally
            {
                if (entered)
                {
                    harvest.Exit();
                }
            }
        }
    }

    public class MX_WholesaleCorpse : MonoBehaviour
    {
        [Header("核心引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private GameObject bagPrefab;

        [Header("批發屍塊時序設定")]
        [SerializeField] private float settlementDuration = 18.0f;       // 18 秒結算：剩下的屍袋各自爆炸
        [SerializeField] private float[] waveDropTimes = { 0f, 6f, 12f }; // 材料採集施放時間；屍袋只在第一次落下
        [SerializeField] private int bagsPerWave = 5;                   // 開場落下的地面屍袋數
        [SerializeField] private float settlementWarningSec = 0.5f;     // 結算爆炸前閃爍並顯示範圍
        [SerializeField] private float maxHarvestStepDuration = 4.0f;    // 單次採集流程安全上限

        [Header("地面落點與重疊引爆設定")]
        [SerializeField] private Transform[] waveSpawnPoints;
        [SerializeField] private float groundY = 0f;
        [SerializeField] private float waveStartX = -6f;
        [SerializeField] private float waveSpacingX = 3f;
        [SerializeField] private float bagDropDuration = 0.6f;

        private readonly List<OC_Bag> trackedBags = new List<OC_Bag>();
        private readonly List<Coroutine> activeHarvestCoroutines = new List<Coroutine>();
        private bool isSettling = false;
        private float remainingTime = 0f;
        private bool hasLoggedSettlement = false;
        private Coroutine settleCoroutine;

        public bool IsSettling => isSettling;
        public float RemainingTime => remainingTime;
        public int TrackedBagCount => CountAliveTrackedBags();

        public event Action OnWholesaleStarted;
        public event Action<int, int> OnWaveSpawned;               // (採集次序, 生成屍袋數量)
        public event Action<int, float> OnWholesaleSettled;         // (剩餘屍袋數, 全場傷害；已取消全場傷害，恆為 0)
        public event Action OnWholesaleEnded;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
        }

        [ContextMenu("測試：啟動批發屍塊（開場 5 袋，0/6/12s 採集，18s 剩餘屍袋爆炸）")]
        public void StartWholesaleSettlement()
        {
            StopWholesaleSettlement();

            isSettling = true;
            remainingTime = settlementDuration;
            hasLoggedSettlement = false;
            trackedBags.Clear();

            OnWholesaleStarted?.Invoke();
            Debug.Log($"<color=yellow>[MX_WholesaleCorpse] 批發屍塊啟動！開場落 {bagsPerWave} 個地面屍袋，0 / 6 / 12 秒施放材料採集，{settlementDuration:F0} 秒剩餘屍袋爆炸。</color>");

            settleCoroutine = StartCoroutine(WholesaleTimelineRoutine());
        }

        public void StopWholesaleSettlement()
        {
            if (settleCoroutine != null)
            {
                StopCoroutine(settleCoroutine);
                settleCoroutine = null;
            }

            for (int i = activeHarvestCoroutines.Count - 1; i >= 0; i--)
            {
                if (activeHarvestCoroutines[i] != null)
                {
                    StopCoroutine(activeHarvestCoroutines[i]);
                }
            }
            activeHarvestCoroutines.Clear();

            for (int i = trackedBags.Count - 1; i >= 0; i--)
            {
                if (trackedBags[i] != null)
                {
                    Destroy(trackedBags[i].gameObject);
                }
            }
            trackedBags.Clear();

            if (isSettling)
            {
                isSettling = false;
                remainingTime = 0f;
                OnWholesaleEnded?.Invoke();
            }
        }

        private IEnumerator WholesaleTimelineRoutine()
        {
            float elapsed = 0f;
            int nextWaveIndex = 0;
            float[] waves = (waveDropTimes != null && waveDropTimes.Length > 0)
                ? waveDropTimes
                : new[] { 0f, 6f, 12f };

            bool settlementWarned = false;
            int remainingBags = 0;

            while (elapsed < settlementDuration)
            {
                while (nextWaveIndex < waves.Length && elapsed >= waves[nextWaveIndex])
                {
                    RunWave(nextWaveIndex);
                    nextWaveIndex++;
                }

                if (!settlementWarned && elapsed >= settlementDuration - settlementWarningSec)
                {
                    settlementWarned = true;
                    remainingBags = DetonateRemainingBags();
                }

                elapsed += Time.deltaTime;
                remainingTime = Mathf.Max(0f, settlementDuration - elapsed);
                yield return null;
            }

            if (!settlementWarned) remainingBags = DetonateRemainingBags();
            remainingTime = 0f;

            // 屍袋都炸完才算結束；提早回報會讓狀態離開時把屍袋清掉
            while (CountAliveTrackedBags() > 0)
            {
                yield return null;
            }

            if (!hasLoggedSettlement)
            {
                hasLoggedSettlement = true;
                DevToolsGMAndCsvLogger.Instance?.LogCorpseBagEnded(
                    bagId: "WholesaleBatch_18s",
                    endReason: "WholesaleSettled",
                    remainingBags: remainingBags,
                    damageDealt: 0f
                );
                DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                    mechanicName: "MX_WholesaleCorpse",
                    outcome: remainingBags > 0 ? "BagsExploded" : "NoRemainingBags",
                    value: remainingBags,
                    detail: $"RemainingBags={remainingBags}"
                );
            }

            isSettling = false;
            settleCoroutine = null;
            OnWholesaleSettled?.Invoke(remainingBags, 0f);
            OnWholesaleEnded?.Invoke();
        }

        private void RunWave(int waveIndex)
        {
            // 屍袋只在第一次落下，之後的波次不重置，打掉的位置維持安全
            int spawnedCount = waveIndex == 0 ? SpawnBags() : 0;

            OnWaveSpawned?.Invoke(waveIndex, spawnedCount);
            Debug.Log($"<color=cyan>[MX_WholesaleCorpse] 第 {waveIndex + 1} 次材料採集（OC_Harvest），本次落下 {spawnedCount} 個地面屍袋。</color>");

            activeHarvestCoroutines.Add(StartCoroutine(TriggerHarvestStepRoutine()));
        }

        private int SpawnBags()
        {
            if (bagPrefab == null) return 0;

            int count = Mathf.Max(1, bagsPerWave);
            for (int i = 0; i < count; i++)
            {
                Vector3 landingPos = ResolveLandingPosition(i);
                GameObject bagObj = Instantiate(bagPrefab, landingPos, Quaternion.identity);
                OC_Bag bagComp = bagObj.GetComponent<OC_Bag>();
                if (bagComp == null)
                {
                    bagComp = bagObj.AddComponent<OC_Bag>();
                }

                bagComp.SetDisableSelfFuse(true);
                bagComp.BeginDropSequence(landingPos, bagDropDuration, allowDamageWhileDropping: false);
                trackedBags.Add(bagComp);
            }
            return count;
        }

        /// <summary>讓沒被打掉的屍袋各自爆炸（只炸屍袋本身的半徑），回傳數量。</summary>
        private int DetonateRemainingBags()
        {
            PruneNullOrDeadBags();
            int count = trackedBags.FindAll(bag => !bag.IsBroken).Count; // 正在被打爆的不算剩餘
            foreach (OC_Bag bag in trackedBags)
            {
                bag.TriggerDelayedExplosion(settlementWarningSec, "WholesaleSettled");
            }
            Debug.Log($"<color=red>[MX_WholesaleCorpse] 結算：剩餘屍袋 {count} 個各自爆炸。</color>");
            return count;
        }

        private IEnumerator TriggerHarvestStepRoutine()
        {
            if (bossController == null) yield break;

            HarvestStepExecutor executor = new HarvestStepExecutor(bossController, maxHarvestStepDuration);
            yield return executor.ExecuteRoutine();
        }

        private Vector3 ResolveLandingPosition(int index)
        {
            if (waveSpawnPoints != null && waveSpawnPoints.Length > 0)
            {
                int anchorIdx = index % waveSpawnPoints.Length;
                Transform anchor = waveSpawnPoints[anchorIdx];
                if (anchor != null)
                {
                    return anchor.position;
                }
            }

            float x = waveStartX + index * waveSpacingX;
            return new Vector3(x, groundY + GetBagBottomToPivot(), transform.position.z);
        }

        /// <summary>屍袋判定框底部到物件中心的距離，讓屍袋落地時底部貼齊 groundY 而不是陷進地面。</summary>
        private float GetBagBottomToPivot()
        {
            if (bagPrefab == null) return 0f;
            BoxCollider2D box = bagPrefab.GetComponent<BoxCollider2D>();
            if (box == null) return 0f;
            float scaleY = Mathf.Abs(bagPrefab.transform.localScale.y);
            return (box.size.y * 0.5f - box.offset.y) * scaleY;
        }

        private void PruneNullOrDeadBags()
        {
            for (int i = trackedBags.Count - 1; i >= 0; i--)
            {
                if (trackedBags[i] == null || !trackedBags[i].IsAlive)
                {
                    trackedBags.RemoveAt(i);
                }
            }
        }

        private int CountAliveTrackedBags()
        {
            PruneNullOrDeadBags();
            return trackedBags.Count;
        }

    }
}