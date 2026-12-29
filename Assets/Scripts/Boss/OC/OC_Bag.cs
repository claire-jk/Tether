using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class OC_Bag : MonoBehaviour, IDamageable, IExplodable, IDestructible
    {
        public enum ExplosionShape
        {
            RadialRadius2,
            StraightBeam
        }

        [Header("自爆與引信設定")]
        [SerializeField] private float fuseDuration = 10.0f;
        [SerializeField] private float breakFlashDelay = 0.5f;
        [SerializeField] private float preExplosionFlashDelay = 0.5f;
        [SerializeField] private float flashInterval = 0.08f;
        [SerializeField] private bool disableSelfFuse = false;

        [Header("降下設定（屍袋降下 1 秒、不傷害）")]
        [SerializeField] private float dropDuration = 1.0f;
        [SerializeField] private float dropStartHeightOffset = 2.5f;
        [SerializeField] private bool damageDuringDrop = false;

        // 2026/12/12 決策：地面屍袋與高空屍袋是同一個物件，只能被子彈（普攻彈、炸藥彈）打破；爆炸一律為圓形，只差半徑。
        [Header("屍袋可破壞來源（只有普攻彈／炸藥彈）")]
        [SerializeField]
        private DestructionSourceFlags allowedBreakSources =
            DestructionSourceFlags.NormalBullet |
            DestructionSourceFlags.ExplosiveBullet;

        [SerializeField] private bool blockNonDestructiveContact = true;

        [SerializeField]
        private string[] breakableAttackKeywords =
        {
            "DASH",
            "CHARGE",
            "DOUBLE_JUMP",
            "UP_SLASH",
            "UPPER",
            "PLUNGE",
            "DOWN_SLASH",
            "SLAM",
            "EXPLOSIVE"
        };

        [Header("爆炸型態與傷害")]
        [SerializeField] private ExplosionShape explosionShape = ExplosionShape.RadialRadius2;
        [SerializeField] private float radialRadius = 2.0f;
        [SerializeField] private float radialDamage = 15f;
        [SerializeField] private float beamLength = 8.0f;
        [SerializeField] private float beamWidth = 1.2f;
        [SerializeField] private float beamDamage = 30f;
        [SerializeField] private Vector2 beamDirection = Vector2.right;

        [Header("碰撞與視覺（阻擋子彈與勾爪）")]
        [SerializeField] private Collider2D blockProjectileCollider;
        [SerializeField] private SpriteRenderer bagRenderer;
        [SerializeField] private Sprite hangChainSprite;
        [SerializeField] private GameObject warningIndicator;
        [SerializeField] private GameObject explosionVfxPrefab;

        private bool isDetonating = false;
        private const float SwellWarningSec = 1.5f;   // 引信剩多久時開始鼓脹
        private bool swellStarted = false;
        private bool isExploded = false;
        private bool isDescending = false;
        private float lifeTimer = 0f;
        private float activeFlashDelay = 0.5f;
        private Coroutine preExplosionCoroutine;
        private Coroutine dropCoroutine;

        public bool IsAlive => !isExploded;
        public bool IsDescending => isDescending;
        public bool IsBroken => isExploded || isDetonating;
        public DestructionSourceFlags AllowedSources => allowedBreakSources;
        public bool BlockNonDestructiveContact => blockNonDestructiveContact;

        private bool externallyControlled = false;

        /// <summary>被子彈打破時發出（外部控制模式下由擁有者負責閃爍與爆炸）。</summary>
        public event Action<OC_Bag> Broken;

        public void SetDisableSelfFuse(bool disabled)
        {
            disableSelfFuse = disabled;
        }

        /// <summary>
        /// 交由混合機制（Shoot the Duck）控制：關閉自身引信；被打破時只發出 Broken，
        /// 不自行閃爍與爆炸，避免與共用引信重複結算。
        /// </summary>
        public void SetExternalControl(bool external)
        {
            externallyControlled = external;
            if (external) disableSelfFuse = true;
        }

        public float ExplosionRadius => radialRadius;

        public void Explode()
        {
            Detonate();
        }

        public void TriggerDelayedExplosion(float delaySec = 0.5f, string reason = "DelayedExplosion")
        {
            if (isExploded || isDetonating) return;
            StartFlashThenDetonate(Mathf.Max(0.05f, delaySec), reason);
        }

        private void OnEnable() => Tether.Core.EnemyBodyPassThrough.RequestRescan();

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
            BagHangChain.Attach(bagRenderer, hangChainSprite);
            EnsureBlockingColliderEnabled();
        }

        private void EnsureBlockingColliderEnabled()
        {
            if (blockProjectileCollider == null)
            {
                blockProjectileCollider = GetComponent<Collider2D>();
            }
            if (blockProjectileCollider != null)
            {
                blockProjectileCollider.enabled = true;
                if (blockNonDestructiveContact)
                {
                    blockProjectileCollider.isTrigger = false;
                }
            }
        }

        public bool TryBreak(DestructionSourceFlags source, GameObject instigator = null, Vector2 hitPoint = default)
        {
            if (isExploded || isDetonating) return false;
            if (isDescending)
            {
                Debug.Log("<color=yellow>[OC_Bag] 屍袋降下中，暫不接受破壞</color>");
                return false;
            }

            if ((allowedBreakSources & source) == 0)
            {
                return false;
            }

            if (externallyControlled)
            {
                isDetonating = true;
                Debug.Log($"<color=cyan>[OC_Bag] 屍袋被來源（{source}）打破，交由機制處理爆炸</color>");
                Broken?.Invoke(this);
                return true;
            }

            Broken?.Invoke(this);
            StartFlashThenDetonate(Mathf.Max(0.05f, breakFlashDelay), $"BreakSource:{source}");
            Debug.Log($"<color=cyan>[OC_Bag] 屍袋被來源（{source}）打破，閃爍 {breakFlashDelay:F2}s 後引爆！</color>");
            return true;
        }

        private void StartFlashThenDetonate(float flashDuration, string reason)
        {
            if (isExploded || isDetonating) return;

            if (preExplosionCoroutine != null)
            {
                StopCoroutine(preExplosionCoroutine);
                preExplosionCoroutine = null;
            }

            activeFlashDelay = Mathf.Max(0.05f, flashDuration);
            DevToolsGMAndCsvLogger.Instance?.LogEvent(
                "06_Boss",
                "CorpseBagFlashStarted",
                $"BagId={gameObject.name},Reason={reason},FlashSec={activeFlashDelay:F2}"
            );
            preExplosionCoroutine = StartCoroutine(PreExplosionFlashAndDetonate(activeFlashDelay));
        }

        /// <param name="startHeight">從落點上方多高開始落下；負值表示使用 Prefab 的設定</param>
        public void BeginDropSequence(Vector3 targetLandingPos, float durationSec = 1.0f, bool allowDamageWhileDropping = false, float startHeight = -1f)
        {
            if (isExploded) return;
            if (startHeight >= 0f) dropStartHeightOffset = startHeight;

            if (dropCoroutine != null)
            {
                StopCoroutine(dropCoroutine);
                dropCoroutine = null;
            }

            dropDuration = Mathf.Max(0.05f, durationSec);
            damageDuringDrop = allowDamageWhileDropping;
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
            float prevGravity = 1f;
            RigidbodyType2D prevBodyType = RigidbodyType2D.Dynamic;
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
            if (isExploded || isDetonating || disableSelfFuse) return;
            if (isDescending && !damageDuringDrop) return;

            lifeTimer += Time.deltaTime;
            float untilExplosion = fuseDuration - lifeTimer + preExplosionFlashDelay;
            if (!swellStarted && untilExplosion <= SwellWarningSec) BeginSwell(untilExplosion);
            if (lifeTimer >= fuseDuration)
            {
                StartFlashThenDetonate(Mathf.Max(0.05f, preExplosionFlashDelay), "FuseExpired");
            }
        }

        /// <summary>爆炸前鼓脹漏氣，只有外觀。</summary>
        private void BeginSwell(float seconds)
        {
            swellStarted = true;
            if (explosionShape == ExplosionShape.RadialRadius2) Tether.Visual.BagSwellFx.Begin(bagRenderer, radialRadius, seconds);
        }

        private IEnumerator PreExplosionFlashAndDetonate(float flashDuration)
        {
            isDetonating = true;
            BeginSwell(flashDuration);
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Alert, transform.position);
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(true);
            }

            float elapsed = 0f;
            bool dimmed = false;
            Color originalColor = bagRenderer != null ? bagRenderer.color : Color.white;
            float interval = Mathf.Max(0.02f, flashInterval);

            while (elapsed < flashDuration)
            {
                elapsed += interval;
                if (bagRenderer != null)
                {
                    dimmed = !dimmed;
                    Color c = dimmed ? new Color(1f, 0.35f, 0.35f, 0.6f) : originalColor;
                    bagRenderer.color = c;
                }
                yield return new WaitForSeconds(interval);
            }

            if (bagRenderer != null)
            {
                bagRenderer.color = originalColor;
            }

            preExplosionCoroutine = null;
            Detonate();
        }

        private void Detonate()
        {
            if (isExploded) return;
            isExploded = true;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Burst, transform.position);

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
                Tether.Core.CameraShakeAndTilt.Shake(0.25f, 0.3f);

                Vector2 dir = beamDirection.sqrMagnitude > 0.0001f ? beamDirection.normalized : Vector2.right;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                Vector2 center = (Vector2)transform.position + dir * (beamLength * 0.5f);
                Collider2D[] hits = Physics2D.OverlapBoxAll(center, new Vector2(beamLength, beamWidth), angle);
                ApplyBlastDamage(hits, beamDamage, dir);
                Debug.Log($"<color=red>[OC_Bag] 直條爆炸完成！傷害 {beamDamage}，長度 {beamLength}，寬度 {beamWidth}</color>");
            }
            else
            {
                if (!Tether.Visual.BagBurstFx.Play(transform.position, radialRadius)) ExplosionRangeVisual.Burst(transform.position, radialRadius);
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
            HashSet<GameObject> damagedTargets = new HashSet<GameObject>();
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;

                // 1.1 規格：屍袋爆炸只對操控角色生效，排除 Boss 與小怪
                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject root, out _))
                    continue;

                if (damagedTargets.Contains(root)) continue;
                damagedTargets.Add(root);

                Vector2 dir = fixedDir.sqrMagnitude > 0.0001f
                    ? fixedDir
                    : ((Vector2)(root.transform.position - transform.position)).normalized;

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: damage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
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

        private DestructionSourceFlags ResolveBreakSourceFromHit(CombatHitInfo hitInfo)
        {
            string attackIdUpper = (hitInfo.AttackId ?? string.Empty).ToUpperInvariant();

            if (attackIdUpper.Contains("EXPLOSIVE"))
            {
                return DestructionSourceFlags.ExplosiveBullet;
            }
            if (attackIdUpper.Contains("CHARGE"))
            {
                return DestructionSourceFlags.DefenseChargeDash;
            }
            if (attackIdUpper.Contains("DASH"))
            {
                return DestructionSourceFlags.DefenseDash;
            }
            if (attackIdUpper.Contains("DOUBLE_JUMP"))
            {
                return DestructionSourceFlags.DoubleJump;
            }
            if (attackIdUpper.Contains("UP_SLASH") || attackIdUpper.Contains("UPPER"))
            {
                return DestructionSourceFlags.UpwardSlash;
            }
            if (attackIdUpper.Contains("DOWN_SLASH") || attackIdUpper.Contains("PLUNGE") || attackIdUpper.Contains("SLAM"))
            {
                return DestructionSourceFlags.DownwardDive;
            }

            if (hitInfo.SourceType == DamageSourceType.PlayerBullet)
            {
                return DestructionSourceFlags.NormalBullet;
            }

            if (breakableAttackKeywords != null)
            {
                for (int i = 0; i < breakableAttackKeywords.Length; i++)
                {
                    string kw = breakableAttackKeywords[i];
                    if (string.IsNullOrWhiteSpace(kw)) continue;
                    if (attackIdUpper.Contains(kw.ToUpperInvariant()))
                    {
                        return DestructionSourceFlags.NormalBullet;
                    }
                }
            }

            return 0;
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isDescending)
            {
                Debug.Log("<color=yellow>[OC_Bag] 屍袋降下中不造成傷害且暫不提前引爆</color>");
                return;
            }

            DestructionSourceFlags mappedSource = ResolveBreakSourceFromHit(hitInfo);
            if (mappedSource != 0 && TryBreak(mappedSource, hitInfo.Attacker, hitInfo.HitPosition))
            {
                return;
            }

            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Bag_Wet, transform.position);
            Debug.Log($"<color=yellow>[OC_Bag] 擋下來自 {hitInfo.SourceType}（{hitInfo.AttackId}）的命中</color>");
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