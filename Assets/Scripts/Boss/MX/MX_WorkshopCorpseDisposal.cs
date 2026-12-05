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

        [Header("圓鋸與障礙物 Prefab")]
        [SerializeField] private GameObject sawPrefab;
        [SerializeField] private GameObject debrisPrefab;

        [Header("時間軸節點（秒）")]
        [SerializeField] private float totalDuration = 13.0f;
        [SerializeField] private float lowerSaw1Time = 0.0f;
        [SerializeField] private float upperSawTime = 1.5f;
        [SerializeField] private float debris1Time = 5.0f;
        [SerializeField] private float debris2Time = 7.5f;
        [SerializeField] private float lowerSaw2Time = 11.0f;

        [Header("移動速度與高度設定")]
        [SerializeField] private float lowerSaw1Speed = 5f;
        [SerializeField] private float upperSawSpeed = 15f;
        [SerializeField] private float debrisSpeed = 6f;
        [SerializeField] private float lowerSaw2Speed = 15f;
        [SerializeField] private float lowerSawY = 1.2f;
        [SerializeField] private float upperSawY = 4.5f;
        [SerializeField] private float debrisY = 0f;
        [SerializeField] private float arenaHalfWidth = 10f;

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

            Debug.Log("<color=magenta>[MX_WorkshopCorpseDisposal] 工坊屍體處理啟動！0.0s 下半鋸(5,遠) -> 1.5s 上半鋸(15,反) -> 5.0s/7.5s 障礙物(6,反/順) -> 11.0s 下半鋸(15,新遠)</color>");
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
            bool s1Done = false;
            bool d1Done = false;
            bool d2Done = false;
            bool s2Done = false;

            while (elapsed < totalDuration)
            {
                if (!s0Done && elapsed >= lowerSaw1Time)
                {
                    s0Done = true;
                    SpawnSawAtSide(
                        side: RelativeSide.Far,
                        band: OC_Saw.SawLaneBand.LowerLane_0_to_3,
                        yPos: lowerSawY,
                        speed: lowerSaw1Speed,
                        owner: owner,
                        label: "LowerSaw_0.0s"
                    );
                }

                if (!s1Done && elapsed >= upperSawTime)
                {
                    s1Done = true;
                    SpawnSawAtSide(
                        side: RelativeSide.Opposite,
                        band: OC_Saw.SawLaneBand.UpperLane_2_5_to_10,
                        yPos: upperSawY,
                        speed: upperSawSpeed,
                        owner: owner,
                        label: "UpperSaw_1.5s"
                    );
                }

                if (!d1Done && elapsed >= debris1Time)
                {
                    d1Done = true;
                    SpawnDebrisAtSide(
                        side: RelativeSide.Opposite,
                        yPos: debrisY,
                        speed: debrisSpeed,
                        owner: owner,
                        label: "Debris_5.0s"
                    );
                }

                if (!d2Done && elapsed >= debris2Time)
                {
                    d2Done = true;
                    SpawnDebrisAtSide(
                        side: RelativeSide.SameSide,
                        yPos: debrisY,
                        speed: debrisSpeed,
                        owner: owner,
                        label: "Debris_7.5s"
                    );
                }

                if (!s2Done && elapsed >= lowerSaw2Time)
                {
                    s2Done = true;
                    if (directionResolver != null)
                    {
                        directionResolver.CaptureWarningContext();
                    }

                    SpawnSawAtSide(
                        side: RelativeSide.Far,
                        band: OC_Saw.SawLaneBand.LowerLane_0_to_3,
                        yPos: lowerSawY,
                        speed: lowerSaw2Speed,
                        owner: owner,
                        label: "LowerSaw_11.0s_NewFar"
                    );
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            isDisposing = false;
            disposeCoroutine = null;
            RecordHybridMechanicResult("Completed");
            OnDisposalCompleted?.Invoke(spawnedObjects.Count);
        }

        private void SpawnSawAtSide(
            RelativeSide side,
            OC_Saw.SawLaneBand band,
            float yPos,
            float speed,
            GameObject owner,
            string label)
        {
            if (sawPrefab == null) return;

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
            Debug.Log($"<color=red>[MX_WorkshopCorpseDisposal] 生成 {label}（方位={side}，起點 X={spawnX:F1}，方向={sweepDir}，速度={speed}）</color>");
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
            Debug.Log($"<color=yellow>[MX_WorkshopCorpseDisposal] 生成 {label}（方位={side}，起點 X={spawnX:F1}，方向={sweepDir}，速度={speed}）</color>");
        }

        private float ResolveSideX(RelativeSide side)
        {
            if (directionResolver != null)
            {
                Vector3 pos = directionResolver.GetPositionForSide(side, farOffset: arenaHalfWidth, sideOffset: arenaHalfWidth);
                return pos.x;
            }

            float centerX = bossTransform != null ? bossTransform.position.x : 0f;
            return side == RelativeSide.SameSide ? centerX + arenaHalfWidth : centerX - arenaHalfWidth;
        }

        private Vector2 ResolveSweepDirectionFromX(float spawnX)
        {
            float centerX = directionResolver != null && directionResolver.HasCachedWarning
                ? directionResolver.CachedWarningContext.warningOrigin.x
                : (bossTransform != null ? bossTransform.position.x : 0f);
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