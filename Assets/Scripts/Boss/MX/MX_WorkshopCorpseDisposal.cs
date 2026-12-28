using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_WorkshopCorpseDisposal : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

        [Header("場地寬度統一設定（B1.1 寬 17.8）")]
        [SerializeField] private bool useArenaWidth = true;
        [SerializeField] private float arenaWidth = 17.8f;
        [SerializeField] private float arenaCenterX = 0f;
        [SerializeField] private float edgeInset = 0f;

        [Header("圓鋸與障礙物 Prefab")]
        [SerializeField] private GameObject sawPrefab;
        [SerializeField] private GameObject debrisPrefab;

        [Header("時間軸節點（秒）")]
        [SerializeField] private float totalDuration = 13.0f;
        [SerializeField] private float lowerSaw1Time = 0.0f;
        [SerializeField] private float upperSawTime = 0.9f;         // 快鋸和慢鋸同時現身；啟動時間＝此值＋0.8s 預警（慢鋸走到畫面 1/4）
        [SerializeField] private float debris1Time = 5.0f;
        [SerializeField] private float debris2Time = 7.5f;
        [SerializeField] private float lowerSaw2Time = 11.0f;

        [Header("移動速度與高度設定")]
        [SerializeField] private float lowerSaw1Speed = 5f;
        [SerializeField] private float upperSawSpeed = 23f;        // 慢鋸走到畫面 1/2 時快鋸已離場
        [SerializeField] private float debrisSpeed = 6f;
        [SerializeField] private float lowerSaw2Speed = 15f;
        [SerializeField] private float lowerSawY = 1.2f;
        [SerializeField] private float upperSawY = 4.5f;
        [SerializeField] private float debrisY = 0f;
        [SerializeField] private float arenaHalfWidth = 8.9f;

        private readonly List<GameObject> spawnedObjects = new List<GameObject>();
        private bool isDisposing = false;
        private bool hasLoggedCompletion = false;
        private Coroutine disposeCoroutine;

        public bool IsDisposing => isDisposing;

        public event Action OnDisposalStarted;
        public event Action<string, RelativeSide> OnDisposalHazardSpawned;
        public event Action<int> OnDisposalCompleted;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
            if (directionResolver == null)
            {
                directionResolver = GetComponent<BossDirectionResolver>() ?? GetComponentInParent<BossDirectionResolver>();
            }
            if (bossTransform == null)
            {
                bossTransform = bossController != null ? bossController.transform : transform;
            }
        }

        private float GetEffectiveArenaWidth()
        {
            return Mathf.Max(0.1f, arenaWidth);
        }

        private float GetEffectiveArenaCenterX()
        {
            if (directionResolver != null)
            {
                return directionResolver.ArenaCenterX;
            }
            return arenaCenterX;
        }

        private float GetResolvedArenaHalfWidth()
        {
            if (!useArenaWidth) return Mathf.Max(0.1f, arenaHalfWidth);
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return Mathf.Max(0.1f, halfWidth - edgeInset);
        }

        [ContextMenu("測試：啟動工坊屍體處理（0/1.5/5/7.5/11s 序列）")]
        public void StartCorpseDisposal()
        {
            StopCorpseDisposal();

            isDisposing = true;
            hasLoggedCompletion = false;
            OnDisposalStarted?.Invoke();

            if (directionResolver != null)
            {
                directionResolver.CaptureWarningContext();
            }

            disposeCoroutine = StartCoroutine(DisposalTimelineRoutine());
        }

        public void StopCorpseDisposal()
        {
            if (disposeCoroutine != null)
            {
                StopCoroutine(disposeCoroutine);
                disposeCoroutine = null;
            }

            ClearSpawnedObjects();

            if (isDisposing)
            {
                isDisposing = false;
                RecordHybridMechanicResult("Stopped");
                OnDisposalCompleted?.Invoke(spawnedObjects.Count);
            }
        }

        private IEnumerator DisposalTimelineRoutine()
        {
            float elapsed = 0f;
            GameObject owner = bossTransform != null ? bossTransform.gameObject : gameObject;

            bool s0Done = false;
            bool d1Done = false;
            bool d2Done = false;
            bool s2Done = false;

            while (elapsed < totalDuration)
            {
                if (!s0Done && elapsed >= lowerSaw1Time)
                {
                    s0Done = true;
                    if (directionResolver != null)
                    {
                        directionResolver.CaptureWarningContext();
                    }
                    SpawnSawAtSide(RelativeSide.Far, OC_Saw.SawLaneBand.LowerLane_0_to_3, lowerSawY, lowerSaw1Speed, owner, "LowerSaw_0.0s");

                    // 快鋸同時現身讓玩家預先看到，啟動時間不變
                    OC_Saw upperSaw = SpawnSawAtSide(RelativeSide.Opposite, OC_Saw.SawLaneBand.UpperLane_2_5_to_10, upperSawY, upperSawSpeed, owner, "UpperSaw");
                    if (upperSaw != null) upperSaw.ExtendWarning(upperSawTime - lowerSaw1Time);
                }

                if (!d1Done && elapsed >= debris1Time)
                {
                    d1Done = true;
                    SpawnDebrisAtSide(RelativeSide.Opposite, debrisY, debrisSpeed, owner, "Debris_5.0s");
                }

                if (!d2Done && elapsed >= debris2Time)
                {
                    d2Done = true;
                    SpawnDebrisAtSide(RelativeSide.SameSide, debrisY, debrisSpeed, owner, "Debris_7.5s");
                }

                if (!s2Done && elapsed >= lowerSaw2Time)
                {
                    s2Done = true;
                    if (directionResolver != null)
                    {
                        directionResolver.CaptureWarningContext();
                    }

                    SpawnSawAtSide(RelativeSide.Far, OC_Saw.SawLaneBand.LowerLane_0_to_3, lowerSawY, lowerSaw2Speed, owner, "LowerSaw_11.0s_NewFar");
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            // 圓鋸與刮板都離場後才算結束
            while (spawnedObjects.Exists(o => o != null))
            {
                yield return null;
            }

            isDisposing = false;
            disposeCoroutine = null;
            RecordHybridMechanicResult("Completed");
            OnDisposalCompleted?.Invoke(spawnedObjects.Count);
        }

        private OC_Saw SpawnSawAtSide(
            RelativeSide side,
            OC_Saw.SawLaneBand band,
            float yPos,
            float speed,
            GameObject owner,
            string label)
        {
            if (sawPrefab == null) return null;

            float spawnX = ResolveSideX(side);
            Vector2 sweepDir = ResolveSweepDirectionFromX(spawnX);
            Vector3 spawnPos = new Vector3(spawnX, yPos, transform.position.z);

            GameObject sawObj = Instantiate(sawPrefab, spawnPos, Quaternion.identity);
            spawnedObjects.Add(sawObj);

            OC_Saw saw = sawObj.GetComponent<OC_Saw>();
            if (saw != null)
            {
                saw.Initialize(sweepDir, band, yPos);
                saw.Initialize(sweepDir, band, owner, speed);
            }

            OnDisposalHazardSpawned?.Invoke(label, side);
            return saw;
        }

        private void SpawnDebrisAtSide(
            RelativeSide side,
            float yPos,
            float speed,
            GameObject owner,
            string label)
        {
            if (debrisPrefab == null) return;

            float spawnX = ResolveSideX(side);
            Vector2 sweepDir = ResolveSweepDirectionFromX(spawnX);
            Vector3 spawnPos = new Vector3(spawnX, yPos, transform.position.z);

            GameObject debrisObj = Instantiate(debrisPrefab, spawnPos, Quaternion.identity);
            spawnedObjects.Add(debrisObj);

            OC_SweepDebris debris = debrisObj.GetComponent<OC_SweepDebris>();
            if (debris != null)
            {
                debris.Initialize(sweepDir, owner);
            }

            OnDisposalHazardSpawned?.Invoke(label, side);
        }

        private float ResolveSideX(RelativeSide side)
        {
            float halfWidth = GetResolvedArenaHalfWidth();
            if (directionResolver != null)
            {
                Vector3 pos = directionResolver.GetPositionForSide(side, farOffset: halfWidth, sideOffset: halfWidth);
                return pos.x;
            }

            float centerX = GetEffectiveArenaCenterX();
            return side == RelativeSide.SameSide ? centerX + halfWidth : centerX - halfWidth;
        }

        private Vector2 ResolveSweepDirectionFromX(float spawnX)
        {
            float centerX = GetEffectiveArenaCenterX();
            return spawnX >= centerX ? Vector2.left : Vector2.right;
        }

        private void ClearSpawnedObjects()
        {
            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Destroy(spawnedObjects[i]);
                }
            }
            spawnedObjects.Clear();
        }

        private void RecordHybridMechanicResult(string outcome)
        {
            if (hasLoggedCompletion) return;
            hasLoggedCompletion = true;

            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: "MX_WorkshopCorpseDisposal",
                outcome: outcome,
                value: spawnedObjects.Count,
                detail: $"SpawnedCount={spawnedObjects.Count},Timeline=0.0/1.5/5.0/7.5/11.0s"
            );
        }
    }
}