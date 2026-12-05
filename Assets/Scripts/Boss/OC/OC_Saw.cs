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

            float clampedY = transform.position.y;
            if (laneBand == SawLaneBand.LowerLane_0_to_3)
            {
                clampedY = Mathf.Clamp(overrideY ?? clampedY, lowerMinY, lowerMaxY);
            }
            else
            {
                clampedY = Mathf.Clamp(overrideY ?? clampedY, upperMinY, upperMaxY);
            }

            transform.position = new Vector3(transform.position.x, clampedY, transform.position.z);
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

            Debug.Log($"<color=yellow>[OC_Saw] 圓鋸預警 {warningDuration:F1}s（高度帶：{laneBand}，Y={transform.position.y:F2}，速度={moveSpeed}）</color>");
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
            Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, sawCollisionRadius);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
                if (ownerObject != null && (col.gameObject == ownerObject || col.transform.IsChildOf(ownerObject.transform))) continue;

                // 兩把圓鋸相撞消失
                OC_Saw otherSaw = col.GetComponent<OC_Saw>() ?? col.GetComponentInParent<OC_Saw>();
                if (otherSaw != null && otherSaw != this)
                {
                    isDestroyedByCollision = true;
                    otherSaw.isDestroyedByCollision = true;
                    Debug.Log("<color=yellow>[OC_Saw] 兩側圓鋸相撞，雙方消失！</color>");
                    Destroy(otherSaw.gameObject);
                    Destroy(gameObject);
                    return;
                }

                // 碰到小怪直接死亡
                if (TryKillMinionDirectly(col.gameObject))
                {
                    continue;
                }

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject root = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (root.GetComponent<BossController>() != null) continue;
                if (hitCooldownTargets.Contains(root)) continue;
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

        private bool TryKillMinionDirectly(GameObject candidate)
        {
            if (candidate == null) return false;
            if (candidate.GetComponentInParent<PlayerController>() != null) return false;
            if (candidate.GetComponentInParent<BossController>() != null) return false;

            MinionController minion = candidate.GetComponent<MinionController>() ?? candidate.GetComponentInParent<MinionController>();
            if (minion == null) return false;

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