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

        [SerializeField] private float leapDuration = 0.7f;    // 退到場邊的跳躍時間
        [SerializeField] private float leapHeight = 3.0f;
        private bool isLeaping = false;
        private Vector3 leapStartPos;
        private float leapGravityScale = 1f;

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

            OnWorkshopStarted?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉啟動！以場地遠側為基準退位與生成。</color>");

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

            EndLeap();
            ClearSpawnedObjects();

            if (!isFullPowerActive) return;

            isFullPowerActive = false;
            SetMachineryActive(false);
            OnWorkshopStopped?.Invoke();
            Debug.Log("<color=magenta>[MX_Workshop] 工坊全力運轉已停止。</color>");
        }

        /// <summary>跳到遠側場邊；落地後才開始時間軸。</summary>
        private IEnumerator LeapToFarSideRoutine()
        {
            if (bossTransform == null) yield break;

            // 站在遠側牆內，而不是牆上：場地只有 17.8 寬，站到牆的 x 會一半在場外而掉下去
            float targetX = directionResolver != null
                ? directionResolver.GetBossStandXForSide(RelativeSide.Far)
                : Tether.Core.ArenaBounds.ClampX(ResolveFarSpawnX(), 1.2f);

            BeginLeap();
            Vector3 start = leapStartPos;
            float duration = Mathf.Max(0.05f, leapDuration);
            for (float time = 0f; time < duration; time += Time.deltaTime)
            {
                float t = time / duration;
                float height = 4f * leapHeight * t * (1f - t); // 拋物線
                bossTransform.position = new Vector3(Mathf.Lerp(start.x, targetX, t), start.y + height, start.z);
                yield return null;
            }

            bossTransform.position = new Vector3(targetX, start.y, start.z);
            EndLeap();
        }

        private void BeginLeap()
        {
            leapStartPos = bossTransform.position;
            isLeaping = true;
            bossController?.SetLeaping(true);
            Rigidbody2D rb = bossTransform.GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                leapGravityScale = rb.gravityScale;
                rb.gravityScale = 0f;
                rb.linearVelocity = Vector2.zero;
            }
        }

        private void EndLeap()
        {
            if (!isLeaping) return;
            isLeaping = false;
            bossController?.SetLeaping(false);
            if (bossTransform == null) return;

            // 中途被打斷也要回到地面
            Vector3 pos = bossTransform.position;
            bossTransform.position = new Vector3(pos.x, leapStartPos.y, pos.z);
            Rigidbody2D rb = bossTransform.GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.gravityScale = leapGravityScale;
                rb.linearVelocity = Vector2.zero;
            }
        }

        private float ResolveFarSpawnX()
        {
            if (directionResolver != null)
            {
                Vector3 farSidePos = directionResolver.GetPositionForSide(RelativeSide.Far, farOffset: farRetreatOffset);
                return farSidePos.x;
            }

            return farSpawnX;
        }

        private Vector2 ResolveSweepDirectionFromX(float spawnX)
        {
            float centerX = directionResolver != null ? directionResolver.ArenaCenterX : 0f;
            return spawnX >= centerX ? Vector2.left : Vector2.right;
        }

        private IEnumerator WorkshopTimelineRoutine()
        {
            yield return LeapToFarSideRoutine();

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
                    // 刮板在 2.0s 生成時已開始自身 1 秒預警（含從天花板掉落），3.0s 預警結束即自動放出，
                    // 不再重新 Initialize（否則預警會重算，延到 4.0s 才放出）
                    if (debrisComp != null && !debrisComp.enabled)
                    {
                        debrisComp.enabled = true;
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

            // 圓鋸與刮板都離場後才算結束
            while (spawnedObjects.Exists(o => o != null))
            {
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