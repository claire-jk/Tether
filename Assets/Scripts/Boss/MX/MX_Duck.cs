using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_Duck : MonoBehaviour
    {
        [Serializable]
        public class DuckLane
        {
            public int laneIndex;
            public Transform[] laneAnchors;
            public readonly List<GameObject> activeBags = new List<GameObject>();
            public bool isDetonated;
        }

        [Header("Shoot the Duck 參數")]
        [SerializeField] private float sharedFuseDuration = 8.0f;    // 共用引信 8 秒
        [SerializeField] private int laneCount = 3;                   // 三條直條
        [SerializeField] private int bagsPerLane = 2;
        [SerializeField] private GameObject bagPrefab;
        [SerializeField] private Transform[] lane0Points;
        [SerializeField] private Transform[] lane1Points;
        [SerializeField] private Transform[] lane2Points;
        [SerializeField] private float chainExplosionDelay = 0.08f;

        private readonly List<DuckLane> lanes = new List<DuckLane>();
        private Coroutine fuseCoroutine;
        private bool isRunning = false;
        private float remainingFuse = 0f;

        public bool IsRunning => isRunning;
        public float RemainingFuse => remainingFuse;

        public event Action OnDuckStarted;
        public event Action<int> OnLaneDetonated;
        public event Action OnFuseExpired;
        public event Action OnDuckCompleted;

        [ContextMenu("測試：啟動 Shoot the Duck（引信 8 秒）")]
        public void StartDuckGame()
        {
            StopDuckGame();

            isRunning = true;
            remainingFuse = sharedFuseDuration;
            BuildLanesAndSpawnBags();

            OnDuckStarted?.Invoke();
            Debug.Log($"<color=cyan>[MX_Duck] Shoot the Duck 啟動！三條直條共用引信 {sharedFuseDuration:F1} 秒。</color>");

            fuseCoroutine = StartCoroutine(SharedFuseRoutine());
        }

        public void StopDuckGame()
        {
            if (fuseCoroutine != null)
            {
                StopCoroutine(fuseCoroutine);
                fuseCoroutine = null;
            }
            isRunning = false;
            remainingFuse = 0f;
            ClearAllLanes();
        }

        private void BuildLanesAndSpawnBags()
        {
            lanes.Clear();
            int count = Mathf.Max(1, laneCount);

            for (int i = 0; i < count; i++)
            {
                DuckLane lane = new DuckLane
                {
                    laneIndex = i,
                    laneAnchors = GetLaneAnchors(i),
                    isDetonated = false
                };

                SpawnBagsForLane(lane);
                lanes.Add(lane);
            }
        }

        private Transform[] GetLaneAnchors(int index)
        {
            return index switch
            {
                0 => lane0Points,
                1 => lane1Points,
                2 => lane2Points,
                _ => null
            };
        }

        private void SpawnBagsForLane(DuckLane lane)
        {
            if (bagPrefab == null) return;

            int spawnCount = Mathf.Max(1, bagsPerLane);
            for (int i = 0; i < spawnCount; i++)
            {
                Vector3 pos;
                if (lane.laneAnchors != null && lane.laneAnchors.Length > 0)
                {
                    Transform anchor = lane.laneAnchors[i % lane.laneAnchors.Length];
                    pos = anchor != null ? anchor.position : new Vector3((lane.laneIndex - 1) * 3.5f, 1.5f + i * 1.5f, 0f);
                }
                else
                {
                    pos = new Vector3((lane.laneIndex - 1) * 3.5f, 1.5f + i * 1.5f, 0f);
                }

                GameObject bag = Instantiate(bagPrefab, pos, Quaternion.identity);
                lane.activeBags.Add(bag);

                DuckBagHook hook = bag.GetComponent<DuckBagHook>();
                if (hook == null)
                {
                    hook = bag.AddComponent<DuckBagHook>();
                }
                hook.Bind(this, lane.laneIndex);
            }
        }

        /// <summary>
        /// 當某條直條上的屍袋被打破時呼叫，引爆整條直條。
        /// </summary>
        public void NotifyBagBroken(GameObject brokenBag, int laneIndex)
        {
            if (!isRunning) return;

            DuckLane lane = lanes.Find(l => l.laneIndex == laneIndex);
            if (lane == null || lane.isDetonated) return;

            lane.isDetonated = true;
            if (brokenBag != null)
            {
                lane.activeBags.Remove(brokenBag);
            }

            Debug.Log($"<color=yellow>[MX_Duck] 直條 {laneIndex} 的屍袋被打破！炸掉整條直條！</color>");
            StartCoroutine(DetonateLaneRoutine(lane));
        }

        private IEnumerator DetonateLaneRoutine(DuckLane lane)
        {
            for (int i = lane.activeBags.Count - 1; i >= 0; i--)
            {
                GameObject bag = lane.activeBags[i];
                lane.activeBags.RemoveAt(i);
                if (bag == null) continue;

                TriggerBagExplosion(bag);
                Destroy(bag);

                if (chainExplosionDelay > 0f)
                {
                    yield return new WaitForSeconds(chainExplosionDelay);
                }
            }

            OnLaneDetonated?.Invoke(lane.laneIndex);
            CheckAllLanesCleared();
        }

        private IEnumerator SharedFuseRoutine()
        {
            remainingFuse = sharedFuseDuration;
            while (remainingFuse > 0f)
            {
                remainingFuse -= Time.deltaTime;
                yield return null;
            }

            remainingFuse = 0f;
            isRunning = false;
            fuseCoroutine = null;

            Debug.Log("<color=red>[MX_Duck] 共用引信 8 秒時間到！引爆剩餘直條並結束 Shoot the Duck。</color>");
            OnFuseExpired?.Invoke();

            for (int i = 0; i < lanes.Count; i++)
            {
                DuckLane lane = lanes[i];
                if (!lane.isDetonated)
                {
                    lane.isDetonated = true;
                    for (int b = lane.activeBags.Count - 1; b >= 0; b--)
                    {
                        GameObject bag = lane.activeBags[b];
                        lane.activeBags.RemoveAt(b);
                        if (bag != null)
                        {
                            TriggerBagExplosion(bag);
                            Destroy(bag);
                        }
                    }
                }
            }

            OnDuckCompleted?.Invoke();
        }

        private void CheckAllLanesCleared()
        {
            for (int i = 0; i < lanes.Count; i++)
            {
                if (!lanes[i].isDetonated && lanes[i].activeBags.Count > 0)
                {
                    return;
                }
            }

            if (fuseCoroutine != null)
            {
                StopCoroutine(fuseCoroutine);
                fuseCoroutine = null;
            }
            isRunning = false;
            remainingFuse = 0f;
            OnDuckCompleted?.Invoke();
        }

        private void ClearAllLanes()
        {
            for (int i = 0; i < lanes.Count; i++)
            {
                for (int b = lanes[i].activeBags.Count - 1; b >= 0; b--)
                {
                    if (lanes[i].activeBags[b] != null)
                    {
                        Destroy(lanes[i].activeBags[b]);
                    }
                }
                lanes[i].activeBags.Clear();
            }
            lanes.Clear();
        }

        private static void TriggerBagExplosion(GameObject bag)
        {
            string[] names = { "Explode", "Detonate", "TriggerExplosion", "BreakProp" };
            MonoBehaviour[] behaviours = bag.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;

                for (int n = 0; n < names.Length; n++)
                {
                    MethodInfo m = mb.GetType().GetMethod(
                        names[n],
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        null,
                        Type.EmptyTypes,
                        null
                    );
                    if (m != null)
                    {
                        m.Invoke(mb, null);
                        return;
                    }
                }
            }
        }

        private sealed class DuckBagHook : MonoBehaviour
        {
            private MX_Duck owner;
            private int laneIndex;
            private bool notified;

            public void Bind(MX_Duck ownerDuck, int lane)
            {
                owner = ownerDuck;
                laneIndex = lane;
                notified = false;
            }

            private void OnDestroy()
            {
                if (notified || owner == null || !owner.isRunning) return;
                notified = true;
                owner.NotifyBagBroken(gameObject, laneIndex);
            }
        }
    }
}