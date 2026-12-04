using System.Collections;
using UnityEngine;

namespace Tether.Boss
{
    public class OC_Bag : MonoBehaviour, IDamageable
    {
        public enum BagPlacementMode
        {
            Ground,
            HighAir
        }

        public enum ExplosionShape
        {
            RadialRadius2,
            StraightBeam
        }

        [Header("放置與自爆設定")]
        [SerializeField] private BagPlacementMode placementMode = BagPlacementMode.Ground;
        [SerializeField] private float highAirAltitudeOffset = 3.5f;
        [SerializeField] private float fuseDuration = 10.0f;
        [SerializeField] private float preExplosionFlashDelay = 0.5f;
        [SerializeField] private float flashInterval = 0.08f;

        [Header("爆炸型態與傷害")]
        [SerializeField] private ExplosionShape explosionShape = ExplosionShape.RadialRadius2;
        [SerializeField] private float radialRadius = 2.0f;
        [SerializeField] private float radialDamage = 15f;
        [SerializeField] private float beamLength = 8.0f;
        [SerializeField] private float beamWidth = 1.2f;
        [SerializeField] private float beamDamage = 30f;
        [SerializeField] private Vector2 beamDirection = Vector2.right;

        [Header("碰撞與視覺")]
        [SerializeField] private Collider2D blockProjectileCollider; // 擋子彈與勾爪（非觸發或指定 Layer）
        [SerializeField] private SpriteRenderer bagRenderer;
        [SerializeField] private GameObject warningIndicator;
        [SerializeField] private GameObject explosionVfxPrefab;

        private bool isDetonating = false;
        private bool isExploded = false;
        private float lifeTimer = 0f;

        public bool IsAlive => !isExploded;

        private void Awake()
        {
            if (bagRenderer == null)
            {
                bagRenderer = GetComponentInChildren<SpriteRenderer>();
            }
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(false);
            }
        }

        private void Start()
        {
            if (placementMode == BagPlacementMode.HighAir)
            {
                transform.position += new Vector3(0f, Mathf.Max(0f, highAirAltitudeOffset), 0f);
                Rigidbody2D rb = GetComponent<Rigidbody2D>();
                if (rb != null)
                {
                    rb.gravityScale = 0f;
                    rb.linearVelocity = Vector2.zero;
                }
            }
        }

        private void Update()
        {
            if (isExploded || isDetonating) return;

            lifeTimer += Time.deltaTime;
            if (lifeTimer >= fuseDuration)
            {
                StartCoroutine(PreExplosionFlashAndDetonate());
            }
        }

        private IEnumerator PreExplosionFlashAndDetonate()
        {
            isDetonating = true;
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(true);
            }

            float elapsed = 0f;
            bool dimmed = false;
            while (elapsed < preExplosionFlashDelay)
            {
                elapsed += Time.deltaTime;
                if (bagRenderer != null)
                {
                    dimmed = !dimmed;
                    Color c = bagRenderer.color;
                    c.a = dimmed ? 0.25f : 1f;
                    c.r = dimmed ? 1f : 1f;
                    c.g = dimmed ? 0.35f : 1f;
                    c.b = dimmed ? 0.35f : 1f;
                    bagRenderer.color = c;
                }
                yield return new WaitForSeconds(Mathf.Max(0.02f, flashInterval));
            }

            Detonate();
        }

        private void Detonate()
        {
            if (isExploded) return;
            isExploded = true;

            if (explosionVfxPrefab != null)
            {
                GameObject vfx = Instantiate(explosionVfxPrefab, transform.position, Quaternion.identity);
                Destroy(vfx, 2.0f);
            }

            float blastDamage = radialDamage;
            string endReason = "FuseDetonated_Radial";

            if (explosionShape == ExplosionShape.StraightBeam)
            {
                blastDamage = beamDamage;
                endReason = "FuseDetonated_StraightBeam";

                Vector2 dir = beamDirection.sqrMagnitude > 0.0001f ? beamDirection.normalized : Vector2.right;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                Vector2 center = (Vector2)transform.position + dir * (beamLength * 0.5f);
                Collider2D[] hits = Physics2D.OverlapBoxAll(center, new Vector2(beamLength, beamWidth), angle);
                ApplyBlastDamage(hits, beamDamage, dir);
                Debug.Log($"<color=red>[OC_Bag] 直條爆炸完成！傷害 {beamDamage}，長度 {beamLength}，寬度 {beamWidth}</color>");
            }
            else
            {
                Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, radialRadius);
                ApplyBlastDamage(hits, radialDamage, Vector2.zero);
                Debug.Log($"<color=red>[OC_Bag] 半徑 {radialRadius} 爆炸完成！傷害 {radialDamage}</color>");
            }

            DevToolsGMAndCsvLogger.Instance?.LogCorpseBagEnded(
                bagId: gameObject.name,
                endReason: endReason,
                remainingBags: -1,
                damageDealt: blastDamage
            );

            Destroy(gameObject);
        }

        private void ApplyBlastDamage(Collider2D[] hits, float damage, Vector2 fixedDir)
        {
            System.Collections.Generic.HashSet<GameObject> damagedTargets = new System.Collections.Generic.HashSet<GameObject>();
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

                GameObject root = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (damagedTargets.Contains(root)) continue;
                damagedTargets.Add(root);

                Vector2 dir = fixedDir.sqrMagnitude > 0.0001f
                    ? fixedDir
                    : ((Vector2)(root.transform.position - transform.position)).normalized;

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: damage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.25f,
                    sourceType: DamageSourceType.Environment,
                    attacker: gameObject,
                    hitDirection: dir,
                    canBeParried: true,
                    attackId: "OC_BAG_EXPLOSION",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            // 屍袋擋子彈與勾爪，吸收命中但不提前爆掉（除非設計為可引爆，預設擋下）
            Debug.Log($"<color=yellow>[OC_Bag] 擋下來自 {hitInfo.SourceType} 的命中</color>");
        }

        private void OnDrawGizmosSelected()
        {
            if (explosionShape == ExplosionShape.StraightBeam)
            {
                Vector2 dir = beamDirection.sqrMagnitude > 0.0001f ? beamDirection.normalized : Vector2.right;
                Vector2 center = (Vector2)transform.position + dir * (beamLength * 0.5f);
                Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.7f);
                Gizmos.DrawWireCube(center, new Vector3(beamLength, beamWidth, 0.1f));
            }
            else
            {
                Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.7f);
                Gizmos.DrawWireSphere(transform.position, radialRadius);
            }
        }
    }
}