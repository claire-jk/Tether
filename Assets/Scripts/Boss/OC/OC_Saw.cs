using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class OC_Saw : MonoBehaviour, ISawInitializable
    {
        public enum SawLaneBand
        {
            LowerLane_0_to_3,   // 下半場高度 0~3
            UpperLane_2_5_to_10 // 上半場高度 2.5~10
        }

        [Header("高度帶與移動設定")]
        [SerializeField] private SawLaneBand laneBand = SawLaneBand.LowerLane_0_to_3;
        [SerializeField] private float lowerMinY = 0f;
        [SerializeField] private float lowerMaxY = 3f;
        [SerializeField] private float upperMinY = 2.5f;
        [SerializeField] private float upperMaxY = 10f;
        [SerializeField] private float moveSpeed = 10f;
        [SerializeField] private float damage = 20f;
        [SerializeField] private float warningDuration = 0.8f;
        [SerializeField] private float lifeTimeAfterLaunch = 8.0f;
        [SerializeField] private float sawCollisionRadius = 0.7f;
        [SerializeField] private float defaultTargetHeight = 1.6f;

        [Header("圓鋸互碰設定（僅 MX_Duck 兩側相向圓鋸啟用）")]
        [SerializeField] private bool collideWithOtherSaw = false;

        [Header("視覺與預警")]
        [SerializeField] private GameObject warningVisual;
        [SerializeField] private GameObject sawBladeVisual;
        [SerializeField] private float spinSpeed = 720f;

        private Vector2 moveDirection = Vector2.left;
        private GameObject ownerObject;
        private bool isActiveMoving = false;
        private bool isDestroyedByCollision = false;
        private readonly HashSet<GameObject> hitCooldownTargets = new HashSet<GameObject>();

        public float MoveSpeed => moveSpeed;
        public bool CollideWithOtherSaw => collideWithOtherSaw;

        public void SetCollideWithOtherSaw(bool enabled)
        {
            collideWithOtherSaw = enabled;
        }

        public void Initialize(Vector2 direction, SawLaneBand band, GameObject owner)
        {
            ownerObject = owner;
            Initialize(direction, band, (float?)null);
        }

        public void Initialize(Vector2 direction, SawLaneBand band, GameObject owner, float speed)
        {
            ownerObject = owner;
            moveSpeed = Mathf.Max(0f, speed);
            Initialize(direction, band, (float?)null);
        }

        public void Initialize(Vector2 direction, SawLaneBand band, float? overrideY = null)
        {
            moveDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.left;
            laneBand = band;

            GetLaneRangeY(laneBand, out float minY, out float maxY);
            float rawY = overrideY ?? transform.position.y;
            float clampedY = Mathf.Clamp(rawY, minY, maxY);

            transform.position = new Vector3(transform.position.x, clampedY, transform.position.z);
        }

        private void GetLaneRangeY(SawLaneBand band, out float minY, out float maxY)
        {
            if (band == SawLaneBand.UpperLane_2_5_to_10)
            {
                minY = Mathf.Min(upperMinY, upperMaxY);
                maxY = Mathf.Max(upperMinY, upperMaxY);
            }
            else
            {
                minY = Mathf.Min(lowerMinY, lowerMaxY);
                maxY = Mathf.Max(lowerMinY, lowerMaxY);
            }
        }

        private void Start()
        {
            Initialize(moveDirection, laneBand, transform.position.y);
            StartCoroutine(WarningAndMoveRoutine());
        }

        private IEnumerator WarningAndMoveRoutine()
        {
            isActiveMoving = false;
            if (warningVisual != null) warningVisual.SetActive(true);
            if (sawBladeVisual != null) sawBladeVisual.SetActive(true);

            GetLaneRangeY(laneBand, out float minY, out float maxY);
            Debug.Log($"<color=yellow>[OC_Saw] 圓鋸預警 {warningDuration:F1}s（高度帶：{laneBand} [{minY:F2}~{maxY:F2}]，Y={transform.position.y:F2}，速度={moveSpeed}，互碰={collideWithOtherSaw}）</color>");
            yield return new WaitForSeconds(Mathf.Max(0f, warningDuration));

            if (warningVisual != null) warningVisual.SetActive(false);
            isActiveMoving = true;
            Debug.Log($"<color=red>[OC_Saw] 圓鋸啟動移動！速度 {moveSpeed} unit/s，傷害 {damage}</color>");

            yield return new WaitForSeconds(Mathf.Max(0.1f, lifeTimeAfterLaunch));
            Destroy(gameObject);
        }

        private void Update()
        {
            if (isDestroyedByCollision) return;

            if (sawBladeVisual != null)
            {
                sawBladeVisual.transform.Rotate(0f, 0f, -spinSpeed * Mathf.Sign(moveDirection.x != 0f ? moveDirection.x : 1f) * Time.deltaTime);
            }

            if (!isActiveMoving) return;

            transform.position += (Vector3)(moveDirection * moveSpeed * Time.deltaTime);
            EvaluateContacts();
        }

        private void EvaluateContacts()
        {
            GetLaneRangeY(laneBand, out float laneMinY, out float laneMaxY);
            float boxWidth = Mathf.Max(0.2f, sawCollisionRadius * 2f);
            float boxHeight = Mathf.Max(0.1f, laneMaxY - laneMinY);
            float boxCenterY = (laneMinY + laneMaxY) * 0.5f;
            Vector2 boxCenter = new Vector2(transform.position.x, boxCenterY);
            Vector2 boxSize = new Vector2(boxWidth, boxHeight);

            Collider2D[] hits = Physics2D.OverlapBoxAll(boxCenter, boxSize, 0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
                if (ownerObject != null && (col.gameObject == ownerObject || col.transform.IsChildOf(ownerObject.transform))) continue;

                // 僅當雙方皆啟用 collideWithOtherSaw 且都在高度區間內時互碰消失
                OC_Saw otherSaw = col.GetComponent<OC_Saw>() ?? col.GetComponentInParent<OC_Saw>();
                if (otherSaw != null && otherSaw != this)
                {
                    if (collideWithOtherSaw && otherSaw.collideWithOtherSaw)
                    {
                        isDestroyedByCollision = true;
                        otherSaw.isDestroyedByCollision = true;
                        Debug.Log("<color=yellow>[OC_Saw] 兩側圓鋸相撞，雙方消失！</color>");
                        Destroy(otherSaw.gameObject);
                        Destroy(gameObject);
                        return;
                    }
                    continue;
                }

                // 碰到小怪直接死亡（需落在高度區間內）
                if (TryKillMinionDirectly(col.gameObject, laneMinY, laneMaxY))
                {
                    continue;
                }

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject root = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (root.GetComponent<BossController>() != null) continue;
                if (hitCooldownTargets.Contains(root)) continue;

                // 以目標腳底與頭頂高度判斷是否與高度區間重疊
                if (!IsVerticalRangeOverlapping(root, col, laneMinY, laneMaxY))
                {
                    continue;
                }

                hitCooldownTargets.Add(root);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: damage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.25f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: ownerObject != null ? ownerObject : gameObject,
                    hitDirection: moveDirection,
                    canBeParried: true,
                    attackId: "OC_SAW_BLADE",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }
        }

        private bool IsVerticalRangeOverlapping(GameObject root, Collider2D hitCollider, float laneMinY, float laneMaxY)
        {
            GetTargetFeetAndHeadY(root, hitCollider, out float feetY, out float headY);
            return headY >= laneMinY && feetY <= laneMaxY;
        }

        private void GetTargetFeetAndHeadY(GameObject root, Collider2D hitCollider, out float feetY, out float headY)
        {
            Collider2D targetCol = hitCollider;
            if (targetCol == null && root != null)
            {
                targetCol = root.GetComponent<Collider2D>() ?? root.GetComponentInChildren<Collider2D>();
            }

            if (targetCol != null)
            {
                Bounds b = targetCol.bounds;
                feetY = b.min.y;
                headY = b.max.y;
                return;
            }

            float baseY = root != null ? root.transform.position.y : transform.position.y;
            feetY = baseY;
            headY = baseY + Mathf.Max(0.2f, defaultTargetHeight);
        }

        private bool TryKillMinionDirectly(GameObject candidate, float laneMinY, float laneMaxY)
        {
            if (candidate == null) return false;
            if (candidate.GetComponentInParent<PlayerController>() != null) return false;
            if (candidate.GetComponentInParent<BossController>() != null) return false;

            MinionController minion = candidate.GetComponent<MinionController>() ?? candidate.GetComponentInParent<MinionController>();
            if (minion == null) return false;

            Collider2D col = candidate.GetComponent<Collider2D>() ?? minion.GetComponent<Collider2D>() ?? minion.GetComponentInChildren<Collider2D>();
            if (!IsVerticalRangeOverlapping(minion.gameObject, col, laneMinY, laneMaxY))
            {
                return false;
            }

            IDamageable dmg = minion.GetComponent<IDamageable>() ?? minion.GetComponentInChildren<IDamageable>();
            if (dmg != null && dmg.IsAlive)
            {
                CombatHitInfo fatalHit = new CombatHitInfo(
                    damage: 999999f,
                    poiseDamage: 0f,
                    hitStunDuration: 0f,
                    sourceType: DamageSourceType.Environment,
                    attacker: ownerObject != null ? ownerObject : gameObject,
                    hitDirection: moveDirection,
                    canBeParried: false,
                    attackId: "OC_SAW_MINION_KILL",
                    hitPosition: minion.transform.position
                );
                CombatHitUtility.SendHit(minion.gameObject, fatalHit);
                Debug.Log($"<color=red>[OC_Saw] 圓鋸碰到小怪 {minion.name}，造成致命傷害直接死亡！</color>");
                return true;
            }

            Destroy(minion.gameObject);
            Debug.Log($"<color=red>[OC_Saw] 圓鋸碰到小怪 {minion.name}，直接銷毀！</color>");
            return true;
        }
    }
}