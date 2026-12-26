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

            BossHarvestState harvest = new BossHarvestState(bossController);
            bool entered = false;

            try
            {
                harvest.Enter();
                entered = true;

                float elapsed = 0f;
                while (elapsed < maxDuration && bossController != null && bossController.IsAlive)
                {
                    harvest.LogicUpdate();

                    if (bossController.StateMachine == null || bossController.StateMachine.CurrentState != harvest)
                    {
                        break;
                    }

                    yield return new WaitForFixedUpdate();

                    if (bossController == null || !bossController.IsAlive) break;
                    harvest.PhysicsUpdate();

                    if (bossController.StateMachine == null || bossController.StateMachine.CurrentState != harvest)
                    {
                        break;
                    }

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

        [Header("批發屍塊時序與傷害設定")]
        [SerializeField] private float settlementDuration = 18.0f;       // 18 秒結算
        [SerializeField] private float[] waveDropTimes = { 0f, 6f, 12f }; // 0 / 6 / 12 秒三波
        [SerializeField] private int bagsPerWave = 5;                   // 每波 5 個地面屍袋
        [SerializeField] private float damagePerRemainingBag = 10f;     // 每個剩餘屍袋 10 點全場傷害
        [SerializeField] private float maxHarvestStepDuration = 4.0f;    // 單次採集流程安全上限

        [Header("地面落點與重疊引爆設定")]
        [SerializeField] private Transform[] waveSpawnPoints;
        [SerializeField] private float groundY = 0f;
        [SerializeField] private float waveStartX = -6f;
        [SerializeField] private float waveSpacingX = 3f;
        [SerializeField] private float overlapDetonateRadius = 1.1f;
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
        public event Action<int, int> OnWaveSpawned;               // (波次索引, 該波生成數量)
        public event Action<int, float> OnWholesaleSettled;         // (剩餘屍袋數, 總全場傷害)
        public event Action OnWholesaleEnded;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
        }

        [ContextMenu("測試：啟動批發屍塊（0/6/12s 各5袋 + 採集，18s 結算）")]
        public void StartWholesaleSettlement()
        {
            StopWholesaleSettlement();

            isSettling = true;
            remainingTime = settlementDuration;
            hasLoggedSettlement = false;
            trackedBags.Clear();

            OnWholesaleStarted?.Invoke();
            Debug.Log($"<color=yellow>[MX_WholesaleCorpse] 批發屍塊啟動！0 / 6 / 12 秒各落 {bagsPerWave} 個地面屍袋並同時施放材料採集，{settlementDuration:F0} 秒結算。</color>");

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

            while (elapsed < settlementDuration)
            {
                while (nextWaveIndex < waves.Length && elapsed >= waves[nextWaveIndex])
                {
                    SpawnWaveBagsAndHarvest(nextWaveIndex);
                    nextWaveIndex++;
                }

                elapsed += Time.deltaTime;
                remainingTime = Mathf.Max(0f, settlementDuration - elapsed);
                yield return null;
            }

            while (nextWaveIndex < waves.Length)
            {
                SpawnWaveBagsAndHarvest(nextWaveIndex);
                nextWaveIndex++;
            }

            remainingTime = 0f;
            int remainingBags = CountAliveTrackedBags();
            float totalDamage = remainingBags * damagePerRemainingBag;

            Debug.Log($"<color=red>[MX_WholesaleCorpse] 18 秒結算！清單剩餘屍袋 {remainingBags} 個，造成 {totalDamage} 點全場傷害！</color>");

            if (totalDamage > 0f)
            {
                // 結算是全場傷害，爆炸閃光也蓋滿整個場地
                foreach (OC_Bag bag in trackedBags)
                {
                    if (bag != null && bag.IsAlive) ExplosionRangeVisual.Burst(bag.transform.position, 10f);
                }
                ApplyArenaWideDamage(totalDamage);
            }

            CleanupTrackedBagsAtSettlement();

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

        private void SpawnWaveBagsAndHarvest(int waveIndex)
        {
            int count = Mathf.Max(1, bagsPerWave);
            int spawnedCount = 0;

            for (int i = 0; i < count; i++)
            {
                Vector3 landingPos = ResolveLandingPosition(waveIndex, i, count);
                DetonateExistingBagsAt(landingPos, overlapDetonateRadius);

                if (bagPrefab != null)
                {
                    GameObject bagObj = Instantiate(bagPrefab, landingPos, Quaternion.identity);
                    OC_Bag bagComp = bagObj.GetComponent<OC_Bag>();
                    if (bagComp == null)
                    {
                        bagComp = bagObj.AddComponent<OC_Bag>();
                    }

                    bagComp.SetDisableSelfFuse(true);
                    bagComp.BeginDropSequence(landingPos, bagDropDuration, allowDamageWhileDropping: false);
                    trackedBags.Add(bagComp);
                    spawnedCount++;
                }
            }

            OnWaveSpawned?.Invoke(waveIndex, spawnedCount);
            Debug.Log($"<color=cyan>[MX_WholesaleCorpse] 第 {waveIndex + 1} 波落下 {spawnedCount} 個地面屍袋，同步施放材料採集（OC_Harvest）！</color>");

            activeHarvestCoroutines.Add(StartCoroutine(TriggerHarvestStepRoutine()));
        }

        private IEnumerator TriggerHarvestStepRoutine()
        {
            if (bossController == null) yield break;

            HarvestStepExecutor executor = new HarvestStepExecutor(bossController, maxHarvestStepDuration);
            yield return executor.ExecuteRoutine();
        }

        private Vector3 ResolveLandingPosition(int waveIndex, int indexInWave, int totalInWave)
        {
            if (waveSpawnPoints != null && waveSpawnPoints.Length > 0)
            {
                int anchorIdx = (waveIndex * totalInWave + indexInWave) % waveSpawnPoints.Length;
                Transform anchor = waveSpawnPoints[anchorIdx];
                if (anchor != null)
                {
                    return anchor.position;
                }
            }

            float x = waveStartX + indexInWave * waveSpacingX;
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

        private void DetonateExistingBagsAt(Vector3 position, float radius)
        {
            PruneNullOrDeadBags();
            float r = Mathf.Max(0.1f, radius);

            for (int i = trackedBags.Count - 1; i >= 0; i--)
            {
                OC_Bag existing = trackedBags[i];
                if (existing == null || !existing.IsAlive)
                {
                    trackedBags.RemoveAt(i);
                    continue;
                }

                float dist = Vector2.Distance(existing.transform.position, position);
                if (dist <= r)
                {
                    trackedBags.RemoveAt(i);
                    existing.Explode();
                }
            }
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

        private void CleanupTrackedBagsAtSettlement()
        {
            for (int i = trackedBags.Count - 1; i >= 0; i--)
            {
                if (trackedBags[i] != null)
                {
                    trackedBags[i].ForceClearWithoutExplosion();
                    Destroy(trackedBags[i].gameObject);
                }
            }
            trackedBags.Clear();
        }

        private void ApplyArenaWideDamage(float damage)
        {
            if (damage <= 0f) return;

            GameObject attacker = bossController != null ? bossController.gameObject : gameObject;
            PlayerController[] players = UnityEngine.Object.FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                PlayerController player = players[i];
                if (player == null) continue;

                IDamageable damageable = player.GetComponent<IDamageable>() ?? player.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject root = damageable is Component comp ? comp.gameObject : player.gameObject;
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: damage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: attacker,
                    hitDirection: Vector2.zero,
                    canBeParried: true,
                    attackId: "MX_WHOLESALE_CORPSE",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }
        }
    }
}