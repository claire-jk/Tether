using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Duck : MonoBehaviour
    {
        [Serializable]
        public class DuckLane
        {
            public int laneIndex;
            public Transform topAnchor;
            public Transform groundAnchor;
            public GameObject activeBag;
            public bool isTriggered;
            public bool isExploded;
        }

        [Header("場地寬度統一設定（B1.1 寬 17.8）")]
        protected BossController bossController;
        [SerializeField] private bool useArenaWidth = true;
        [SerializeField] private float arenaWidth = 17.8f;
        [SerializeField] private float arenaCenterX = 0f;
        [Tooltip("雙邊圓鋸起點離場地邊緣的內縮距離；負值＝往場外移，多留反應時間")]
        [SerializeField] private float sawEdgeInset = -1.5f;
        [SerializeField] private bool alignSideMinionsToArena = true;
        [SerializeField] private float minionEdgeInset = 0.4f;

        [Header("Shoot the Duck 時序與屍袋參數")]
        [SerializeField] private float dropDuration = 1.0f;            // 0.0s 屍袋降下 1 秒（同時左右各 1 隻小怪）
        [SerializeField] private float sharedFuseDuration = 8.0f;      // 降下 1 秒後共用引信 8 秒
        [SerializeField] private float breakFlashDuration = 0.5f;      // 被打破後閃爍 0.5 秒
        [SerializeField] private float flashInterval = 0.08f;
        [SerializeField] private float simultaneousExplodeTime = 9.0f;  // 9.0 秒剩餘同時爆炸
        [SerializeField] private float sawSweepTime = 9.5f;            // 9.5 秒兩側下半場圓鋸朝中間掃

        [Header("三條直條與爆炸範圍參數")]
        [SerializeField] private int laneCount = 3;
        [SerializeField] private GameObject bagPrefab;
        [SerializeField] private Transform[] laneTopAnchors;
        [SerializeField] private Transform[] laneGroundAnchors;
        [SerializeField] private float laneExplosionWidth = 5.9f;       // 直條爆炸寬約 5.9
        [SerializeField] private float laneExplosionDamage = 30f;      // 30 傷害
        [Tooltip("屍袋爆炸為以屍袋為中心的圓形（2026/12/12 決策：所有屍袋都炸圓形，只差半徑）。預設 6.2：屍袋停在高度 7 時，圓在角色受擊框上緣（約 1.6）的寬度約 6.1，接近一條直條（5.9）")]
        [SerializeField] private float bagExplosionRadius = 6.2f;
        private const float FinalWarningSec = 1.5f;   // 共用引信剩多久時，剩下的屍袋開始閃爍
        private static readonly Color BagFlashColor = new Color(1f, 0.35f, 0.35f, 0.6f);
        [Tooltip("沒有設定 laneGroundAnchors 時，屍袋停留的世界高度（地面 y=0）。需高於諾拉二段跳＋身高，諾拉才碰不到（B1.10）。不跟隨老卡爾的位置，避免老卡爾在半空時屍袋被放到畫面外")]
        [SerializeField] private float highBagRestWorldY = 7.0f;
        [Tooltip("高空屍袋從停留位置上方多高開始降下")]
        [SerializeField] private float highBagDropStartOffset = 2.5f;

        [Header("9.5 秒兩側下半場圓鋸與 0.0 秒左右小怪設定")]
        [SerializeField] private GameObject sawPrefab;
        [SerializeField] private float leftSawStartX = -8.9f;
        [SerializeField] private float rightSawStartX = 8.9f;
        [SerializeField] private float lowerSawY = 1.5f;
        [SerializeField] private GameObject minionPrefab;
        [SerializeField] private float leftMinionX = -8.5f;
        [SerializeField] private float rightMinionX = 8.5f;
        [SerializeField] private float minionSpawnY = 0f;

        private readonly List<DuckLane> lanes = new List<DuckLane>();
        private readonly List<GameObject> spawnedObjects = new List<GameObject>();
        private Coroutine sequenceCoroutine;
        private bool isRunning = false;
        private float remainingFuse = 0f;
        private int firstBrokenLaneIndex = -1;
        private int playerBrokenLaneCount = 0;
        private bool hasLoggedDuckResult = false;

        public bool IsRunning => isRunning;
        public float RemainingFuse => remainingFuse;
        public string FirstBrokenDuckLaneLabel => firstBrokenLaneIndex >= 0 ? $"Lane_{firstBrokenLaneIndex}" : "None";

        public event Action OnDuckStarted;
        public event Action<int> OnLaneDetonated;
        public event Action OnFuseExpired;
        public event Action OnDuckCompleted;

        protected virtual void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>()
                    ?? GetComponentInParent<BossController>()
                    ?? FindAnyObjectByType<BossController>();
            }
        }

        private float GetEffectiveArenaWidth()
        {
            return Mathf.Max(0.1f, arenaWidth);
        }

        private float GetEffectiveArenaCenterX()
        {
            return arenaCenterX;
        }

        private float GetResolvedLeftSawX()
        {
            if (!useArenaWidth) return leftSawStartX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() - Mathf.Max(0f, halfWidth - sawEdgeInset);
        }

        private float GetResolvedRightSawX()
        {
            if (!useArenaWidth) return rightSawStartX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() + Mathf.Max(0f, halfWidth - sawEdgeInset);
        }

        private float GetResolvedLeftMinionX()
        {
            if (!alignSideMinionsToArena) return leftMinionX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() - Mathf.Max(0f, halfWidth - minionEdgeInset);
        }

        private float GetResolvedRightMinionX()
        {
            if (!alignSideMinionsToArena) return rightMinionX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() + Mathf.Max(0f, halfWidth - minionEdgeInset);
        }

        [ContextMenu("測試：啟動 Shoot the Duck")]
        public void StartDuckGame()
        {
            StopDuckGame();

            isRunning = true;
            remainingFuse = sharedFuseDuration;
            firstBrokenLaneIndex = -1;
            playerBrokenLaneCount = 0;
            hasLoggedDuckResult = false;

            // 0.0 秒：屍袋降下同時，左右兩端各出現 1 隻小怪
            SpawnSideMinions();
            BuildLanesAndSpawnHighAirBags();

            OnDuckStarted?.Invoke();
            Debug.Log($"<color=cyan>[MX_Duck] 0.0s 啟動（場地寬 {GetEffectiveArenaWidth():F2}，圓鋸 X=[{GetResolvedLeftSawX():F2}, {GetResolvedRightSawX():F2}]）！左右小怪各 1 隻生成，三條直條屍袋降下 1.0s 後進入 8.0s 共用引信，9.5s 兩側圓鋸掃動。</color>");

            sequenceCoroutine = StartCoroutine(DuckTimelineRoutine());
        }

        public void StopDuckGame()
        {
            bool wasRunning = isRunning;
            if (sequenceCoroutine != null)
            {
                StopCoroutine(sequenceCoroutine);
                sequenceCoroutine = null;
            }
            isRunning = false;
            remainingFuse = 0f;
            if (wasRunning && !hasLoggedDuckResult)
            {
                RecordDuckHybridResult("Stopped");
            }
            ClearAllSpawned();
        }

        private void RecordDuckHybridResult(string outcome)
        {
            if (hasLoggedDuckResult) return;
            hasLoggedDuckResult = true;

            DevToolsGMAndCsvLogger.Instance?.LogHybridMechanicResult(
                mechanicName: GetType().Name,
                outcome: outcome,
                value: playerBrokenLaneCount,
                detail: $"BrokenLanes={playerBrokenLaneCount}/{laneCount}",
                firstBrokenDuckLane: FirstBrokenDuckLaneLabel
            );
        }

        private void BuildLanesAndSpawnHighAirBags()
        {
            lanes.Clear();
            int count = Mathf.Max(1, laneCount);
            float centerXBase = GetEffectiveArenaCenterX();

            for (int i = 0; i < count; i++)
            {
                float laneCenterX = centerXBase + (i - (count - 1) * 0.5f) * laneExplosionWidth;
                Transform topAnchor = (laneTopAnchors != null && i < laneTopAnchors.Length) ? laneTopAnchors[i] : null;
                Transform groundAnchor = (laneGroundAnchors != null && i < laneGroundAnchors.Length) ? laneGroundAnchors[i] : null;

                Vector3 groundPos = groundAnchor != null
                    ? groundAnchor.position
                    : new Vector3(laneCenterX, transform.position.y, transform.position.z);

                Vector3 highAirPos = topAnchor != null
                    ? topAnchor.position
                    : (groundPos + Vector3.up * 4.0f);

                DuckLane lane = new DuckLane
                {
                    laneIndex = i,
                    topAnchor = topAnchor,
                    groundAnchor = groundAnchor,
                    isTriggered = false,
                    isExploded = false
                };

                if (bagPrefab != null)
                {
                    // 屍袋停在高空（諾拉無法接觸），從更高處降下
                    Vector3 restPos = groundAnchor != null
                        ? groundAnchor.position
                        : new Vector3(laneCenterX, highBagRestWorldY, transform.position.z);
                    groundPos = restPos;
                    highAirPos = topAnchor != null ? topAnchor.position : restPos + Vector3.up * highBagDropStartOffset;
                }

                if (bagPrefab != null)
                {
                    GameObject bagObj = Instantiate(bagPrefab, highAirPos, Quaternion.identity);
                    spawnedObjects.Add(bagObj);
                    lane.activeBag = bagObj;

                    DuckBagHook hook = bagObj.GetComponent<DuckBagHook>();
                    if (hook == null)
                    {
                        hook = bagObj.AddComponent<DuckBagHook>();
                    }
                    hook.Bind(this, lane);

                    OC_BagHigh highBag = bagObj.GetComponent<OC_BagHigh>();
                    OC_Bag bagComp = bagObj.GetComponent<OC_Bag>();
                    if (highBag != null)
                    {
                        // 由共用引信控制：關閉自身引信，被打破時通知本機制處理閃爍與直條爆炸
                        DuckLane boundLane = lane;
                        highBag.SetExternalControl(true);
                        highBag.Broken += _ => NotifyBagBroken(boundLane);
                        highBag.BeginDropSequence(groundPos, dropDuration);
                    }
                    else if (bagComp != null)
                    {
                        // 由共用引信控制：關閉自身引信，被打破時通知本機制處理閃爍與爆炸
                        DuckLane boundLane = lane;
                        bagComp.SetExternalControl(true);
                        bagComp.Broken += _ => NotifyBagBroken(boundLane);
                        bagComp.BeginDropSequence(groundPos, dropDuration, allowDamageWhileDropping: false);
                    }
                    else
                    {
                        StartCoroutine(SimpleBagDropRoutine(bagObj, highAirPos, groundPos, dropDuration));
                    }
                }

                lanes.Add(lane);
            }
        }

        private IEnumerator SimpleBagDropRoutine(GameObject bagObj, Vector3 fromPos, Vector3 toPos, float duration)
        {
            float t = 0f;
            float dur = Mathf.Max(0.05f, duration);
            while (t < dur)
            {
                if (bagObj == null) yield break;
                t += Time.deltaTime;
                bagObj.transform.position = Vector3.Lerp(fromPos, toPos, Mathf.Clamp01(t / dur));
                yield return null;
            }
            if (bagObj != null)
            {
                bagObj.transform.position = toPos;
            }
        }

        private IEnumerator DuckTimelineRoutine()
        {
            // 0.0s ~ 1.0s：屍袋降下 1 秒（左右小怪已於 0.0s 生成，圓鋸尚未生成）
            float dropTimer = 0f;
            while (dropTimer < dropDuration)
            {
                dropTimer += Time.deltaTime;
                yield return null;
            }

            // 1.0s ~ 9.0s：共用引信 8 秒
            remainingFuse = sharedFuseDuration;
            bool swellStarted = false;
            while (remainingFuse > 0f)
            {
                remainingFuse = Mathf.Max(0f, remainingFuse - Time.deltaTime);
                // 引信快到底時，剩下的屍袋鼓脹並閃爍預警（只有外觀，不影響時間）
                if (remainingFuse <= FinalWarningSec)
                {
                    bool dim = Mathf.FloorToInt(remainingFuse / Mathf.Max(0.03f, flashInterval)) % 2 == 1;
                    foreach (DuckLane lane in lanes)
                    {
                        if (lane.activeBag == null || lane.isTriggered || lane.isExploded) continue;
                        SpriteRenderer bagRenderer = lane.activeBag.GetComponentInChildren<SpriteRenderer>();
                        if (bagRenderer == null) continue;
                        bagRenderer.color = dim ? BagFlashColor : Color.white;
                        if (!swellStarted) Tether.Visual.BagSwellFx.Begin(bagRenderer, bagExplosionRadius, remainingFuse);
                    }
                    swellStarted = true;
                }
                yield return null;
            }

            // 9.0s：剩餘屍袋同時爆炸
            Debug.Log("<color=red>[MX_Duck] 9.0 秒到！剩餘未引爆直條屍袋同時爆炸！</color>");
            OnFuseExpired?.Invoke();

            List<Coroutine> simExplosions = new List<Coroutine>();
            for (int i = 0; i < lanes.Count; i++)
            {
                DuckLane lane = lanes[i];
                if (!lane.isTriggered && !lane.isExploded)
                {
                    simExplosions.Add(StartCoroutine(FlashAndExplodeLaneRoutine(lane, flashDuration: 0f)));
                }
            }
            for (int i = 0; i < simExplosions.Count; i++)
            {
                yield return simExplosions[i];
            }

            // 9.0s ~ 9.5s：等待至 9.5 秒
            float elapsedSinceStart = dropDuration + sharedFuseDuration;
            float waitToSaw = Mathf.Max(0f, sawSweepTime - elapsedSinceStart);
            if (waitToSaw > 0f)
            {
                yield return new WaitForSeconds(waitToSaw);
            }

            // 9.5s：兩側下半場圓鋸朝中間掃，交錯後繼續鋸到對面場邊
            Debug.Log("<color=red>[MX_Duck] 9.5 秒到！兩側下半場圓鋸朝中間掃動！</color>");
            SpawnLowerSaws();

            // 圓鋸消失後才算結束；提早回報會讓狀態離開時把圓鋸清掉
            while (spawnedObjects.Exists(o => o != null && o.GetComponent<OC_Saw>() != null))
            {
                yield return null;
            }

            RecordDuckHybridResult("Completed");
            isRunning = false;
            remainingFuse = 0f;
            sequenceCoroutine = null;
            OnDuckCompleted?.Invoke();
        }

        public void NotifyBagBroken(DuckLane lane)
        {
            if (!isRunning || lane == null || lane.isTriggered || lane.isExploded) return;

            lane.isTriggered = true;
            playerBrokenLaneCount++;
            if (firstBrokenLaneIndex < 0)
            {
                firstBrokenLaneIndex = lane.laneIndex;
            }
            Debug.Log($"<color=yellow>[MX_Duck] 直條 {lane.laneIndex} 屍袋被打破（首破直條：{FirstBrokenDuckLaneLabel}）！閃爍 {breakFlashDuration:F1}s 後炸整條直條！</color>");
            StartCoroutine(FlashAndExplodeLaneRoutine(lane, breakFlashDuration));
        }

        private IEnumerator FlashAndExplodeLaneRoutine(DuckLane lane, float flashDuration)
        {
            if (lane == null || lane.isExploded) yield break;
            lane.isTriggered = true;

            GameObject bagObj = lane.activeBag;
            SpriteRenderer sr = bagObj != null ? bagObj.GetComponentInChildren<SpriteRenderer>() : null;

            if (flashDuration > 0f && bagObj != null)
            {
                Tether.Visual.BagSwellFx.Begin(sr, bagExplosionRadius, flashDuration);
                Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Alert, bagObj.transform.position);
                float timer = 0f;
                bool dim = false;
                float interval = Mathf.Max(0.03f, flashInterval);
                while (timer < flashDuration)
                {
                    if (bagObj == null) break;
                    timer += interval;
                    dim = !dim;
                    if (sr != null)
                    {
                        sr.color = dim ? BagFlashColor : Color.white;
                    }
                    yield return new WaitForSeconds(interval);
                }
            }

            if (lane.isExploded) yield break;
            lane.isExploded = true;

            Vector3 center = GetLaneCenterWorldPos(lane);
            if (bagObj != null)
            {
                center = bagObj.transform.position;
                OC_Bag ocBag = bagObj.GetComponent<OC_Bag>();
                if (ocBag != null)
                {
                    ocBag.ForceClearWithoutExplosion();
                }
                OC_BagHigh ocBagHigh = bagObj.GetComponent<OC_BagHigh>();
                if (ocBagHigh != null)
                {
                    ocBagHigh.ForceClearWithoutExplosion();
                }
                Destroy(bagObj);
                lane.activeBag = null;
            }

            ExplodeAroundBag(lane.laneIndex, center);
            OnLaneDetonated?.Invoke(lane.laneIndex);
        }

        private Vector3 GetLaneCenterWorldPos(DuckLane lane)
        {
            if (lane.groundAnchor != null) return lane.groundAnchor.position;
            if (lane.activeBag != null) return lane.activeBag.transform.position;
            int count = Mathf.Max(1, laneCount);
            float x = GetEffectiveArenaCenterX() + (lane.laneIndex - (count - 1) * 0.5f) * laneExplosionWidth;
            return new Vector3(x, transform.position.y, transform.position.z);
        }

        /// <summary>以屍袋為中心的圓形爆炸（半徑 bagExplosionRadius）：操控角色受傷、小怪直接擊殺。</summary>
        private void ExplodeAroundBag(int laneIndex, Vector2 center)
        {
            if (!Tether.Visual.BagBurstFx.Play(center, bagExplosionRadius)) ExplosionRangeVisual.Burst(center, bagExplosionRadius);
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Burst, center);
            Collider2D[] hits = Physics2D.OverlapCircleAll(center, bagExplosionRadius);

            HashSet<GameObject> hitRoots = new HashSet<GameObject>();
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

                // 直條內小怪直接擊殺
                MinionController minion = col.GetComponent<MinionController>() ?? col.GetComponentInParent<MinionController>();
                if (minion != null && !hitRoots.Contains(minion.gameObject))
                {
                    hitRoots.Add(minion.gameObject);
                    IDamageable minionDmg = minion.GetComponent<IDamageable>() ?? minion.GetComponentInChildren<IDamageable>();
                    if (minionDmg != null && minionDmg.IsAlive)
                    {
                        CombatHitInfo killHit = new CombatHitInfo(
                            damage: 999999f,
                            poiseDamage: 0f,
                            hitStunDuration: 0f,
                            sourceType: DamageSourceType.Environment,
                            attacker: gameObject,
                            hitDirection: Vector2.zero,
                            canBeParried: false,
                            attackId: "MX_DUCK_LANE_MINION_KILL",
                            hitPosition: minion.transform.position
                        );
                        CombatHitUtility.SendHit(minion.gameObject, killHit);
                    }
                    else
                    {
                        Destroy(minion.gameObject);
                    }
                    continue;
                }

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject root = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (root.GetComponent<BossController>() != null) continue;
                if (root.GetComponent<OC_Bag>() != null || root.GetComponent<OC_BagHigh>() != null) continue;
                if (hitRoots.Contains(root)) continue;
                hitRoots.Add(root);

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: laneExplosionDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.25f,
                    sourceType: DamageSourceType.Environment,
                    attacker: gameObject,
                    hitDirection: Vector2.zero,
                    canBeParried: true,
                    attackId: "MX_DUCK_LANE_EXPLOSION",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }

            Debug.Log($"<color=red>[MX_Duck] 直條 {laneIndex} 屍袋爆炸（中心=({center.x:F2},{center.y:F2})，半徑={bagExplosionRadius:F1}，傷害={laneExplosionDamage}）！</color>");
        }

        private void SpawnSideMinions()
        {
            SpawnSideMinion("MX_Duck_Minion_Left", new Vector3(GetResolvedLeftMinionX(), minionSpawnY, transform.position.z));
            SpawnSideMinion("MX_Duck_Minion_Right", new Vector3(GetResolvedRightMinionX(), minionSpawnY, transform.position.z));
        }

        private void SpawnLowerSaws()
        {
            if (sawPrefab == null) return;

            Vector3 leftPos = new Vector3(GetResolvedLeftSawX(), lowerSawY, transform.position.z);
            Vector3 rightPos = new Vector3(GetResolvedRightSawX(), lowerSawY, transform.position.z);

            GameObject leftSaw = Instantiate(sawPrefab, leftPos, Quaternion.identity);
            GameObject rightSaw = Instantiate(sawPrefab, rightPos, Quaternion.identity);
            spawnedObjects.Add(leftSaw);
            spawnedObjects.Add(rightSaw);

            if (leftSaw.TryGetComponent<ISawInitializable>(out var leftInit))
            {
                leftInit.Initialize(Vector2.right, OC_Saw.SawLaneBand.LowerLane_0_to_3, gameObject);
            }
            if (rightSaw.TryGetComponent<ISawInitializable>(out var rightInit))
            {
                rightInit.Initialize(Vector2.left, OC_Saw.SawLaneBand.LowerLane_0_to_3, gameObject);
            }
        }

        private void SpawnSideMinion(string fallbackName, Vector3 pos)
        {
            GameObject minion;
            if (minionPrefab != null)
            {
                minion = Instantiate(minionPrefab, pos, Quaternion.identity);
            }
            else
            {
                minion = new GameObject(fallbackName);
                minion.transform.position = pos;
                BoxCollider2D col = minion.AddComponent<BoxCollider2D>();
                col.isTrigger = true;
            }
            spawnedObjects.Add(minion);
        }

        private void ClearAllSpawned()
        {
            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Destroy(spawnedObjects[i]);
                }
            }
            spawnedObjects.Clear();
            lanes.Clear();
        }

        private sealed class DuckBagHook : MonoBehaviour
        {
            private MX_Duck owner;
            private DuckLane lane;
            private bool notified;

            public void Bind(MX_Duck ownerDuck, DuckLane targetLane)
            {
                owner = ownerDuck;
                lane = targetLane;
                notified = false;
            }

            private void OnDestroy()
            {
                if (notified || owner == null || lane == null || !owner.isRunning) return;
                notified = true;
                owner.NotifyBagBroken(lane);
            }
        }
    }
}