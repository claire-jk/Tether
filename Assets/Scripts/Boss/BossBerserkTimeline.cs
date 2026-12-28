using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBerserkTimeline : MonoBehaviour
    {
        public enum BerserkMilestone
        {
            None = 0,
            M1_PlatformRaise = 1,
            M2_MinionsAndBagsDrop = 2,
            M3_CarlMidAir = 3,
            M4_TripleSaw = 4,
            M5_PlatformAndObstacle = 5,
            M6_ArenaEndReentry = 6
        }

        [Serializable]
        public struct PostureThresholdEntry
        {
            public string label;
            public float postureThreshold;
            public BerserkMilestone targetMilestone;
        }

        private static readonly float[] MilestoneBaseTimes =
        {
            0f,     // None
            0f,     // M1: 平台升起／演出起點
            1.5f,   // M2: 小怪 + 屍袋降下
            6.5f,   // M3: 老卡爾降到半空
            13.0f,  // M4: 圓鋸三連（門檻 900）
            21.7f,  // M5: 平台上升 + 障礙物（門檻 750）
            26.7f   // M6: 盡頭出場（門檻 600）
        };

        [Header("核心引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform[] berserkPlatforms;      // 狂暴升降平台（請於 SampleScene 放入平台物件）
        [SerializeField] private float platformRaiseOffsetY = 3.5f;   // 平台升起高度差
        [SerializeField] private float platformMoveSpeed = 4.0f;

        [Header("老卡爾升出畫面（1.5s）、半空降下（1s）與 M6 盡頭出場")]
        [SerializeField] private float groundReferenceY = 0f;
        [SerializeField] private float offscreenRiseHeight = 10.0f;   // 站上升出畫面的目標高度
        [SerializeField] private float carlRiseDuration = 1.5f;       // 老卡爾站上升出畫面耗時 1.5s
        [Tooltip("半空時站的二樓樓板高度（腳底）。對齊場地圖的樓板上緣（畫布 y=766），不是欄杆頂端")]
        [SerializeField] private float upperFloorY = 5.33f;
        [SerializeField] private float carlMidAirDropDuration = 1.0f; // M3 降到半空耗時 1s
        [SerializeField] private float bossAscendSpeed = 10.0f;
        [SerializeField] private Transform arenaLeftEndPoint;         // 場地左盡頭（M6 出場點）
        [SerializeField] private Transform arenaRightEndPoint;        // 場地右盡頭（M6 出場點）
        [SerializeField] private float m6ReentryDuration = 1.0f;      // M6 遠離玩家盡頭進場耗時 1 秒

        [Header("M3 可被攻擊延遲設定（M3 開始後 1.0 秒，即時間軸 7.5 秒可被佩妮洛普攻擊）")]
        [SerializeField] private float m3AttackableDelaySec = 1.0f;

        [Header("M2：屍袋降下（3 個、不重複隨機、降下 1 秒不傷害）")]
        [SerializeField] private GameObject bagPrefab;                // 掛有 OC_Bag + DestructibleProp 的 Prefab
        [SerializeField] private Transform[] bagDropPoints;           // 候選落點（至少 3 個）
        [SerializeField] private int bagsPerWave = 3;
        [SerializeField] private float bagDropDuration = 1.0f;

        [Header("屍袋閃爍爆炸設定（M4 / 開始預警同時引爆、閃爍 0.5 秒）")]
        [SerializeField] private float bagFlashDuration = 0.5f;

        [Header("M2：小怪 2 隻（狂暴結束後留場、遠離玩家側生成）")]
        [SerializeField] private GameObject minionPrefab;             // 掛有 MinionController 的 Prefab
        [SerializeField] private Transform[] minionSpawnPoints;
        [SerializeField] private int minionSpawnCount = 2;

        [Header("M4：圓鋸三連（總時長 8.7 秒，基礎時間 13.0s）")]
        [SerializeField] private GameObject sawPrefab;                // 掛有 OC_Saw 的 Prefab
        [SerializeField] private Transform sawSpawnPointLeft;
        [SerializeField] private Transform sawSpawnPointRight;
        [SerializeField] private OC_Saw.SawLaneBand sawLaneBand = default;
        [SerializeField] private int sawComboCount = 3;
        [SerializeField] private float sawTotalDuration = 8.7f;       // 圓鋸三連 8.7 秒

        [Header("M5：平台上升 + 老卡爾離場（1s）+ 障礙物預警掃過（共 4s，基礎時間 21.7s）")]
        [SerializeField] private GameObject sweepDebrisPrefab;        // 掛有 OC_SweepDebris 的 Prefab
        [SerializeField] private Transform debrisSpawnPointLeft;
        [SerializeField] private Transform debrisSpawnPointRight;
        [SerializeField] private float m5ExitDuration = 1.0f;         // 平台上升時老卡爾離開畫面耗時 1 秒
        [SerializeField] private float obstaclePhaseDuration = 4.0f;  // 障礙物預警加掃過共 4 秒

        [Header("M1~M6 基礎時間軸節點（秒）：0 / 1.5 / 6.5 / 13.0 / 21.7 / 26.7")]
        [SerializeField] private float m1BaseTime = 0f;
        [SerializeField] private float m2BaseTime = 1.5f;
        [SerializeField] private float m3BaseTime = 6.5f;
        [SerializeField] private float m4BaseTime = 13.0f;
        [SerializeField] private float m5BaseTime = 21.7f;
        [SerializeField] private float m6BaseTime = 26.7f;

        [Header("雙軸韌性門檻設定（韌性上限 2000：1850->M4 / 1500->M5 / 1200->M6）")]
        [SerializeField] private bool enablePostureAxis = true;
        [SerializeField]
        private PostureThresholdEntry[] postureThresholds = new[]
        {
            new PostureThresholdEntry { label = "門檻 1850 -> M4 圓鋸三連", postureThreshold = 1850f, targetMilestone = BerserkMilestone.M4_TripleSaw },
            new PostureThresholdEntry { label = "門檻 1500 -> M5 平台上升+障礙物", postureThreshold = 1500f, targetMilestone = BerserkMilestone.M5_PlatformAndObstacle },
            new PostureThresholdEntry { label = "門檻 1200 -> M6 盡頭出場", postureThreshold = 1200f, targetMilestone = BerserkMilestone.M6_ArenaEndReentry }
        };

        [Header("畫面內高度")]
        [Tooltip("半空時從腳底到畫面上緣至少保留的高度（身高＋血條），避免老卡爾超出畫面")]
        [SerializeField] private float halfAirVisibleHeight = 2.9f;
        [Tooltip("場地中央有屍袋時，老卡爾往旁邊移的距離（屍袋間距 5.3 的一半）")]
        [SerializeField] private float halfAirSideOffset = 2.65f;

        private float bossFootToCenter = 0.5f;
        private bool isBerserkActive = false;
        private bool isHalfAir = false;
        private bool hasTriggeredZeroPostureBreak = false;
        private float timelineElapsed = 0f;
        private BerserkMilestone currentMilestone = BerserkMilestone.None;

        private Coroutine mainAxisCoroutine;
        private Coroutine multiHitSkillCoroutine;
        private Coroutine bossHeightCoroutine;
        private Coroutine m3AttackableCoroutine;

        private readonly List<Vector3> platformInitialPositions = new List<Vector3>();
        private readonly List<Coroutine> platformCoroutines = new List<Coroutine>();
        private readonly List<GameObject> spawnedBags = new List<GameObject>();
        private readonly List<GameObject> activeSpawnedSaws = new List<GameObject>();
        private readonly HashSet<int> triggeredThresholdIndices = new HashSet<int>();
        private readonly HashSet<BerserkMilestone> executedMilestones = new HashSet<BerserkMilestone>();

        public bool IsHalfAir => isHalfAir;
        public bool IsMidAir => isHalfAir;
        public bool IsBerserkActive => isBerserkActive;
        public float TimelineElapsed => timelineElapsed;
        public BerserkMilestone CurrentMilestone => currentMilestone;
        public float GroundReferenceY => groundReferenceY;
        /// <summary>老卡爾站在地面時，物件中心的高度（地面＋碰撞框底到中心的距離）。</summary>
        public float BossGroundY => groundReferenceY + bossFootToCenter;
        /// <summary>老卡爾站在二樓樓板時，物件中心的高度。</summary>
        public float UpperFloorCenterY => groundReferenceY + upperFloorY + bossFootToCenter;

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
            if (directionResolver == null)
            {
                directionResolver = GetComponent<BossDirectionResolver>()
                    ?? GetComponentInParent<BossDirectionResolver>()
                    ?? (bossController != null ? bossController.GetComponent<BossDirectionResolver>() : null)
                    ?? FindAnyObjectByType<BossDirectionResolver>();
            }
            if (bossTransform == null)
            {
                bossTransform = bossController != null ? bossController.transform : transform;
            }

            BoxCollider2D body = bossTransform.GetComponent<BoxCollider2D>();
            if (body != null)
            {
                bossFootToCenter = (body.size.y * 0.5f - body.offset.y) * Mathf.Abs(bossTransform.lossyScale.y);
            }

            CachePlatformInitialPositions();
        }

        /// <summary>半空位置：站在二樓樓板上（物件中心的高度）；若會讓老卡爾超出畫面，就降到剛好看得到全身。</summary>
        private float ResolveHalfAirY()
        {
            return Mathf.Min(UpperFloorCenterY, GetScreenTopY() - halfAirVisibleHeight + bossFootToCenter);
        }

        /// <summary>半空的水平位置：場地中央；同高度的中央還有屍袋時，移到旁邊沒有屍袋的空檔，才不會疊在一起、擋住子彈。</summary>
        private float ResolveHalfAirX()
        {
            float center = ResolveArenaCenterXFallback();
            float playerX = bossController != null && bossController.PlayerTransform != null ? bossController.PlayerTransform.position.x : center;
            // 優先移到遠離玩家的那一側
            float away = playerX > center ? -1f : 1f;
            float[] candidates = { center, center + away * halfAirSideOffset, center - away * halfAirSideOffset };
            foreach (float x in candidates)
            {
                bool blocked = false;
                foreach (GameObject bag in spawnedBags)
                {
                    if (bag != null && Mathf.Abs(bag.transform.position.y - ResolveHalfAirY()) < 2.5f && Mathf.Abs(bag.transform.position.x - x) < halfAirSideOffset * 0.8f)
                    {
                        blocked = true;
                        break;
                    }
                }
                if (!blocked) return x;
            }
            return center;
        }

        /// <summary>畫面上緣的高度（扣掉玩家按 W 往上看的位移與鏡頭震動）。</summary>
        private float GetScreenTopY()
        {
            Camera cam = Camera.main;
            if (cam == null || !cam.orthographic) return float.PositiveInfinity;
            Tether.Core.CameraShakeAndTilt view = Tether.Core.CameraShakeAndTilt.Instance;
            float pan = view != null ? view.VerticalPanOffset + view.ShakeOffsetY : 0f;
            return cam.transform.position.y - pan + cam.orthographicSize;
        }

        private void Update()
        {
            if (!isBerserkActive) return;

            timelineElapsed += Time.deltaTime;
            CleanupDestroyedSaws();

            if (!TryGetCurrentPosture(out float currentPosture))
            {
                return;
            }

            if (currentPosture <= 0f)
            {
                HandlePoiseZeroBreak();
                return;
            }

            if (!enablePostureAxis || postureThresholds == null || postureThresholds.Length == 0)
            {
                return;
            }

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
                Debug.Log($"<color=orange>[BossBerserkTimeline] 韌性 {currentPosture:F0} 觸發門檻（取最低 {lowestThreshold:F0}）-> 推進至 {target}（同步基礎時間 {GetMilestoneBaseTime(target):F1}s）</color>");
                JumpToMilestone(target);
            }
        }

        private void CleanupDestroyedSaws()
        {
            for (int i = activeSpawnedSaws.Count - 1; i >= 0; i--)
            {
                if (activeSpawnedSaws[i] == null)
                {
                    activeSpawnedSaws.RemoveAt(i);
                }
            }
        }

        private bool HasActiveSawsInFlight()
        {
            CleanupDestroyedSaws();
            return activeSpawnedSaws.Count > 0;
        }

        private IEnumerator WaitForActiveSawsToFinishRoutine()
        {
            while (HasActiveSawsInFlight())
            {
                yield return null;
            }
        }

        public void SnapBossToGround(bool preserveCurrentX = true)
        {
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
                bossHeightCoroutine = null;
            }

            SetHalfAirState(false);

            Transform targetTf = bossTransform != null
                ? bossTransform
                : (bossController != null ? bossController.transform : null);

            if (targetTf == null) return;

            float targetX = preserveCurrentX ? targetTf.position.x : GetArenaEndPosition().x;
            targetTf.position = new Vector3(targetX, BossGroundY, targetTf.position.z);

            Rigidbody2D rb = targetTf.GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.gravityScale = 1f;
                rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
            }
        }

        private float GetMilestoneBaseTime(BerserkMilestone milestone)
        {
            switch (milestone)
            {
                case BerserkMilestone.M1_PlatformRaise:
                    return m1BaseTime;
                case BerserkMilestone.M2_MinionsAndBagsDrop:
                    return m2BaseTime;
                case BerserkMilestone.M3_CarlMidAir:
                    return m3BaseTime;
                case BerserkMilestone.M4_TripleSaw:
                    return m4BaseTime;
                case BerserkMilestone.M5_PlatformAndObstacle:
                    return m5BaseTime;
                case BerserkMilestone.M6_ArenaEndReentry:
                    return m6BaseTime;
                default:
                    int idx = Mathf.Clamp((int)milestone, 0, MilestoneBaseTimes.Length - 1);
                    return MilestoneBaseTimes[idx];
            }
        }

        private string GetMilestoneSkillName(BerserkMilestone milestone)
        {
            switch (milestone)
            {
                case BerserkMilestone.M1_PlatformRaise:
                    return "M1_PlatformRaise";
                case BerserkMilestone.M2_MinionsAndBagsDrop:
                    return "M2_MinionsAndBagsDrop";
                case BerserkMilestone.M3_CarlMidAir:
                    return "M3_CarlMidAir";
                case BerserkMilestone.M4_TripleSaw:
                    return "M4_TripleSaw";
                case BerserkMilestone.M5_PlatformAndObstacle:
                    return "M5_PlatformAndObstacle";
                case BerserkMilestone.M6_ArenaEndReentry:
                    return "M6_ArenaEndReentry";
                default:
                    return "None";
            }
        }

        private string BuildSkippedMilestonesText(BerserkMilestone fromMilestone, BerserkMilestone toMilestone)
        {
            List<string> skipped = new List<string>();
            int startIdx = Mathf.Max(1, (int)fromMilestone + 1);
            int endIdx = (int)toMilestone - 1;

            for (int i = startIdx; i <= endIdx; i++)
            {
                BerserkMilestone candidate = (BerserkMilestone)i;
                if (!executedMilestones.Contains(candidate))
                {
                    skipped.Add(GetMilestoneSkillName(candidate));
                }
            }

            return skipped.Count > 0 ? string.Join("|", skipped) : "None";
        }

        private void SyncTimelineToBaseTime(BerserkMilestone milestone)
        {
            float targetBaseTime = GetMilestoneBaseTime(milestone);
            if (timelineElapsed < targetBaseTime)
            {
                timelineElapsed = targetBaseTime;
            }
        }

        private IEnumerator WaitUntilBaseTime(float targetBaseTime)
        {
            while (isBerserkActive && timelineElapsed < targetBaseTime)
            {
                yield return null;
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
            CachePlatformInitialPositions();

            isBerserkActive = true;
            hasTriggeredZeroPostureBreak = false;
            timelineElapsed = m1BaseTime;
            currentMilestone = BerserkMilestone.None;
            triggeredThresholdIndices.Clear();
            executedMilestones.Clear();
            activeSpawnedSaws.Clear();

            OnBerserkStarted?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 進入狂暴階段，啟動基礎時間軸（0 / 1.5 / 6.5 / 13.0 / 21.7 / 26.7s）× 韌性門檻（900 / 750 / 600）！</color>");

            mainAxisCoroutine = StartCoroutine(RunTimelineFrom(BerserkMilestone.M1_PlatformRaise));
        }

        public void JumpToMilestone(BerserkMilestone targetMilestone)
        {
            if (!isBerserkActive || targetMilestone == BerserkMilestone.None) return;
            if (targetMilestone <= currentMilestone) return;

            BerserkMilestone prevMilestone = currentMilestone;
            string fromSkill = GetMilestoneSkillName(prevMilestone);
            string toSkill = GetMilestoneSkillName(targetMilestone);
            string skippedSkills = BuildSkippedMilestonesText(prevMilestone, targetMilestone);

            CancelPendingMultiHitSkills();
            StopM3AttackableCoroutine();
            SyncTimelineToBaseTime(targetMilestone);

            BossFormType evaluatedForm = bossController != null ? bossController.CurrentForm : BossFormType.Berserk;
            bool phase2Flag = bossController != null && bossController.IsPhase2;
            DevToolsGMAndCsvLogger.Instance?.LogBossTimelineAdvanced(
                milestone: toSkill,
                elapsedSec: timelineElapsed,
                evaluatedForm: evaluatedForm,
                isPhase2: phase2Flag,
                fromSkill: fromSkill,
                toSkill: toSkill,
                skippedSkills: skippedSkills
            );

            if (mainAxisCoroutine != null)
            {
                StopCoroutine(mainAxisCoroutine);
                mainAxisCoroutine = null;
            }

            mainAxisCoroutine = StartCoroutine(JumpAfterActiveSawsRoutine(targetMilestone));
        }

        private IEnumerator JumpAfterActiveSawsRoutine(BerserkMilestone targetMilestone)
        {
            if (HasActiveSawsInFlight())
            {
                Debug.Log("<color=yellow>[BossBerserkTimeline] 狂暴推進等待已放出的圓鋸跑完再發動下一招...</color>");
                yield return StartCoroutine(WaitForActiveSawsToFinishRoutine());
            }

            if (!isBerserkActive) yield break;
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

            bossController?.SetAttackableByPlayerAndPartner(true);
            MovePlatforms(raise: false);

            if (snapBossToArenaEnd && bossTransform != null)
            {
                Vector3 endPos = GetArenaEndPosition();
                SetHalfAirState(false);
                bossTransform.position = new Vector3(endPos.x, BossGroundY, bossTransform.position.z);
            }
            else
            {
                SnapBossToGround(preserveCurrentX: true);
            }

            isBerserkActive = false;
            timelineElapsed = 0f;
            currentMilestone = BerserkMilestone.None;
            OnBerserkEnded?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 狂暴結束（場上小怪保留不清除，老卡爾已回到地面）。</color>");
        }

        private void HandlePoiseZeroBreak()
        {
            if (hasTriggeredZeroPostureBreak) return;
            hasTriggeredZeroPostureBreak = true;

            BerserkMilestone prevMilestone = currentMilestone;
            string fromSkill = GetMilestoneSkillName(prevMilestone);
            string skippedSkills = BuildSkippedMilestonesText(prevMilestone, BerserkMilestone.M6_ArenaEndReentry);
            BossFormType evaluatedForm = bossController != null ? bossController.CurrentForm : BossFormType.Berserk;
            bool phase2Flag = bossController != null && bossController.IsPhase2;
            DevToolsGMAndCsvLogger.Instance?.LogBossTimelineAdvanced(
                milestone: "PostureZeroBreak",
                elapsedSec: timelineElapsed,
                evaluatedForm: evaluatedForm,
                isPhase2: phase2Flag,
                fromSkill: fromSkill,
                toSkill: "Breakdown",
                skippedSkills: skippedSkills
            );

            Debug.Log("<color=red>[BossBerserkTimeline] 狂暴中韌性歸 0！先放回地面再爆條並跳過剩餘時間軸！</color>");

            StopAllActiveRoutines();
            bossController?.SetAttackableByPlayerAndPartner(true);
            MovePlatforms(raise: false);
            SnapBossToGround(preserveCurrentX: true);

            isBerserkActive = false;
            timelineElapsed = 0f;
            currentMilestone = BerserkMilestone.None;

            NotifyBossPoiseBreak();
            OnBerserkPoiseBroken?.Invoke();
            OnBerserkEnded?.Invoke();
        }

        private void NotifyBossPoiseBreak()
        {
            if (bossController == null) return;

            if (bossController is IBossStaggerable staggerable)
            {
                staggerable.ApplyStagger(0f);
                return;
            }

            bossController.GM_JumpToForm(BossFormType.Breakdown);
        }

        private bool TryGetCurrentPosture(out float posture)
        {
            posture = 1f;
            if (bossController == null) return false;

            if (bossController is IPostureProvider postureProvider)
            {
                posture = postureProvider.CurrentPosture;
                return true;
            }

            posture = bossController.CurrentPoise;
            return true;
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

        private void StopM3AttackableCoroutine()
        {
            if (m3AttackableCoroutine != null)
            {
                StopCoroutine(m3AttackableCoroutine);
                m3AttackableCoroutine = null;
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
            StopM3AttackableCoroutine();
        }

        private IEnumerator EnableAttackableAfterM3DelayRoutine(float delaySec)
        {
            yield return new WaitForSeconds(Mathf.Max(0f, delaySec));
            m3AttackableCoroutine = null;

            if (!isBerserkActive || bossController == null || !bossController.IsAlive) yield break;
            if (currentMilestone == BerserkMilestone.M3_CarlMidAir)
            {
                bossController.SetAttackableByPlayerAndPartner(true);
                Debug.Log($"<color=green>[BossBerserkTimeline] M3 開始 {delaySec:F1}s（時間軸 {timelineElapsed:F1}s），老卡爾恢復可被佩妮洛普攻擊與諾拉指定。</color>");
            }
        }

        private IEnumerator RunM5PlatformAndObstacleRoutine()
        {
            float exitSec = Mathf.Max(0f, m5ExitDuration);
            float obstacleSec = Mathf.Max(0f, obstaclePhaseDuration);

            SetHalfAirState(false);
            bossController?.SetAttackableByPlayerAndPartner(false);
            SuspendBossGravity();
            MovePlatforms(raise: true);
            MoveBossToHeightOverDuration(groundReferenceY + offscreenRiseHeight, exitSec);

            Debug.Log($"<color=cyan>[BossBerserkTimeline][M5] 平台上升中，老卡爾離開畫面（{exitSec:F1}s），之後再放障礙物（預警＋掃過共 {obstacleSec:F1}s）。</color>");

            if (exitSec > 0f)
            {
                yield return new WaitForSeconds(exitSec);
            }

            if (!isBerserkActive) yield break;

            SpawnSweepDebrisWave();

            if (obstacleSec > 0f)
            {
                yield return new WaitForSeconds(obstacleSec);
            }

            multiHitSkillCoroutine = null;
        }

        private IEnumerator RunTimelineFrom(BerserkMilestone startMilestone)
        {
            if (startMilestone <= BerserkMilestone.M1_PlatformRaise && !executedMilestones.Contains(BerserkMilestone.M1_PlatformRaise))
            {
                SyncTimelineToBaseTime(BerserkMilestone.M1_PlatformRaise);
                executedMilestones.Add(BerserkMilestone.M1_PlatformRaise);
                EnterMilestone(BerserkMilestone.M1_PlatformRaise);
                bossController?.SetAttackableByPlayerAndPartner(false);
                MovePlatforms(raise: false);
                SuspendBossGravity();
                MoveBossToHeightOverDuration(groundReferenceY + offscreenRiseHeight, carlRiseDuration);
            }

            if (startMilestone <= BerserkMilestone.M2_MinionsAndBagsDrop && !executedMilestones.Contains(BerserkMilestone.M2_MinionsAndBagsDrop))
            {
                yield return WaitUntilBaseTime(GetMilestoneBaseTime(BerserkMilestone.M2_MinionsAndBagsDrop));
                SyncTimelineToBaseTime(BerserkMilestone.M2_MinionsAndBagsDrop);
                executedMilestones.Add(BerserkMilestone.M2_MinionsAndBagsDrop);
                EnterMilestone(BerserkMilestone.M2_MinionsAndBagsDrop);
                bossController?.SetAttackableByPlayerAndPartner(false);
                SpawnMinionsAwayFromPlayer(minionSpawnCount);
                SpawnUniqueRandomBags(bagsPerWave);
            }

            if (startMilestone <= BerserkMilestone.M3_CarlMidAir && !executedMilestones.Contains(BerserkMilestone.M3_CarlMidAir))
            {
                yield return WaitUntilBaseTime(GetMilestoneBaseTime(BerserkMilestone.M3_CarlMidAir));
                SyncTimelineToBaseTime(BerserkMilestone.M3_CarlMidAir);
                executedMilestones.Add(BerserkMilestone.M3_CarlMidAir);
                EnterMilestone(BerserkMilestone.M3_CarlMidAir);
                bossController?.SetAttackableByPlayerAndPartner(false);
                SetHalfAirState(true);
                // B1.6：半空位置在場地中央。此時還在畫面外，直接對齊水平位置
                if (bossTransform != null)
                {
                    bossTransform.position = new Vector3(ResolveHalfAirX(), bossTransform.position.y, bossTransform.position.z);
                }
                MoveBossToHeightOverDuration(ResolveHalfAirY(), carlMidAirDropDuration);
                StopM3AttackableCoroutine();
                m3AttackableCoroutine = StartCoroutine(EnableAttackableAfterM3DelayRoutine(m3AttackableDelaySec));
            }

            if (startMilestone <= BerserkMilestone.M4_TripleSaw && !executedMilestones.Contains(BerserkMilestone.M4_TripleSaw))
            {
                yield return WaitUntilBaseTime(GetMilestoneBaseTime(BerserkMilestone.M4_TripleSaw));
                SyncTimelineToBaseTime(BerserkMilestone.M4_TripleSaw);
                executedMilestones.Add(BerserkMilestone.M4_TripleSaw);
                EnterMilestone(BerserkMilestone.M4_TripleSaw);
                StopM3AttackableCoroutine();
                bossController?.SetAttackableByPlayerAndPartner(true);

                yield return StartCoroutine(FlashAndExplodeAllBagsRoutine());

                multiHitSkillCoroutine = StartCoroutine(ExecuteTripleSawRoutine());
                yield return multiHitSkillCoroutine;
                multiHitSkillCoroutine = null;
            }

            if (startMilestone <= BerserkMilestone.M5_PlatformAndObstacle && !executedMilestones.Contains(BerserkMilestone.M5_PlatformAndObstacle))
            {
                yield return WaitUntilBaseTime(GetMilestoneBaseTime(BerserkMilestone.M5_PlatformAndObstacle));
                SyncTimelineToBaseTime(BerserkMilestone.M5_PlatformAndObstacle);
                executedMilestones.Add(BerserkMilestone.M5_PlatformAndObstacle);
                EnterMilestone(BerserkMilestone.M5_PlatformAndObstacle);
                StopM3AttackableCoroutine();

                multiHitSkillCoroutine = StartCoroutine(RunM5PlatformAndObstacleRoutine());
                yield return multiHitSkillCoroutine;
                multiHitSkillCoroutine = null;
            }

            if (startMilestone <= BerserkMilestone.M6_ArenaEndReentry && !executedMilestones.Contains(BerserkMilestone.M6_ArenaEndReentry))
            {
                yield return WaitUntilBaseTime(GetMilestoneBaseTime(BerserkMilestone.M6_ArenaEndReentry));
                SyncTimelineToBaseTime(BerserkMilestone.M6_ArenaEndReentry);
                executedMilestones.Add(BerserkMilestone.M6_ArenaEndReentry);
                EnterMilestone(BerserkMilestone.M6_ArenaEndReentry);
                yield return StartCoroutine(ExecuteM6ArenaEndReentryRoutine());
            }

            if (HasActiveSawsInFlight())
            {
                yield return StartCoroutine(WaitForActiveSawsToFinishRoutine());
            }

            bossController?.SetAttackableByPlayerAndPartner(true);
            isBerserkActive = false;
            timelineElapsed = 0f;
            mainAxisCoroutine = null;
            OnBerserkEnded?.Invoke();
            Debug.Log("<color=magenta>[BossBerserkTimeline] 狂暴時間軸完成，老卡爾已自遠離玩家的場地盡頭出場，小怪留場。</color>");
        }

        private void EnterMilestone(BerserkMilestone milestone)
        {
            currentMilestone = milestone;
            OnMilestoneReached?.Invoke(milestone);
            Debug.Log($"<color=cyan>[BossBerserkTimeline] 抵達節點：{milestone}（基礎時間 {GetMilestoneBaseTime(milestone):F1}s，當前時間 {timelineElapsed:F2}s）</color>");
        }

        private float ResolveArenaCenterXFallback()
        {
            if (directionResolver != null)
            {
                return directionResolver.ArenaCenterX;
            }

            if (arenaLeftEndPoint != null && arenaRightEndPoint != null)
            {
                return (arenaLeftEndPoint.position.x + arenaRightEndPoint.position.x) * 0.5f;
            }

            return 0f;
        }

        private bool ResolveAwayFromPlayerSide(Vector3? customOrigin, out bool spawnFromLeft)
        {
            if (directionResolver == null)
            {
                directionResolver = GetComponent<BossDirectionResolver>()
                    ?? GetComponentInParent<BossDirectionResolver>()
                    ?? (bossController != null ? bossController.GetComponent<BossDirectionResolver>() : null)
                    ?? FindAnyObjectByType<BossDirectionResolver>();
            }

            float centerX = ResolveArenaCenterXFallback();
            Vector3 arenaOrigin = customOrigin ?? new Vector3(centerX, groundReferenceY, transform.position.z);
            arenaOrigin.x = centerX;

            if (directionResolver != null)
            {
                WarningDirectionContext ctx = directionResolver.CaptureWarningContext(arenaOrigin);
                float dxFromCenter = ctx.playerPosAtWarning.x - centerX;
                if (Mathf.Abs(dxFromCenter) > 0.001f)
                {
                    spawnFromLeft = dxFromCenter > 0f;
                    return true;
                }
            }

            Transform playerTf = bossController != null && bossController.PlayerTransform != null
                ? bossController.PlayerTransform
                : UnityEngine.Object.FindAnyObjectByType<PlayerController>()?.transform;
            if (playerTf != null)
            {
                float dxFromCenter = playerTf.position.x - centerX;
                if (Mathf.Abs(dxFromCenter) > 0.001f)
                {
                    spawnFromLeft = dxFromCenter > 0f;
                    return true;
                }
            }

            spawnFromLeft = UnityEngine.Random.value >= 0.5f;
            return false;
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

            float flashSec = Mathf.Max(0.05f, bagFlashDuration);
            Debug.Log($"<color=red>[BossBerserkTimeline][M4] {activeBags.Count} 個屍袋開始預警（{flashSec:F2}s）並同時引爆！</color>");

            // 先閃爍並顯示範圍，時間到才爆炸（已經在閃的屍袋照自己的時間爆）
            for (int i = 0; i < activeBags.Count; i++)
            {
                GameObject bag = activeBags[i];
                OC_Bag ocBag = bag != null ? bag.GetComponent<OC_Bag>() : null;
                if (ocBag != null)
                {
                    ocBag.TriggerDelayedExplosion(flashSec, "BerserkM4");
                }
                else if (bag != null)
                {
                    TryTriggerBagExplosion(bag);
                }
            }

            // 等到全部爆完再放圓鋸，圓鋸與屍袋不同時存在；另留上限避免卡住
            float waited = 0f;
            while (waited < flashSec + 0.5f && activeBags.Exists(b => b != null))
            {
                waited += Time.deltaTime;
                yield return null;
            }

            spawnedBags.RemoveAll(b => b == null);
        }

        private static void TryTriggerBagExplosion(GameObject bag)
        {
            if (bag == null) return;

            IExplodable explodable = bag.GetComponent<IExplodable>() ?? bag.GetComponentInChildren<IExplodable>();
            if (explodable != null)
            {
                explodable.Explode();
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

        /// <summary>升出畫面後要停在畫面外，不能被重力拉回來。回到地面時由 SetHalfAirState(false) 恢復。</summary>
        private void SuspendBossGravity()
        {
            Rigidbody2D bossRb = bossTransform != null ? bossTransform.GetComponent<Rigidbody2D>() : null;
            if (bossRb == null) return;
            bossRb.gravityScale = 0f;
            bossRb.linearVelocity = Vector2.zero;
        }

        private void MoveBossToHeightOverDuration(float targetY, float durationSec)
        {
            if (bossTransform == null) return;
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
            }
            bossHeightCoroutine = StartCoroutine(MoveBossHeightOverDurationRoutine(targetY, durationSec));
        }

        private IEnumerator MoveBossHeightOverDurationRoutine(float targetY, float durationSec)
        {
            float startY = bossTransform.position.y;
            float duration = Mathf.Max(0.05f, durationSec);
            float elapsed = 0f;

            while (bossTransform != null && elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                Vector3 pos = bossTransform.position;
                pos.y = Mathf.Lerp(startY, targetY, t);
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
            if (berserkPlatforms == null || berserkPlatforms.Length == 0)
            {
                Debug.LogWarning("[BossBerserkTimeline] berserkPlatforms 尚未在場景指定平台物件，略過平台移動。");
                return;
            }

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
                Vector3 targetPos = dropPoint.position;

                GameObject bagObj = Instantiate(bagPrefab, targetPos, Quaternion.identity);
                // 候選點只決定水平位置，屍袋要落到地面，爆炸才炸得到人
                BoxCollider2D bagBox = bagObj.GetComponentInChildren<BoxCollider2D>();
                float bagHalfHeight = bagBox != null
                    ? (bagBox.size.y * 0.5f - bagBox.offset.y) * Mathf.Abs(bagBox.transform.lossyScale.y)
                    : 1.1f;
                targetPos.y = groundReferenceY + bagHalfHeight;
                OC_Bag bag = bagObj.GetComponent<OC_Bag>();
                if (bag != null)
                {
                    // 從候選點上方（畫面外）落下
                    float dropHeight = Mathf.Max(2.5f, dropPoint.position.y + 2.5f - targetPos.y);
                    bag.BeginDropSequence(targetPos, bagDropDuration, allowDamageWhileDropping: false, startHeight: dropHeight);
                }
                spawnedBags.Add(bagObj);
            }

            Debug.Log($"<color=yellow>[BossBerserkTimeline] 已於 {spawnCount} 個不重複隨機候選點降下屍袋（降下 {bagDropDuration:F1}s、不傷害）。</color>");
        }

        private void SpawnMinionsAwayFromPlayer(int count)
        {
            if (minionPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 minionPrefab，略過小怪生成。");
                return;
            }

            ResolveAwayFromPlayerSide(null, out bool awayFromLeft);
            float centerX = ResolveArenaCenterXFallback();
            List<Transform> preferredPoints = new List<Transform>();
            List<Transform> fallbackPoints = new List<Transform>();

            if (minionSpawnPoints != null)
            {
                for (int i = 0; i < minionSpawnPoints.Length; i++)
                {
                    Transform pt = minionSpawnPoints[i];
                    if (pt == null) continue;
                    bool isLeftPoint = pt.position.x < centerX;
                    if (isLeftPoint == awayFromLeft)
                    {
                        preferredPoints.Add(pt);
                    }
                    else
                    {
                        fallbackPoints.Add(pt);
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 spawnPos;
                if (preferredPoints.Count > 0)
                {
                    Transform pt = preferredPoints[i % preferredPoints.Count];
                    spawnPos = new Vector3(pt.position.x + i * 0.6f * (awayFromLeft ? 1f : -1f), pt.position.y, pt.position.z);
                }
                else if (fallbackPoints.Count > 0)
                {
                    Transform pt = fallbackPoints[i % fallbackPoints.Count];
                    spawnPos = new Vector3(pt.position.x + i * 0.6f * (awayFromLeft ? 1f : -1f), pt.position.y, pt.position.z);
                }
                else
                {
                    float baseX = awayFromLeft ? -7f : 7f;
                    spawnPos = new Vector3(baseX + i * 0.8f * (awayFromLeft ? 1f : -1f), groundReferenceY, 0f);
                }

                Instantiate(minionPrefab, spawnPos, Quaternion.identity);
            }

            Debug.Log($"<color=yellow>[BossBerserkTimeline][M2] 已於遠離玩家側（{(awayFromLeft ? "左" : "右")}）生成 {count} 隻小怪。</color>");
        }

        private OC_Saw.SawLaneBand GetTripleSawBandForIndex(int slashIndex)
        {
            return slashIndex % 2 == 1
                ? OC_Saw.SawLaneBand.UpperLane_2_5_to_10
                : OC_Saw.SawLaneBand.LowerLane_0_to_3;
        }

        private float GetDefaultHeightForBand(OC_Saw.SawLaneBand band)
        {
            return band == OC_Saw.SawLaneBand.UpperLane_2_5_to_10
                ? groundReferenceY + 3.0f
                : groundReferenceY + 1.0f;
        }

        private IEnumerator ExecuteTripleSawRoutine()
        {
            int count = Mathf.Max(1, sawComboCount);
            float interval = count > 1 ? sawTotalDuration / count : sawTotalDuration;

            for (int i = 0; i < count; i++)
            {
                OC_Saw.SawLaneBand band = GetTripleSawBandForIndex(i);
                ResolveAwayFromPlayerSide(null, out bool fromLeft);
                SpawnSingleSaw(fromLeft, band);
                yield return new WaitForSeconds(interval);
            }

            if (HasActiveSawsInFlight())
            {
                yield return StartCoroutine(WaitForActiveSawsToFinishRoutine());
            }
        }

        private void SpawnSingleSaw(bool fromLeft, OC_Saw.SawLaneBand band)
        {
            if (sawPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 sawPrefab，略過圓鋸生成。");
                return;
            }

            Transform point = fromLeft ? sawSpawnPointLeft : sawSpawnPointRight;
            float defaultY = GetDefaultHeightForBand(band);
            Vector3 pos = point != null
                ? new Vector3(point.position.x, point.position.y, point.position.z)
                : new Vector3(fromLeft ? -10f : 10f, defaultY, 0f);
            Vector2 dir = fromLeft ? Vector2.right : Vector2.left;
            GameObject ownerObj = bossController != null ? bossController.gameObject : gameObject;

            GameObject sawObj = Instantiate(sawPrefab, pos, Quaternion.identity);
            activeSpawnedSaws.Add(sawObj);
            InitializeSawSafe(sawObj, dir, band, ownerObj);
        }

        private static void InitializeSawSafe(GameObject sawObj, Vector2 dir, OC_Saw.SawLaneBand laneBand, GameObject ownerObj)
        {
            if (sawObj == null) return;

            ISawInitializable initializable = sawObj.GetComponent<ISawInitializable>() ?? sawObj.GetComponentInChildren<ISawInitializable>();
            if (initializable != null)
            {
                initializable.Initialize(dir, laneBand, ownerObj);
                return;
            }

            OC_Saw saw = sawObj.GetComponent<OC_Saw>() ?? sawObj.GetComponentInChildren<OC_Saw>();
            if (saw != null)
            {
                saw.Initialize(dir, laneBand, ownerObj);
            }
        }

        private void SpawnSweepDebrisWave()
        {
            if (sweepDebrisPrefab == null)
            {
                Debug.LogWarning("[BossBerserkTimeline] 尚未設定 sweepDebrisPrefab，略過掃場障礙物生成。");
                return;
            }

            bool randomLeft = UnityEngine.Random.value >= 0.5f;
            bool hasAwaySide = ResolveAwayFromPlayerSide(null, out bool awayFromLeft);
            bool fromRight = hasAwaySide ? !awayFromLeft : !randomLeft;

            Transform point = fromRight ? debrisSpawnPointRight : debrisSpawnPointLeft;
            Vector3 pos = point != null
                ? point.position
                : new Vector3(fromRight ? 11f : -11f, groundReferenceY + 5f, 0f);
            Vector2 dir = fromRight ? Vector2.left : Vector2.right;
            GameObject ownerObj = bossController != null ? bossController.gameObject : gameObject;

            GameObject debrisObj = Instantiate(sweepDebrisPrefab, pos, Quaternion.identity);
            InitializeDebrisSafe(debrisObj, dir, ownerObj);
        }

        private static void InitializeDebrisSafe(GameObject debrisObj, Vector2 dir, GameObject ownerObj)
        {
            if (debrisObj == null) return;

            ISweepDebrisInitializable initializable = debrisObj.GetComponent<ISweepDebrisInitializable>() ?? debrisObj.GetComponentInChildren<ISweepDebrisInitializable>();
            if (initializable != null)
            {
                initializable.Initialize(dir, ownerObj);
                return;
            }

            OC_SweepDebris debris = debrisObj.GetComponent<OC_SweepDebris>() ?? debrisObj.GetComponentInChildren<OC_SweepDebris>();
            if (debris != null)
            {
                debris.Initialize(dir, ownerObj);
            }
        }

        private Vector3 GetArenaEndPosition()
        {
            ResolveAwayFromPlayerSide(null, out bool awayFromLeft);
            Transform endPoint = awayFromLeft ? arenaLeftEndPoint : arenaRightEndPoint;
            if (endPoint != null)
            {
                return endPoint.position;
            }
            return new Vector3(awayFromLeft ? -10f : 10f, groundReferenceY, 0f);
        }

        private IEnumerator ExecuteM6ArenaEndReentryRoutine()
        {
            if (bossHeightCoroutine != null)
            {
                StopCoroutine(bossHeightCoroutine);
                bossHeightCoroutine = null;
            }

            MovePlatforms(raise: false);
            SetHalfAirState(false);
            bossController?.SetAttackableByPlayerAndPartner(true);

            if (bossTransform != null)
            {
                Vector3 endPos = GetArenaEndPosition();
                Vector3 targetPos = new Vector3(endPos.x, BossGroundY, bossTransform.position.z);
                float faceDir = targetPos.x >= ResolveArenaCenterXFallback() ? -1f : 1f;

                if (bossController != null && bossController.SpriteRenderer != null)
                {
                    bossController.SpriteRenderer.flipX = faceDir > 0f;
                }

                float duration = Mathf.Max(0.05f, m6ReentryDuration);
                Vector3 startPos = bossTransform.position;
                // 已在畫面外時先移到場地盡頭上方再落下；還在畫面內（韌性提前推進）就直接移動過去
                if (startPos.y - bossFootToCenter > GetScreenTopY())
                {
                    startPos.x = targetPos.x;
                }
                float elapsed = 0f;

                while (bossTransform != null && elapsed < duration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);
                    bossTransform.position = Vector3.Lerp(startPos, targetPos, t);
                    yield return null;
                }

                if (bossTransform != null)
                {
                    bossTransform.position = targetPos;
                }
            }
        }
    }
}