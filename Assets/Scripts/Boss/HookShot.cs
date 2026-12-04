using System;
using System.Collections.Generic;
using System.Reflection;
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

                // 1. 優先檢查地形／屍袋／障礙物
                if (IsTerrainCorpseOrObstacle(col))
                {
                    float stopDist = Mathf.Max(0f, hits[i].distance);
                    transform.position = currentPos + direction * stopDist;
                    traveledDistance += stopDist;
                    FinishAsMiss($"HitObstacle:{col.gameObject.name}");
                    return;
                }

                // 2. 檢查可受擊目標
                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable != null)
                {
                    GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                    if (IsNoraInAttackMode(targetRoot))
                    {
                        // 攻擊模式的諾拉不會被勾中
                        continue;
                    }

                    float hitDist = Mathf.Max(0f, hits[i].distance);
                    Vector2 hitPoint = hits[i].point.sqrMagnitude > 0.0001f
                        ? hits[i].point
                        : (currentPos + direction * hitDist);

                    transform.position = currentPos + direction * hitDist;
                    traveledDistance += hitDist;
                    finished = true;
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

        private bool IsIgnoredCollider(Collider2D col)
        {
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

            // 一般非觸發碰撞體若不是可受擊戰鬥單位（且非玩家/夥伴），視為地形或障礙物
            bool isDamageable = col.GetComponent<IDamageable>() != null || col.GetComponentInParent<IDamageable>() != null;
            if (!col.isTrigger && !isDamageable && tagName != "player" && tagName != "partner")
            {
                return true;
            }

            return false;
        }

        public static bool IsNoraInAttackMode(GameObject target)
        {
            if (target == null) return false;

            string lowerName = target.name.ToLowerInvariant();
            bool looksLikeNora = lowerName.Contains("nora") || target.name.Contains("諾拉");
            if (!looksLikeNora) return false;

            MonoBehaviour[] behaviours = target.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;

                Type t = mb.GetType();
                PropertyInfo prop = t.GetProperty("IsInAttackMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? t.GetProperty("IsAttacking", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? t.GetProperty("AttackMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop != null && prop.PropertyType == typeof(bool))
                {
                    if ((bool)prop.GetValue(mb)) return true;
                }

                FieldInfo field = t.GetField("isInAttackMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? t.GetField("isAttacking", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? t.GetField("attackMode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(bool))
                {
                    if ((bool)field.GetValue(mb)) return true;
                }

                string stateText = mb.ToString().ToLowerInvariant();
                if (stateText.Contains("attack"))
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
            onMissOrBlocked?.Invoke();
            Destroy(gameObject);
        }
    }
}