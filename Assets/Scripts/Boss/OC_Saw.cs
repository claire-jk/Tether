using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Tether.Boss
{
    public class OC_Saw : MonoBehaviour
    {
        public enum SawLaneBand
        {
            LowerLane_0_to_3,  // 下半場高度 0~3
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

        [Header("視覺與預警")]
        [SerializeField] private GameObject warningVisual;
        [SerializeField] private GameObject sawBladeVisual;
        [SerializeField] private float spinSpeed = 720f;

        private Vector2 moveDirection = Vector2.left;
        private bool isActiveMoving = false;
        private readonly HashSet<GameObject> hitCooldownTargets = new HashSet<GameObject>();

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

            Debug.Log($"<color=yellow>[OC_Saw] 圓鋸預警 {warningDuration:F1}s（高度帶：{laneBand}，Y={transform.position.y:F2}）</color>");
            yield return new WaitForSeconds(Mathf.Max(0f, warningDuration));

            if (warningVisual != null) warningVisual.SetActive(false);
            isActiveMoving = true;
            Debug.Log($"<color=red>[OC_Saw] 圓鋸啟動移動！速度 {moveSpeed} unit/s，傷害 {damage}</color>");

            yield return new WaitForSeconds(Mathf.Max(0.1f, lifeTimeAfterLaunch));
            Destroy(gameObject);
        }

        private void Update()
        {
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
            Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, 0.7f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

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
                    attacker: gameObject,
                    hitDirection: moveDirection,
                    canBeParried: true,
                    attackId: "OC_SAW_BLADE",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }
        }

        private static bool TryKillMinionDirectly(GameObject candidate)
        {
            if (candidate == null) return false;
            if (candidate.GetComponentInParent<PlayerController>() != null) return false;
            if (candidate.GetComponentInParent<BossController>() != null) return false;

            string lower = candidate.name.ToLowerInvariant();
            string tag = string.Empty;
            try { tag = candidate.tag.ToLowerInvariant(); } catch { tag = string.Empty; }

            bool looksLikeMinion = lower.Contains("minion") || lower.Contains("mob") ||
                                   lower.Contains("enemy") || lower.Contains("小怪") ||
                                   tag.Contains("minion") || tag.Contains("mob");
            if (!looksLikeMinion) return false;

            MonoBehaviour[] behaviours = candidate.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;
                MethodInfo dieMethod = mb.GetType().GetMethod("Die", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, System.Type.EmptyTypes, null)
                    ?? mb.GetType().GetMethod("Kill", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, System.Type.EmptyTypes, null);
                if (dieMethod != null)
                {
                    dieMethod.Invoke(mb, null);
                    Debug.Log($"<color=red>[OC_Saw] 圓鋸碰到小怪 {candidate.name}，直接死亡！</color>");
                    return true;
                }
            }

            IDamageable dmg = candidate.GetComponent<IDamageable>() ?? candidate.GetComponentInParent<IDamageable>();
            if (dmg != null)
            {
                CombatHitInfo fatalHit = new CombatHitInfo(
                    damage: 999999f,
                    sourceType: DamageSourceType.Environment,
                    hitPosition: candidate.transform.position
                );
                CombatHitUtility.SendHit(candidate, fatalHit);
                Debug.Log($"<color=red>[OC_Saw] 圓鋸碰到小怪 {candidate.name}，造成致命傷害直接死亡！</color>");
                return true;
            }

            Destroy(candidate);
            Debug.Log($"<color=red>[OC_Saw] 圓鋸碰到小怪 {candidate.name}，直接銷毀！</color>");
            return true;
        }
    }
}