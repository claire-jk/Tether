using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBerserkTimeline : MonoBehaviour
    {
        public enum BerserkMilestone
        {
            None = 0,
            M1_PlatformAndBags = 1,
            M2_SpawnMinions = 2,
            M3_TripleSaw = 3,
            M4_SweepObstacle = 4,
            M5_SecondBagsWave = 5,
            M6_ArenaEndReentry = 6
        }

        [Serializable]
        public struct PostureThresholdEntry
        {
            public string label;
            public float postureThreshold;
            public BerserkMilestone targetMilestone;
        }

        [Header("核心引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform[] berserkPlatforms;      // 狂暴升降平台
        [SerializeField] private float platformRaiseOffsetY = 3.5f;   // 平台升起高度差
        [SerializeField] private float platformMoveSpeed = 4.0f;

        [Header("老卡爾半空與 M6 場地盡頭出場設定")]
        [SerializeField] private float groundReferenceY = 0f;
        [SerializeField] private float halfAirHeight = 7.0f;          // 老卡爾半空高度 7
        [SerializeField] private float bossAscendSpeed = 10.0f;
        [SerializeField] private Transform arenaLeftEndPoint;         // 場地左盡頭（M6 出場點）
        [SerializeField] private Transform arenaRightEndPoint;        // 場地右盡頭（M6 出場點）
        [SerializeField] private bool m6SpawnFromRightEnd = true;

        [Header("M1 / M5：屍袋降下（3 個、不重複隨機）")]
        [SerializeField] private GameObject bagPrefab;                // 掛有 OC_Bag + DestructibleProp 的 Prefab
        [SerializeField] private Transform[] bagDropPoints;           // 候選落點（至少 3 個）
        [SerializeField] private int bagsPerWave = 3;
        [SerializeField] private float highAirMinY = 2.5f;

        [Header("M4 屍袋閃爍爆炸設定")]
        [SerializeField] private float bagFlashDuration = 0.65f;
        [SerializeField] private float bagFlashInterval = 0.08f;

        [Header("M2：小怪 2 隻（狂暴結束後留場）")]
        [SerializeField] private GameObject minionPrefab;             // 掛有 MinionController 的 Prefab
        [SerializeField] private Transform[] minionSpawnPoints;
        [SerializeField] private int minionSpawnCount = 2;

        [Header("M3：圓鋸三連（總時長 8.7 秒）")]
        [SerializeField] private GameObject sawPrefab;                // 掛有 OC_Saw 的 Prefab
        [SerializeField] private Transform sawSpawnPointLeft;
        [SerializeField] private Transform sawSpawnPointRight;
        [SerializeField] private OC_Saw.SawLaneBand sawLaneBand = default;
        [SerializeField] private int sawComboCount = 3;
        [SerializeField] private float sawTotalDuration = 8.7f;       // 圓鋸三連 8.7 秒

        [Header("M4：障礙物（4 秒）")]
        [SerializeField] private GameObject sweepDebrisPrefab;        // 掛有 OC_SweepDebris 的 Prefab
        [SerializeField] private Transform debrisSpawnPointLeft;
        [SerializeField] private Transform debrisSpawnPointRight;
        [SerializeField] private float obstaclePhaseDuration = 4.0f;  // 障礙物階段 4 秒

        [Header("M1~M6 基礎時間軸間隔設定（秒）")]
        [SerializeField] private float m1ToM2Delay = 3.0f;
        [SerializeField] private float m2ToM3Delay = 2.5f;
        [SerializeField] private float m4ToM5Delay = 3.0f;
        [SerializeField] private float m5ToM6Delay = 3.5f;

        [Header("雙軸韌性門檻設定（900 / 750 / 600）")]
        [SerializeField] private bool enablePostureAxis = true;
        [SerializeField]
        private PostureThresholdEntry[] postureThresholds = new[]
        {
            new PostureThresholdEntry { label = "門檻 900 -> M3 圓鋸三連", postureThreshold = 900f, targetMilestone = BerserkMilestone.M3_TripleSaw },
            new PostureThresholdEntry { label = "門檻 750 -> M4 障礙物掃場", postureThreshold = 750f, targetMilestone = BerserkMilestone.M4_SweepObstacle },
            new PostureThresholdEntry { label = "門檻 600 -> M5 第二波屍袋", postureThreshold = 600f, targetMilestone = BerserkMilestone.M5_SecondBagsWave }
        };

        private bool isBerserkActive = false;
        private bool isHalfAir = false;
        private bool hasTriggeredZeroPostureBreak = false;
        private BerserkMilestone currentMilestone = BerserkMilestone.None;

        private Coroutine mainAxisCoroutine;
        private Coroutine multiHitSkillCoroutine;
        private Coroutine bossHeightCoroutine;

        private readonly List<Vector3> platformInitialPositions = new List<Vector3>();
        private readonly List<Coroutine> platformCoroutines = new List<Coroutine>();
        private readonly List<GameObject> spawnedBags = new List<GameObject>();
        private readonly HashSet<int> triggeredThresholdIndices = new HashSet<int>();
        private readonly HashSet<BerserkMilestone> executedMilestones = new HashSet<BerserkMilestone>();

        // 供 PartnerController.IsHalfAirBoss 自動讀取，讓諾拉對半空老卡爾不可指定且追擊略過
        public bool IsHalfAir => isHalfAir;
        public bool IsMidAir => isHalfAir;
        public bool IsBerserkActive => isBerserkActive;
        public BerserkMilestone CurrentMilestone => currentMilestone;

        public event Action<BerserkMilestone> OnMilestoneReached;
        public event Action OnBerserkStarted;
        public event Action OnBerserkEnded;
        public event Action OnBerserkPoiseBroken;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
            if (bossTransform == null)
            {
                bossTransform = bossController != null ? bossController.transform : transform;
            }

            CachePlatformInitialPositions();
        }

        private void Update()
        {
            if (!isBerserkActive) return;

            if (!TryGetCurrentPosture(out float currentPosture))
            {
                return;
            }

            // 狂暴中韌性歸 0：直接爆條並跳過剩餘時間軸
            if (currentPosture <= 0f)
            {
                HandlePoiseZeroBreak();
                return;
            }

            if (!enablePostureAxis || postureThresholds == null || postureThresholds.Length == 0)
            {
                return;
            }

            // 檢查所有尚未觸發且韌性已跌破或等於門檻的項目；跨多個門檻時取門檻最低者
            int selectedIndex = -1;
            float lowestThreshold = float.MaxValue;

            for (int i = 0; i < postureThresholds.Length; i++)
            {
                if (triggeredThresholdIndices.Contains(i)) continue;

                PostureThresholdEntry entry = postureThresholds[i];
                if (currentPosture <= entry.postureThreshold)
                {
                    triggeredThresholdIndices.Add(i);

                    if (entry.postureThreshold < lowestThreshold)
                    {
                        lowestThreshold = entry.postureThreshold;
                        selectedIndex = i;
                    }
                }
            }

            if (selectedIndex >= 0)
            {
                BerserkMilestone target = postureThresholds[selectedIndex].targetMilestone;
                Debug.Log($"<color=orange>[BossBerserkTimeline] 韌性 {currentPosture:F0} 觸發門檻（取最低 {lowestThreshold:F0}）-> 推進至 {target}</color>");
                JumpToMilestone(target);
            }
        }

        private void CachePlatformInitialPositions()
        {
            platformInitialPositions.Clear();
            if (berserkPlatforms == null) return;

            for (int i = 0; i < berserkPlatforms.Length; i++)
            {
                platformInitialPositions.Add(berserkPlatforms[i] != null ? berserkPlatforms[i].position : Vector3.zero);
            }
        }

        [ContextMenu("測試：啟動狂暴時間軸 (M1~M6)")]
        public void StartBerserkTimeline()
        {
            if (isBerserkActive) return;

            StopAllActiveRoutines();

            isBerserkActive = true;
            hasTriggeredZeroPostureBreak = false;
            currentMilestone = BerserkMilestone.None;
            triggeredThresholdIndices.Clear();
            executedMilestones.Clear();

            OnBerserkStarted?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 進入狂暴階段，啟動雙軸時間軸（時間軸 × 韌性門檻）！</color>");

            mainAxisCoroutine = StartCoroutine(RunTimelineFrom(BerserkMilestone.M1_PlatformAndBags));
        }

        /// <summary>
        /// 雙軸推進入口：取消未放出的多段招式（已飛行的圓鋸會自然跑完），並從指定節點接續執行。
        /// </summary>
        public void JumpToMilestone(BerserkMilestone targetMilestone)
        {
            if (!isBerserkActive || targetMilestone == BerserkMilestone.None) return;
            if (targetMilestone <= currentMilestone) return;

            CancelPendingMultiHitSkills();

            if (mainAxisCoroutine != null)
            {
                StopCoroutine(mainAxisCoroutine);
                mainAxisCoroutine = null;
            }

            mainAxisCoroutine = StartCoroutine(RunTimelineFrom(targetMilestone));
        }

        [ContextMenu("測試：強制結束狂暴時間軸")]
        private void StopBerserkTimelineFromMenu()
        {
            StopBerserkTimeline(snapBossToArenaEnd: true);
        }

        public void StopBerserkTimeline(bool snapBossToArenaEnd = true)
        {
            StopAllActiveRoutines();

            SetHalfAirState(false);
            MovePlatforms(raise: false);

            if (snapBossToArenaEnd && bossTransform != null)
            {
                Vector3 endPos = GetArenaEndPosition();
                bossTransform.position = new Vector3(endPos.x, groundReferenceY, bossTransform.position.z);
            }

            isBerserkActive = false;
            currentMilestone = BerserkMilestone.None;
            OnBerserkEnded?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 狂暴結束（場上小怪保留不清除）。</color>");
        }

        private void HandlePoiseZeroBreak()
        {
            if (hasTriggeredZeroPostureBreak) return;
            hasTriggeredZeroPostureBreak = true;

            Debug.Log("<color=red>[BossBerserkTimeline] 狂暴中韌性歸 0！直接爆條並跳過剩餘時間軸！</color>");

            StopAllActiveRoutines();
            SetHalfAirState(false);
            MovePlatforms(raise: false);

            if (bossTransform != null)
            {
                Vector3 endPos = GetArenaEndPosition();
                bossTransform.position = new Vector3(endPos.x, groundReferenceY, bossTransform.position.z);
            }

            isBerserkActive = false;
            currentMilestone = BerserkMilestone.None;

            NotifyBossPoiseBreak();
            OnBerserkPoiseBroken?.Invoke();
            OnBerserkEnded?.Invoke();
        }

        private void NotifyBossPoiseBreak()
        {
            if (bossController == null) return;

            string[] candidateMethods =
            {
                "BreakPoise",
                "TriggerPoiseBreak",
                "OnPoiseBroken",
                "EnterStagger",
                "TriggerStagger",
                "OnStagger"
            };

            Type bossType = bossController.GetType();
            for (int i = 0; i < candidateMethods.Length; i++)
            {
                MethodInfo method = bossType.GetMethod(
                    candidateMethods[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null
                );

                if (method != null)
                {
                    method.Invoke(bossController, null);
                    return;
                }
            }
        }

        private bool TryGetCurrentPosture(out float posture)
        {
            posture = 1f;
            if (bossController == null) return false;

            Type bossType = bossController.GetType();
            string[] memberNames =
            {
                "CurrentPosture", "currentPosture",
                "Posture", "posture",
                "CurrentPoise", "currentPoise",
                "Poise", "poise",
                "CurrentStagger", "currentStagger"
            };

            for (int i = 0; i < memberNames.Length; i++)
            {
                PropertyInfo prop = bossType.GetProperty(
                    memberNames[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                );
                if (prop != null && TryConvertToFloat(prop.GetValue(bossController), out posture))
                {
                    return true;
                }

                FieldInfo field = bossType.GetField(
                    memberNames[i],
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                );
                if (field != null && TryConvertToFloat(field.GetValue(bossController), out posture))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryConvertToFloat(object rawValue, out float value)
        {
            value = 0f;
            if (rawValue == null) return false;

            if (rawValue is float f) { value = f; return true; }
            if (rawValue is int i) { value = i; return true; }
            if (rawValue is double d) { value = (float)d; return true; }
            if (rawValue is long l) { value = l; return true; }
            return false;
        }

        private void CancelPendingMultiHitSkills()
        {
            if (multiHitSkillCoroutine != null)
            {
                StopCoroutine(multiHitSkillCoroutine);
                multiHitSkillCoroutine = null;
                Debug.Log("<color=yellow>[BossBerserkTimeline] 已取消尚未放出的多段招式段數（已飛行圓鋸保留跑完）。</color>");
            }
        }

        private void StopAllActiveRoutines()
        {
            if (mainAxisCoroutine != null)
            {
                StopCoroutine(mainAxisCoroutine);
                mainAxisCoroutine = null;
            }
            if (multiHitSkillCoroutine != null)
            {
                StopCoroutine(multiHitSkillCoroutine);
                multiHitSkillCoroutine = null;
            }
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
                bossHeightCoroutine = null;
            }
        }

        private IEnumerator RunTimelineFrom(BerserkMilestone startMilestone)
        {
            if (startMilestone <= BerserkMilestone.M1_PlatformAndBags && !executedMilestones.Contains(BerserkMilestone.M1_PlatformAndBags))
            {
                executedMilestones.Add(BerserkMilestone.M1_PlatformAndBags);
                EnterMilestone(BerserkMilestone.M1_PlatformAndBags);
                MovePlatforms(raise: true);
                SetHalfAirState(true);
                MoveBossToHeight(groundReferenceY + halfAirHeight);
                SpawnUniqueRandomBags(bagsPerWave);

                yield return new WaitForSeconds(m1ToM2Delay);
            }

            if (startMilestone <= BerserkMilestone.M2_SpawnMinions && !executedMilestones.Contains(BerserkMilestone.M2_SpawnMinions))
            {
                executedMilestones.Add(BerserkMilestone.M2_SpawnMinions);
                EnterMilestone(BerserkMilestone.M2_SpawnMinions);
                SpawnMinions(minionSpawnCount);

                yield return new WaitForSeconds(m2ToM3Delay);
            }

            if (startMilestone <= BerserkMilestone.M3_TripleSaw && !executedMilestones.Contains(BerserkMilestone.M3_TripleSaw))
            {
                executedMilestones.Add(BerserkMilestone.M3_TripleSaw);
                EnterMilestone(BerserkMilestone.M3_TripleSaw);

                multiHitSkillCoroutine = StartCoroutine(ExecuteTripleSawRoutine());
                yield return multiHitSkillCoroutine;
                multiHitSkillCoroutine = null;
            }

            if (startMilestone <= BerserkMilestone.M4_SweepObstacle && !executedMilestones.Contains(BerserkMilestone.M4_SweepObstacle))
            {
                executedMilestones.Add(BerserkMilestone.M4_SweepObstacle);
                EnterMilestone(BerserkMilestone.M4_SweepObstacle);

                // 推進到 M4 時：現存屍袋全部閃爍爆炸
                yield return StartCoroutine(FlashAndExplodeAllBagsRoutine());

                SpawnSweepDebrisWave();
                yield return new WaitForSeconds(obstaclePhaseDuration);
            }

            if (startMilestone <= BerserkMilestone.M5_SecondBagsWave && !executedMilestones.Contains(BerserkMilestone.M5_SecondBagsWave))
            {
                executedMilestones.Add(BerserkMilestone.M5_SecondBagsWave);
                EnterMilestone(BerserkMilestone.M5_SecondBagsWave);
                SpawnUniqueRandomBags(bagsPerWave);

                yield return new WaitForSeconds(m4ToM5Delay + m5ToM6Delay);
            }

            if (startMilestone <= BerserkMilestone.M6_ArenaEndReentry && !executedMilestones.Contains(BerserkMilestone.M6_ArenaEndReentry))
            {
                executedMilestones.Add(BerserkMilestone.M6_ArenaEndReentry);
                EnterMilestone(BerserkMilestone.M6_ArenaEndReentry);
                ExecuteM6ArenaEndReentry();
            }

            isBerserkActive = false;
            mainAxisCoroutine = null;
            OnBerserkEnded?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 狂暴時間軸完成，老卡爾已自場地盡頭出場，小怪留場。</color>");
        }

        private void EnterMilestone(BerserkMilestone milestone)
        {
            currentMilestone = milestone;
            OnMilestoneReached?.Invoke(milestone);
            Debug.Log($"<color=cyan>[BossBerserkTimeline] 抵達節點：{milestone}</color>");
        }

        private IEnumerator FlashAndExplodeAllBagsRoutine()
        {
            List<GameObject> activeBags = new List<GameObject>();
            for (int i = spawnedBags.Count - 1; i >= 0; i--)
            {
                GameObject bag = spawnedBags[i];
                if (bag == null)
                {
                    spawnedBags.RemoveAt(i);
                    continue;
                }
                activeBags.Add(bag);
            }

            if (activeBags.Count == 0)
            {
                yield break;
            }

            Debug.Log($"<color=red>[BossBerserkTimeline] 推進至 M4，{activeBags.Count} 個屍袋開始閃爍並引爆！</color>");

            float elapsed = 0f;
            bool toggle = false;

            while (elapsed < bagFlashDuration)
            {
                toggle = !toggle;
                for (int i = 0; i < activeBags.Count; i++)
                {
                    GameObject bag = activeBags[i];
                    if (bag == null) continue;

                    SpriteRenderer sr = bag.GetComponentInChildren<SpriteRenderer>();
                    if (sr != null)
                    {
                        sr.color = toggle ? Color.red : Color.white;
                    }
                    bag.transform.localScale = toggle ? Vector3.one * 1.18f : Vector3.one;
                }

                yield return new WaitForSeconds(bagFlashInterval);
                elapsed += bagFlashInterval;
            }

            for (int i = 0; i < activeBags.Count; i++)
            {
                GameObject bag = activeBags[i];
                if (bag == null) continue;

                TryTriggerBagExplosion(bag);
                Destroy(bag);
            }

            spawnedBags.RemoveAll(b => b == null);
        }

        private static void TryTriggerBagExplosion(GameObject bag)
        {
            string[] explosionMethods = { "Explode", "Detonate", "TriggerExplosion", "BreakProp" };
            MonoBehaviour[] behaviours = bag.GetComponents<MonoBehaviour>();

            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour comp = behaviours[i];
                if (comp == null) continue;

                Type compType = comp.GetType();
                for (int m = 0; m < explosionMethods.Length; m++)
                {
                    MethodInfo method = compType.GetMethod(
                        explosionMethods[m],
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        null,
                        Type.EmptyTypes,
                        null
                    );
                    if (method != null)
                    {
                        method.Invoke(comp, null);
                        return;
                    }
                }
            }
        }

        private void SetHalfAirState(bool halfAir)
        {
            isHalfAir = halfAir;

            if (bossTransform != null)
            {
                Rigidbody2D bossRb = bossTransform.GetComponent<Rigidbody2D>();
                if (bossRb != null)
                {
                    bossRb.gravityScale = halfAir ? 0f : 1f;
                    if (halfAir) bossRb.linearVelocity = Vector2.zero;
                }
            }
        }

        private void MoveBossToHeight(float targetY)
        {
            if (bossTransform == null) return;
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
            }
            bossHeightCoroutine = StartCoroutine(MoveBossHeightRoutine(targetY));
        }

        private IEnumerator MoveBossHeightRoutine(float targetY)
        {
            while (bossTransform != null && Mathf.Abs(bossTransform.position.y - targetY) > 0.05f)
            {
                Vector3 pos = bossTransform.position;
                pos.y = Mathf.MoveTowards(pos.y, targetY, bossAscendSpeed * Time.deltaTime);
                bossTransform.position = pos;
                yield return null;
            }

            if (bossTransform != null)
            {
                Vector3 finalPos = bossTransform.position;
                finalPos.y = targetY;
                bossTransform.position = finalPos;
            }
            bossHeightCoroutine = null;
        }

        private void MovePlatforms(bool raise)
        {
            if (berserkPlatforms == null || berserkPlatforms.Length == 0) return;

            for (int i = 0; i < platformCoroutines.Count; i++)
            {
                if (platformCoroutines[i] != null) StopCoroutine(platformCoroutines[i]);
            }
            platformCoroutines.Clear();

            for (int i = 0; i < berserkPlatforms.Length; i++)
            {
                Transform plat = berserkPlatforms[i];
                if (plat == null) continue;

                Vector3 basePos = i < platformInitialPositions.Count ? platformInitialPositions[i] : plat.position;
                Vector3 targetPos = raise ? basePos + Vector3.up * platformRaiseOffsetY : basePos;
                platformCoroutines.Add(StartCoroutine(MoveSinglePlatformRoutine(plat, targetPos)));
            }
        }

        private IEnumerator MoveSinglePlatformRoutine(Transform platform, Vector3 targetPos)
        {
            while (platform != null && Vector3.Distance(platform.position, targetPos) > 0.02f)
            {
                platform.position = Vector3.MoveTowards(platform.position, targetPos, platformMoveSpeed * Time.deltaTime);
                yield return null;
            }
            if (platform != null)
            {
                platform.position = targetPos;
            }
        }

        private void SpawnUniqueRandomBags(int count)
        {
            if (bagPrefab == null || bagDropPoints == null || bagDropPoints.Length == 0)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 bagPrefab 或 bagDropPoints，略過屍袋生成。");
                return;
            }

            List<int> pool = new List<int>(bagDropPoints.Length);
            for (int i = 0; i < bagDropPoints.Length; i++)
            {
                if (bagDropPoints[i] != null) pool.Add(i);
            }

            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            int spawnCount = Mathf.Min(count, pool.Count);
            for (int i = 0; i < spawnCount; i++)
            {
                Transform dropPoint = bagDropPoints[pool[i]];
                Vector3 spawnPos = dropPoint.position;
                if (spawnPos.y < highAirMinY)
                {
                    spawnPos.y = highAirMinY;
                }

                GameObject bagObj = Instantiate(bagPrefab, spawnPos, Quaternion.identity);
                spawnedBags.Add(bagObj);
            }

            Debug.Log($"<color=yellow>[BossBerserkTimeline] 已於 {spawnCount} 個不重複隨機點位降下屍袋。</color>");
        }

        private void SpawnMinions(int count)
        {
            if (minionPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 minionPrefab，略過小怪生成。");
                return;
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 spawnPos;
                if (minionSpawnPoints != null && minionSpawnPoints.Length > 0)
                {
                    Transform pt = minionSpawnPoints[i % minionSpawnPoints.Length];
                    spawnPos = pt != null ? pt.position : transform.position + Vector3.right * (i == 0 ? -3f : 3f);
                }
                else
                {
                    spawnPos = new Vector3(transform.position.x + (i == 0 ? -3f : 3f), groundReferenceY, 0f);
                }

                Instantiate(minionPrefab, spawnPos, Quaternion.identity);
            }

            Debug.Log($"<color=yellow>[BossBerserkTimeline] 已生成 {count} 隻小怪（狂暴結束後留場）。</color>");
        }

        private IEnumerator ExecuteTripleSawRoutine()
        {
            int count = Mathf.Max(1, sawComboCount);
            float interval = count > 1 ? sawTotalDuration / count : sawTotalDuration;

            for (int i = 0; i < count; i++)
            {
                bool fromLeft = (i % 2 == 0);
                SpawnSingleSaw(fromLeft);
                yield return new WaitForSeconds(interval);
            }
        }

        private void SpawnSingleSaw(bool fromLeft)
        {
            if (sawPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 sawPrefab，略過圓鋸生成。");
                return;
            }

            Transform point = fromLeft ? sawSpawnPointLeft : sawSpawnPointRight;
            Vector3 pos = point != null
                ? point.position
                : new Vector3(fromLeft ? -10f : 10f, groundReferenceY + 0.5f, 0f);
            Vector2 dir = fromLeft ? Vector2.right : Vector2.left;
            GameObject ownerObj = bossController != null ? bossController.gameObject : gameObject;

            GameObject sawObj = Instantiate(sawPrefab, pos, Quaternion.identity);
            OC_Saw saw = sawObj.GetComponent<OC_Saw>();
            if (saw != null)
            {
                InitializeSawSafe(saw, dir, sawLaneBand, ownerObj);
            }
        }

        private static void InitializeSawSafe(OC_Saw saw, Vector2 dir, OC_Saw.SawLaneBand laneBand, GameObject ownerObj)
        {
            MethodInfo initMethod = typeof(OC_Saw).GetMethod(
                "Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Vector2), typeof(OC_Saw.SawLaneBand), typeof(GameObject) },
                null
            );

            if (initMethod != null)
            {
                initMethod.Invoke(saw, new object[] { dir, laneBand, ownerObj });
                return;
            }

            MethodInfo twoArgInit = typeof(OC_Saw).GetMethod(
                "Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Vector2), typeof(GameObject) },
                null
            );

            if (twoArgInit != null)
            {
                twoArgInit.Invoke(saw, new object[] { dir, ownerObj });
            }
        }

        private void SpawnSweepDebrisWave()
        {
            if (sweepDebrisPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 sweepDebrisPrefab，略過掃場障礙物生成。");
                return;
            }

            bool fromRight = UnityEngine.Random.value >= 0.5f;
            Transform point = fromRight ? debrisSpawnPointRight : debrisSpawnPointLeft;
            Vector3 pos = point != null
                ? point.position
                : new Vector3(fromRight ? 11f : -11f, groundReferenceY + 5f, 0f);
            Vector2 dir = fromRight ? Vector2.left : Vector2.right;
            GameObject ownerObj = bossController != null ? bossController.gameObject : gameObject;

            GameObject debrisObj = Instantiate(sweepDebrisPrefab, pos, Quaternion.identity);
            OC_SweepDebris debris = debrisObj.GetComponent<OC_SweepDebris>();
            if (debris != null)
            {
                InitializeDebrisSafe(debris, dir, ownerObj);
            }
        }

        private static void InitializeDebrisSafe(OC_SweepDebris debris, Vector2 dir, GameObject ownerObj)
        {
            MethodInfo twoArgInit = typeof(OC_SweepDebris).GetMethod(
                "Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Vector2), typeof(GameObject) },
                null
            );

            if (twoArgInit != null)
            {
                twoArgInit.Invoke(debris, new object[] { dir, ownerObj });
                return;
            }

            MethodInfo oneArgInit = typeof(OC_SweepDebris).GetMethod(
                "Initialize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Vector2) },
                null
            );

            if (oneArgInit != null)
            {
                oneArgInit.Invoke(debris, new object[] { dir });
            }
        }

        private Vector3 GetArenaEndPosition()
        {
            Transform endPoint = m6SpawnFromRightEnd ? arenaRightEndPoint : arenaLeftEndPoint;
            if (endPoint != null)
            {
                return endPoint.position;
            }
            return new Vector3(m6SpawnFromRightEnd ? 10f : -10f, groundReferenceY, 0f);
        }

        private void ExecuteM6ArenaEndReentry()
        {
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
                bossHeightCoroutine = null;
            }

            MovePlatforms(raise: false);
            SetHalfAirState(false);

            if (bossTransform != null)
            {
                Vector3 endPos = GetArenaEndPosition();
                bossTransform.position = new Vector3(endPos.x, groundReferenceY, bossTransform.position.z);

                float faceDir = endPos.x >= 0f ? -1f : 1f;
                Vector3 scale = bossTransform.localScale;
                scale.x = Mathf.Abs(scale.x) * faceDir;
                bossTransform.localScale = scale;
            }
        }
    }
}