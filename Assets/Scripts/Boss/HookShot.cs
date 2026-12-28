using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class HookShot : MonoBehaviour
    {
        private float speed = 20f;
        private float width = 0.5f;
        private float maxRange = 20f;
        private LayerMask obstacleLayerMask = ~0;

        private Vector2 startPos;
        private Vector2 direction = Vector2.right;
        private GameObject ownerObject;
        private Action<GameObject, Vector2> onHitTarget;
        private Action onMissOrBlocked;

        private float traveledDistance;
        private bool finished;
        private readonly HashSet<GameObject> ignoredObjects = new HashSet<GameObject>();

        public void Launch(
            GameObject owner,
            Vector2 launchOrigin,
            Vector2 launchDir,
            float moveSpeed,
            float hookWidth,
            float range,
            LayerMask blockMask,
            Action<GameObject, Vector2> hitCallback,
            Action missCallback)
        {
            ownerObject = owner;
            transform.position = launchOrigin;
            startPos = launchOrigin;
            direction = launchDir.sqrMagnitude > 0.0001f ? launchDir.normalized : Vector2.right;
            speed = Mathf.Max(0.1f, moveSpeed);
            width = Mathf.Max(0.05f, hookWidth);
            maxRange = Mathf.Max(0.1f, range);
            obstacleLayerMask = blockMask;
            onHitTarget = hitCallback;
            onMissOrBlocked = missCallback;

            traveledDistance = 0f;
            finished = false;
            ignoredObjects.Clear();

            if (ownerObject != null)
            {
                ignoredObjects.Add(ownerObject);
            }

            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
            gameObject.SetActive(true);
        }

        private void FixedUpdate()
        {
            if (finished) return;

            float remainingRange = maxRange - traveledDistance;
            if (remainingRange <= 0.0001f)
            {
                FinishAsMiss("MaxRangeReached");
                return;
            }

            float step = Mathf.Min(speed * Time.fixedDeltaTime, remainingRange);
            Vector2 currentPos = transform.position;
            Vector2 boxSize = new Vector2(width, width);
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

            RaycastHit2D[] hits = Physics2D.BoxCastAll(currentPos, boxSize, angle, direction, step, obstacleLayerMask);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null) continue;
                if (IsIgnoredCollider(col)) continue;

                // 小怪不阻擋也不會被勾中，直接略過
                if (col.GetComponentInParent<MinionController>() != null)
                {
                    continue;
                }

                // 諾拉不擋勾爪也不會被勾中：放出時她是 AI 夥伴；收回時由主角身上的受擊框代表
                if (col.GetComponentInParent<PartnerController>() != null)
                {
                    continue;
                }

                // 1. 優先檢查地形／地面屍袋／障礙物
                if (IsTerrainCorpseOrObstacle(col))
                {
                    float stopDist = Mathf.Max(0f, hits[i].distance);
                    transform.position = currentPos + direction * stopDist;
                    traveledDistance += stopDist;
                    string blockerDesc = DescribeBlocker(col);
                    FinishAsMiss($"BlockedBy:{blockerDesc}");
                    return;
                }

                // 2. 只檢查可被勾中的操控角色（排除小怪與攻擊模式諾拉）
                if (BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out _))
                {
                    if (IsNoraInAttackMode(targetRoot))
                    {
                        DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                            phaseOrAction: "HookShot_BlockedByNoraAttackMode",
                            targetName: targetRoot.name,
                            hit: false,
                            detail: $"Source=HookShot,Reason=NoraInAttackMode,Dist={Mathf.Max(0f, hits[i].distance):F2}"
                        );
                        continue;
                    }

                    float hitDist = Mathf.Max(0f, hits[i].distance);
                    Vector2 hitPoint = hits[i].point.sqrMagnitude > 0.0001f
                        ? hits[i].point
                        : (currentPos + direction * hitDist);

                    transform.position = currentPos + direction * hitDist;
                    traveledDistance += hitDist;
                    finished = true;

                    DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                        phaseOrAction: "HookShot_Hit",
                        targetName: targetRoot.name,
                        hit: true,
                        detail: $"Source=HookShot,Dist={traveledDistance:F2},HitPos=({hitPoint.x:F2},{hitPoint.y:F2})"
                    );

                    onHitTarget?.Invoke(targetRoot, hitPoint);
                    Destroy(gameObject);
                    return;
                }
            }

            transform.position = currentPos + direction * step;
            traveledDistance += step;

            if (traveledDistance >= maxRange - 0.0001f || Vector2.Distance(startPos, transform.position) >= maxRange)
            {
                FinishAsMiss("MaxRangeReached");
            }
        }

        private static string DescribeBlocker(Collider2D col)
        {
            if (col == null) return "UnknownCollider";

            OC_Bag bag = col.GetComponent<OC_Bag>() ?? col.GetComponentInParent<OC_Bag>();
            if (bag != null && bag.IsAlive)
            {
                return $"CorpseBag:{bag.name}";
            }

            DestructibleProp prop = col.GetComponent<DestructibleProp>() ?? col.GetComponentInParent<DestructibleProp>();
            if (prop != null)
            {
                return $"DestructibleProp:{prop.name}";
            }

            return $"{col.gameObject.name}(Tag={col.gameObject.tag},Layer={LayerMask.LayerToName(col.gameObject.layer)})";
        }

        private bool IsIgnoredCollider(Collider2D col)
        {
            // 角色站地用的碰撞框不算身體，勾爪只認受擊框
            if (col.gameObject.layer == Tether.Visual.CharacterHurtbox.IgnoreRaycastLayer)
            {
                return true;
            }
            if (ownerObject != null && (col.gameObject == ownerObject || col.transform.IsChildOf(ownerObject.transform)))
            {
                return true;
            }
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform))
            {
                return true;
            }
            if (ignoredObjects.Contains(col.gameObject))
            {
                return true;
            }
            return false;
        }

        private static bool IsTerrainCorpseOrObstacle(Collider2D col)
        {
            if (col == null) return false;
            if (col.GetComponentInParent<MinionController>() != null) return false;

            OC_Bag bag = col.GetComponent<OC_Bag>() ?? col.GetComponentInParent<OC_Bag>();
            if (bag != null && bag.IsAlive)
            {
                return true;
            }

            string goName = col.gameObject.name.ToLowerInvariant();
            string tagName = string.Empty;
            try
            {
                tagName = col.gameObject.tag.ToLowerInvariant();
            }
            catch
            {
                tagName = string.Empty;
            }

            if (goName.Contains("corpse") || goName.Contains("bodybag") || goName.Contains("屍袋") ||
                tagName.Contains("corpse") || tagName.Contains("屍袋"))
            {
                return true;
            }

            if (col.GetComponent<DestructibleProp>() != null || col.GetComponentInParent<DestructibleProp>() != null)
            {
                return true;
            }

            if (goName.Contains("wall") || goName.Contains("terrain") || goName.Contains("ground") ||
                goName.Contains("obstacle") || goName.Contains("barrier") ||
                tagName.Contains("wall") || tagName.Contains("terrain") || tagName.Contains("ground") || tagName.Contains("obstacle"))
            {
                return !col.isTrigger;
            }

            bool isControllable = col.GetComponentInParent<PlayerController>() != null || col.GetComponentInParent<PartnerController>() != null;
            if (!col.isTrigger && !isControllable && tagName != "player" && tagName != "partner")
            {
                return true;
            }

            return false;
        }

        public static bool IsNoraInAttackMode(GameObject target)
        {
            if (target == null) return false;

            SwitchManager switchMgr = target.GetComponent<SwitchManager>()
                ?? target.GetComponentInParent<SwitchManager>()
                ?? UnityEngine.Object.FindAnyObjectByType<SwitchManager>();

            if (switchMgr != null && switchMgr.currentState == GameControlState.Recalled)
            {
                PlayerController pc = target.GetComponent<PlayerController>()
                    ?? target.GetComponentInParent<PlayerController>()
                    ?? UnityEngine.Object.FindAnyObjectByType<PlayerController>();

                if (pc != null && pc.IsInAttackMode)
                {
                    return true;
                }
            }

            return false;
        }

        private void FinishAsMiss(string reason)
        {
            if (finished) return;
            finished = true;

            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "HookShot_MissOrBlocked",
                targetName: string.Empty,
                hit: false,
                detail: $"Source=HookShot,Reason={reason},Traveled={traveledDistance:F2}/{maxRange:F2}"
            );

            onMissOrBlocked?.Invoke();
            Destroy(gameObject);
        }
    }
}