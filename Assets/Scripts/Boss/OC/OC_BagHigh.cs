using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class OC_BagHigh : MonoBehaviour, IDamageable, IExplodable, IDestructible
    {
        // B1.10：高空屍袋只能被普攻彈、炸藥彈破壞
        private const DestructionSourceFlags AllowedBreakSources =
            DestructionSourceFlags.NormalBullet | DestructionSourceFlags.ExplosiveBullet;

        [Header("場地寬度統一設定（B1.1 寬 17.8）")]
        [SerializeField] private BossController bossController;
        [SerializeField] private bool useArenaWidth = true;
        [SerializeField] private float arenaCenterX = 0f;
        [SerializeField] private float arenaEdgeInset = 0f;

        [Header("高空放置與引信設定")]
        [SerializeField] private float highAirAltitudeOffset = 3.5f;
        [SerializeField] private float fuseDuration = 8.0f;
        [SerializeField] private float preExplosionFlashDelay = 0.5f;
        [SerializeField] private float flashInterval = 0.08f;
        [SerializeField] private bool disableSelfFuse = false;

        [Header("降下設定（降下 1 秒、不傷害）")]
        [SerializeField] private float dropDuration = 1.0f;
        [SerializeField] private float dropStartHeightOffset = 2.5f;

        [Header("所在直條爆炸設定（寬 = 場地寬 ÷ 3，全高）")]
        [SerializeField] private float arenaWidth = 17.8f;
        [SerializeField] private float arenaHeight = 10.0f;
        [SerializeField] private float laneCenterY = 4.0f;
        [SerializeField] private float laneDamage = 30f;

        [Header("碰撞與視覺")]
        [SerializeField] private Collider2D blockProjectileCollider;
        [SerializeField] private SpriteRenderer bagRenderer;
        [SerializeField] private Sprite hangChainSprite;
        [SerializeField] private GameObject warningIndicator;
        [SerializeField] private GameObject explosionVfxPrefab;

        private bool isDetonating = false;
        private bool isExploded = false;
        private bool isDescending = false;
        private float lifeTimer = 0f;
        private Coroutine preExplosionCoroutine;
        private Coroutine dropCoroutine;
        private bool externallyControlled = false;
        private bool brokenReported = false;

        public bool IsAlive => !isExploded;
        public bool IsDescending => isDescending;
        public float LaneWidth => Mathf.Max(0.5f, GetEffectiveArenaWidth() / 3f);

        /// <summary>被破壞時發出（外部控制模式下由擁有者負責閃爍與直條爆炸）。</summary>
        public event System.Action<OC_BagHigh> Broken;

        public void SetDisableSelfFuse(bool disabled)
        {
            disableSelfFuse = disabled;
        }

        /// <summary>
        /// 交由混合機制（MX_Duck／MX_Duck2）控制：關閉自身引信，被打破時只發出 Broken，
        /// 不自行閃爍與爆炸，避免與共用引信重複結算。
        /// </summary>
        public void SetExternalControl(bool external)
        {
            externallyControlled = external;
            if (external) disableSelfFuse = true;
        }

        public bool TryBreak(DestructionSourceFlags source, GameObject instigator = null, Vector2 hitPoint = default)
        {
            if (isExploded || isDetonating || brokenReported) return false;
            if (isDescending) return false;
            if ((AllowedBreakSources & source) == 0) return false;

            Debug.Log($"<color=cyan>[OC_BagHigh] 高空屍袋被來源（{source}）打破</color>");

            brokenReported = true;
            Broken?.Invoke(this);
            if (!externallyControlled)
            {
                preExplosionCoroutine = StartCoroutine(PreExplosionFlashAndDetonate());
            }
            return true;
        }

        public void ConfigureArenaBounds(float width, float height, float centerY)
        {
            arenaWidth = Mathf.Max(1.0f, width);
            arenaHeight = Mathf.Max(1.0f, height);
            laneCenterY = centerY;
        }

        public void Explode()
        {
            DetonateLane();
        }

        private float GetEffectiveArenaWidth()
        {
            if (!useArenaWidth)
            {
                return Mathf.Max(1.0f, arenaWidth);
            }

            return Mathf.Max(1.0f, arenaWidth - arenaEdgeInset * 2f);
        }

        private float GetEffectiveArenaCenterX()
        {
            return arenaCenterX;
        }

        private void OnEnable() => Tether.Core.EnemyBodyPassThrough.RequestRescan();

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = FindAnyObjectByType<BossController>();
            }
            if (bagRenderer == null)
            {
                bagRenderer = GetComponentInChildren<SpriteRenderer>();
            }
            BagHangChain.Attach(bagRenderer, hangChainSprite);
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(false);
            }
        }

        private void Start()
        {
            if (isDescending) return;

            transform.position += new Vector3(0f, Mathf.Max(0f, highAirAltitudeOffset), 0f);
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.gravityScale = 0f;
                rb.linearVelocity = Vector2.zero;
            }
        }

        public void BeginDropSequence(Vector3 targetLandingPos, float durationSec = 1.0f)
        {
            if (isExploded) return;

            if (dropCoroutine != null)
            {
                StopCoroutine(dropCoroutine);
                dropCoroutine = null;
            }

            dropDuration = Mathf.Max(0.05f, durationSec);
            dropCoroutine = StartCoroutine(DropRoutine(targetLandingPos));
        }

        private IEnumerator DropRoutine(Vector3 targetLandingPos)
        {
            isDescending = true;
            lifeTimer = 0f;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Drop, targetLandingPos);

            Vector3 startPos = targetLandingPos + Vector3.up * Mathf.Max(0f, dropStartHeightOffset);
            transform.position = startPos;

            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            float prevGravity = 0f;
            RigidbodyType2D prevBodyType = RigidbodyType2D.Kinematic;
            if (rb != null)
            {
                prevGravity = rb.gravityScale;
                prevBodyType = rb.bodyType;
                rb.linearVelocity = Vector2.zero;
                rb.gravityScale = 0f;
                rb.bodyType = RigidbodyType2D.Kinematic;
            }

            float elapsed = 0f;
            while (elapsed < dropDuration)
            {
                if (isExploded) yield break;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / dropDuration);
                transform.position = Vector3.Lerp(startPos, targetLandingPos, t);
                yield return null;
            }

            transform.position = targetLandingPos;

            if (rb != null)
            {
                rb.bodyType = prevBodyType;
                rb.gravityScale = prevGravity;
                rb.linearVelocity = Vector2.zero;
            }

            isDescending = false;
            dropCoroutine = null;
        }

        public void ForceClearWithoutExplosion()
        {
            isExploded = true;
            isDetonating = false;
            isDescending = false;

            if (dropCoroutine != null)
            {
                StopCoroutine(dropCoroutine);
                dropCoroutine = null;
            }
            if (preExplosionCoroutine != null)
            {
                StopCoroutine(preExplosionCoroutine);
                preExplosionCoroutine = null;
            }
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(false);
            }
        }

        private void Update()
        {
            if (isExploded || isDetonating || disableSelfFuse || isDescending) return;

            lifeTimer += Time.deltaTime;
            if (lifeTimer >= fuseDuration)
            {
                preExplosionCoroutine = StartCoroutine(PreExplosionFlashAndDetonate());
            }
        }

        private IEnumerator PreExplosionFlashAndDetonate()
        {
            isDetonating = true;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Alert, transform.position);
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

            preExplosionCoroutine = null;
            DetonateLane();
        }

        private void DetonateLane()
        {
            if (isExploded) return;
            isExploded = true;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Burst, transform.position);

            if (explosionVfxPrefab != null)
            {
                GameObject vfx = Instantiate(explosionVfxPrefab, transform.position, Quaternion.identity);
                Destroy(vfx, 2.0f);
            }

            Tether.Core.CameraShakeAndTilt.Shake(0.32f, 0.35f);

            float laneWidth = LaneWidth;
            Vector2 center = new Vector2(transform.position.x, laneCenterY);
            Vector2 size = new Vector2(laneWidth, arenaHeight);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, size, 0f);

            HashSet<GameObject> hitRoots = new HashSet<GameObject>();
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

                MinionController minion = col.GetComponent<MinionController>() ?? col.GetComponentInParent<MinionController>();
                if (minion != null && !hitRoots.Contains(minion.gameObject))
                {
                    hitRoots.Add(minion.gameObject);
                    IDamageable minionDmg = minion.GetComponent<IDamageable>() ?? minion.GetComponentInChildren<IDamageable>();
                    if (minionDmg != null && minionDmg.IsAlive)
                    {
                        CombatHitInfo fatalHit = new CombatHitInfo(
                            damage: 999999f,
                            poiseDamage: 0f,
                            hitStunDuration: 0f,
                            sourceType: DamageSourceType.Environment,
                            attacker: gameObject,
                            hitDirection: Vector2.down,
                            canBeParried: false,
                            attackId: "OC_BAG_HIGH_LANE_MINION_KILL",
                            hitPosition: minion.transform.position
                        );
                        CombatHitUtility.SendHit(minion.gameObject, fatalHit);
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
                if (hitRoots.Contains(root)) continue;
                hitRoots.Add(root);

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: laneDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.25f,
                    sourceType: DamageSourceType.Environment,
                    attacker: gameObject,
                    hitDirection: Vector2.down,
                    canBeParried: true,
                    attackId: "OC_BAG_HIGH_LANE_EXPLOSION",
                    hitPosition: root.transform.position
                );
                CombatHitUtility.SendHit(root, hitInfo);
            }

            Debug.Log($"<color=red>[OC_BagHigh] 所在直條全高爆炸完成！寬度 {laneWidth:F2}（場地寬 {GetEffectiveArenaWidth():F2} ÷ 3），高度 {arenaHeight:F1}，傷害 {laneDamage}</color>");

            DevToolsGMAndCsvLogger.Instance?.LogCorpseBagEnded(
                bagId: gameObject.name,
                endReason: "HighBag_LaneExplosion",
                remainingBags: -1,
                damageDealt: laneDamage
            );

            Destroy(gameObject);
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isDescending) return;

            string attackIdUpper = (hitInfo.AttackId ?? string.Empty).ToUpperInvariant();
            bool isProjectile = attackIdUpper.Contains("PROJECTILE") ||
                                attackIdUpper.Contains("BULLET") ||
                                attackIdUpper.Contains("SHOT");

            if (isProjectile || hitInfo.SourceType == DamageSourceType.PlayerBullet)
            {
                DestructionSourceFlags source = attackIdUpper.Contains("EXPLOSIVE")
                    ? DestructionSourceFlags.ExplosiveBullet
                    : DestructionSourceFlags.NormalBullet;
                TryBreak(source, hitInfo.Attacker, hitInfo.HitPosition);
                return;
            }

            Debug.Log($"<color=gray>[OC_BagHigh] 忽略非子彈來源 {hitInfo.SourceType}（{hitInfo.AttackId}）</color>");
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.6f);
            Gizmos.DrawWireCube(new Vector3(transform.position.x, laneCenterY, 0f), new Vector3(LaneWidth, arenaHeight, 0.1f));
        }
    }
}