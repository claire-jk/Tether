using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Workshop : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

        [Header("工坊全力運轉時間軸（秒）")]
        [SerializeField] private float totalDuration = 8.0f;
        [SerializeField] private float lowerSawWarningTime = 0.0f;
        [SerializeField] private float lowerSawLaunchTime = 0.8f;
        [SerializeField] private float debrisWarningTime = 2.0f;
        [SerializeField] private float debrisLaunchTime = 3.0f;
        [SerializeField] private float upperSawWarningTime = 5.0f;
        [SerializeField] private float upperSawLaunchTime = 5.8f;

        [Header("老卡爾遠側退位與生成位置設定")]
        [SerializeField] private float farRetreatOffset = 7.5f;
        [SerializeField] private float farSpawnX = 9.5f;
        [SerializeField] private float lowerSawY = 1.2f;
        [SerializeField] private float debrisY = 0f;
        [SerializeField] private float upperSawY = 4.5f;

        [Header("圓鋸與障礙物 Prefab")]
        [SerializeField] private GameObject sawPrefab;
        [SerializeField] private GameObject debrisPrefab;
        [SerializeField] private GameObject[] activeMachineryObjects;

        private readonly List<GameObject> spawnedObjects = new List<GameObject>();
        private bool isFullPowerActive = false;
        private Coroutine workshopCoroutine;

        public bool IsFullPowerActive => isFullPowerActive;

        public event Action OnWorkshopStarted;
        public event Action<string> OnWorkshopStageTriggered;
        public event Action OnWorkshopStopped;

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

        [ContextMenu("測試：啟動工坊全力運轉")]
        public void StartFullPowerWorkshop()
        {
            StopFullPowerWorkshop();

            isFullPowerActive = true;
            SetMachineryActive(true);

            if (directionResolver != null)
            {
                directionResolver.CaptureWarningContext();
            }

            RetreatBossToFarSide();
            OnWorkshopStarted?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉啟動！老卡爾退至遠側，所有物件自遠側生成。</color>");

            workshopCoroutine = StartCoroutine(WorkshopTimelineRoutine());
        }

        [ContextMenu("測試：停止工坊全力運轉")]
        public void StopFullPowerWorkshop()
        {
            if (workshopCoroutine != null)
            {
                StopCoroutine(workshopCoroutine);
                workshopCoroutine = null;
            }

            ClearSpawnedObjects();

            if (!isFullPowerActive) return;

            isFullPowerActive = false;
            SetMachineryActive(false);
            OnWorkshopStopped?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉已停止。</color>");
        }

        private void RetreatBossToFarSide()
        {
            if (bossTransform == null) return;

            Vector3 farPos = directionResolver != null
                ? directionResolver.GetPositionForSide(RelativeSide.Far, farOffset: farRetreatOffset, yPos: bossTransform.position.y)
                : (bossTransform.position + Vector3.right * farRetreatOffset);

            bossTransform.position = new Vector3(farPos.x, bossTransform.position.y, bossTransform.position.z);
        }

        private float ResolveFarSpawnX()
        {
            if (directionResolver != null && directionResolver.HasCachedWarning)
            {
                Vector3 farSidePos = directionResolver.GetPositionForSide(RelativeSide.Far, farOffset: farRetreatOffset);
                return farSidePos.x;
            }

            if (bossTransform != null)
            {
                return bossTransform.position.x;
            }

            return farSpawnX;
        }

        private Vector2 ResolveSweepDirectionFromX(float spawnX)
        {
            float centerX = directionResolver != null && directionResolver.HasCachedWarning
                ? directionResolver.CachedWarningContext.warningOrigin.x
                : 0f;
            return spawnX >= centerX ? Vector2.left : Vector2.right;
        }

        private IEnumerator WorkshopTimelineRoutine()
        {
            float elapsed = 0f;
            float spawnX = ResolveFarSpawnX();
            Vector2 sweepDir = ResolveSweepDirectionFromX(spawnX);
            GameObject owner = bossTransform != null ? bossTransform.gameObject : gameObject;

            OC_Saw lowerSawComp = null;
            OC_SweepDebris debrisComp = null;
            bool debrisLaunched = false;
            OC_Saw upperSawComp = null;

            bool lowerWarned = false;
            bool lowerLaunched = false;
            bool debrisWarned = false;
            bool upperWarned = false;
            bool upperLaunched = false;

            while (elapsed < totalDuration)
            {
                if (!lowerWarned && elapsed >= lowerSawWarningTime)
                {
                    lowerWarned = true;
                    lowerSawComp = SpawnSaw(spawnX, lowerSawY, sweepDir, OC_Saw.SawLaneBand.LowerLane_0_to_3, owner);
                    OnWorkshopStageTriggered?.Invoke("LowerSawWarning_0.0s");
                    Debug.Log("<color=yellow>[MX_Workshop] 0.0s 下半場圓鋸預警！</color>");
                }

                if (!lowerLaunched && elapsed >= lowerSawLaunchTime)
                {
                    lowerLaunched = true;
                    if (lowerSawComp != null)
                    {
                        lowerSawComp.Initialize(sweepDir, OC_Saw.SawLaneBand.LowerLane_0_to_3, owner);
                    }
                    OnWorkshopStageTriggered?.Invoke("LowerSawLaunch_0.8s");
                    Debug.Log("<color=red>[MX_Workshop] 0.8s 下半場圓鋸放出！</color>");
                }

                if (!debrisWarned && elapsed >= debrisWarningTime)
                {
                    debrisWarned = true;
                    debrisComp = SpawnDebrisWarning(spawnX, debrisY, sweepDir, owner);
                    OnWorkshopStageTriggered?.Invoke("DebrisWarning_2.0s");
                    Debug.Log("<color=yellow>[MX_Workshop] 2.0s 障礙物預警！</color>");
                }

                if (!debrisLaunched && elapsed >= debrisLaunchTime)
                {
                    debrisLaunched = true;
                    if (debrisComp != null)
                    {
                        debrisComp.enabled = true;
                        debrisComp.Initialize(sweepDir, owner);
                    }
                    OnWorkshopStageTriggered?.Invoke("DebrisLaunch_3.0s");
                    Debug.Log("<color=red>[MX_Workshop] 3.0s 障礙物放出！</color>");
                }

                if (!upperWarned && elapsed >= upperSawWarningTime)
                {
                    upperWarned = true;
                    upperSawComp = SpawnSaw(spawnX, upperSawY, sweepDir, OC_Saw.SawLaneBand.UpperLane_2_5_to_10, owner);
                    OnWorkshopStageTriggered?.Invoke("UpperSawWarning_5.0s");
                    Debug.Log("<color=yellow>[MX_Workshop] 5.0s 上半場圓鋸預警！</color>");
                }

                if (!upperLaunched && elapsed >= upperSawLaunchTime)
                {
                    upperLaunched = true;
                    if (upperSawComp != null)
                    {
                        upperSawComp.Initialize(sweepDir, OC_Saw.SawLaneBand.UpperLane_2_5_to_10, owner);
                    }
                    OnWorkshopStageTriggered?.Invoke("UpperSawLaunch_5.8s");
                    Debug.Log("<color=red>[MX_Workshop] 5.8s 上半場圓鋸放出！</color>");
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            workshopCoroutine = null;
            StopFullPowerWorkshop();
        }

        private OC_Saw SpawnSaw(float spawnX, float yPos, Vector2 dir, OC_Saw.SawLaneBand band, GameObject owner)
        {
            if (sawPrefab == null) return null;

            Vector3 pos = new Vector3(spawnX, yPos, transform.position.z);
            GameObject sawObj = Instantiate(sawPrefab, pos, Quaternion.identity);
            spawnedObjects.Add(sawObj);

            OC_Saw saw = sawObj.GetComponent<OC_Saw>();
            if (saw != null)
            {
                saw.Initialize(dir, band, yPos);
                saw.Initialize(dir, band, owner);
            }
            return saw;
        }

        private OC_SweepDebris SpawnDebrisWarning(float spawnX, float yPos, Vector2 dir, GameObject owner)
        {
            if (debrisPrefab == null) return null;

            Vector3 pos = new Vector3(spawnX, yPos, transform.position.z);
            GameObject debrisObj = Instantiate(debrisPrefab, pos, Quaternion.identity);
            spawnedObjects.Add(debrisObj);

            OC_SweepDebris debris = debrisObj.GetComponent<OC_SweepDebris>();
            if (debris != null)
            {
                debris.Initialize(dir, owner);
                debris.enabled = false;
            }
            return debris;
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
    }
}