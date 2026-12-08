using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    [RequireComponent(typeof(DestructibleProp))]
    public class OC_SweepDebris : MonoBehaviour, IDamageable, ISweepDebrisInitializable
    {
        [Header("障礙物掃場設定（24 規格：1s 預警 + 掃過共 4s）")]
        [SerializeField] private float obstacleHeight = 10.0f;
        [SerializeField] private float warningDuration = 1.0f;
        [SerializeField] private float totalSequenceDuration = 4.0f;
        [SerializeField] private float sweepSpeed = 6.0f;
        [SerializeField] private float contactDamage = 20.0f;
        [SerializeField] private float poiseDamage = 0f;
        [SerializeField] private float hitStunDuration = 0.2f;
        [SerializeField] private Vector2 defaultMoveDirection = Vector2.left;
        [SerializeField] private float lifeTime = 12.0f;

        [Header("預警視覺表現（可選）")]
        [SerializeField] private GameObject warningIndicator;
        [SerializeField] private SpriteRenderer debrisRenderer;

        [Header("破壞與勾爪阻擋")]
        [SerializeField] private DestructionSourceFlags requiredBreakSource = DestructionSourceFlags.DefenseChargeDash;

        [Header("B1-10 撞牆受擊無敵設定")]
        [SerializeField] private float wallHitInvulnerableDuration = 1.0f;
        [SerializeField] private float wallInvulnSearchRadius = 4.0f;

        private Vector2 moveDirection;
        private DestructibleProp destructibleProp;
        private GameObject ownerBoss;
        private bool isConsumed = false;
        private bool wallInvulnGranted = false;
        private float sequenceElapsed = 0f;
        private bool hasEnteredSweepPhase = false;
        private Color baseRendererColor = Color.white;
        private readonly HashSet<GameObject> damagedPlayers = new HashSet<GameObject>();

        public bool IsAlive => !isConsumed && (destructibleProp == null || !destructibleProp.IsBroken);
        public bool IsInWarning => sequenceElapsed < Mathf.Max(0f, warningDuration);
        public float Damage => contactDamage;

        private void Awake()
        {
            destructibleProp = GetComponent<DestructibleProp>();
            if (debrisRenderer == null)
            {
                debrisRenderer = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
            }
            if (debrisRenderer != null)
            {
                baseRendererColor = debrisRenderer.color;
            }
            if (warningIndicator != null)
            {
                warningIndicator.SetActive(true);
            }

            moveDirection = defaultMoveDirection.sqrMagnitude > 0.0001f ? defaultMoveDirection.normalized : Vector2.left;
            sequenceElapsed = 0f;
            hasEnteredSweepPhase = false;

            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
            IgnoreExistingMinionCollisions();
            ApplyWarningVisualState(true);
        }

        private void OnEnable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken += HandleDebrisBroken;
            }
            IgnoreExistingMinionCollisions();
        }

        private void OnDisable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken -= HandleDebrisBroken;
            }
        }

        private void Start()
        {
            IgnoreExistingMinionCollisions();
            float effectiveLife = totalSequenceDuration > 0f
                ? Mathf.Min(lifeTime > 0f ? lifeTime : totalSequenceDuration, totalSequenceDuration + 0.25f)
                : lifeTime;

            if (effectiveLife > 0f)
            {
                Destroy(gameObject, effectiveLife);
            }
        }

        private void IgnoreExistingMinionCollisions()
        {
            Collider2D[] myCols = GetComponentsInChildren<Collider2D>();
            if (myCols.Length == 0) return;

            MinionController[] minions = FindObjectsByType<MinionController>();
            for (int i = 0; i < minions.Length; i++)
            {
                if (minions[i] == null) continue;
                Collider2D[] minionCols = minions[i].GetComponentsInChildren<Collider2D>();
                for (int m = 0; m < myCols.Length; m++)
                {
                    for (int c = 0; c < minionCols.Length; c++)
                    {
                        if (myCols[m] != null && minionCols[c] != null)
                        {
                            Physics2D.IgnoreCollision(myCols[m], minionCols[c], true);
                        }
                    }
                }
            }
        }

        private void ApplyObstacleColliderHeight()
        {
            if (obstacleHeight <= 0f) return;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            if (box != null)
            {
                box.size = new Vector2(box.size.x, obstacleHeight);
            }
        }

        private void ConfigureChargeDashOnlyDestruction()
        {
            if (destructibleProp == null) return;
            destructibleProp.SetAllowedSources(requiredBreakSource);
        }

        public void Initialize(Vector2 direction, GameObject bossOwner)
        {
            moveDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.left;
            ownerBoss = bossOwner;
            sequenceElapsed = 0f;
            hasEnteredSweepPhase = false;
            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
            IgnoreExistingMinionCollisions();
            ApplyWarningVisualState(true);
        }

        private void HandleDebrisBroken(DestructibleProp prop, DestructionSourceFlags source, GameObject instigator)
        {
            if (isConsumed) return;
            isConsumed = true;
            Debug.Log($"<color=cyan>[OC_SweepDebris] 障礙物已被破壞！來源：{source}，觸發者：{instigator?.name ?? "Unknown"}</color>");
        }

        private void ApplyWarningVisualState(bool warningActive)
        {
            if (warningIndicator != null && warningIndicator.activeSelf != warningActive)
            {
                warningIndicator.SetActive(warningActive);
            }

            if (debrisRenderer != null)
            {
                if (warningActive)
                {
                    float pulse = 0.45f + 0.35f * Mathf.Sin(Time.time * 24f);
                    debrisRenderer.color = new Color(1f, 0.55f, 0.15f, Mathf.Clamp01(pulse));
                }
                else
                {
                    debrisRenderer.color = baseRendererColor;
                }
            }
        }

        private void Update()
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;

            sequenceElapsed += Time.deltaTime;
            float warnSec = Mathf.Max(0f, warningDuration);
            float totalSec = Mathf.Max(warnSec, totalSequenceDuration);

            // 1. 前 1.0 秒預警階段：顯示預警，不移動、不推擠、不造成傷害
            if (sequenceElapsed < warnSec)
            {
                ApplyWarningVisualState(true);
                return;
            }

            // 2. 預警結束進入掃過階段（預警 + 掃過共 4.0 秒）
            if (!hasEnteredSweepPhase)
            {
                hasEnteredSweepPhase = true;
                ApplyWarningVisualState(false);
                Debug.Log($"<color=cyan>[OC_SweepDebris][M5] 預警 {warnSec:F1}s 結束，開始掃過（總時長 {totalSec:F1}s）</color>");
            }

            if (sequenceElapsed >= totalSec)
            {
                isConsumed = true;
                Destroy(gameObject);
                return;
            }

            Vector2 step = moveDirection * sweepSpeed * Time.deltaTime;
            transform.position += (Vector3)step;
            PushAndDamagePlayers(step);
            CheckWallHitForB110();
        }

        private bool IsWallCollider(Collider2D col)
        {
            if (col == null) return false;
            if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) return false;
            if (ownerBoss != null && (col.gameObject == ownerBoss || col.transform.IsChildOf(ownerBoss.transform))) return false;
            if (col.GetComponent<MinionController>() != null || col.GetComponentInParent<MinionController>() != null) return false;
            if (col.GetComponent<PlayerController>() != null || col.GetComponentInParent<PlayerController>() != null) return false;
            if (col.GetComponent<HookShot>() != null || col.GetComponentInParent<HookShot>() != null) return false;

            string layerName = LayerMask.LayerToName(col.gameObject.layer).ToLowerInvariant();
            string objName = col.gameObject.name.ToLowerInvariant();
            return layerName.Contains("wall") || objName.Contains("wall") || objName.Contains("border") || objName.Contains("arenaedge");
        }

        private void CheckWallHitForB110()
        {
            if (wallInvulnGranted) return;

            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 boxSize = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);

            Collider2D[] hits = Physics2D.OverlapBoxAll(transform.position, boxSize * 1.02f, transform.eulerAngles.z);
            for (int i = 0; i < hits.Length; i++)
            {
                if (!IsWallCollider(hits[i])) continue;

                wallInvulnGranted = true;
                GrantHitInvulnerabilityToNearbyPlayers();
                Debug.Log($"<color=cyan>[OC_SweepDebris][B1-10] 撞到牆邊（{hits[i].name}），給予受擊無敵 {wallHitInvulnerableDuration:F1}s</color>");
                return;
            }
        }

        private void GrantHitInvulnerabilityToNearbyPlayers()
        {
            Collider2D[] nearCols = Physics2D.OverlapCircleAll(transform.position, wallInvulnSearchRadius);
            HashSet<PlayerController> notifiedPlayers = new HashSet<PlayerController>();

            for (int i = 0; i < nearCols.Length; i++)
            {
                PlayerController player = nearCols[i]?.GetComponent<PlayerController>() ?? nearCols[i]?.GetComponentInParent<PlayerController>();
                if (player == null || notifiedPlayers.Contains(player)) continue;
                notifiedPlayers.Add(player);

                StatusEffectSystem status = player.GetComponent<StatusEffectSystem>() ?? player.GetComponentInParent<StatusEffectSystem>();
                if (status != null)
                {
                    status.SendMessage("GrantInvulnerability", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                    status.SendMessage("SetInvulnerable", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                }

                player.SendMessage("GrantInvulnerability", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
                player.SendMessage("SetInvulnerable", wallHitInvulnerableDuration, SendMessageOptions.DontRequireReceiver);
            }
        }

        private void PushAndDamagePlayers(Vector2 step)
        {
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 boxSize = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);

            Collider2D[] hits = Physics2D.OverlapBoxAll(transform.position, boxSize, transform.eulerAngles.z);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == gameObject || col.transform.IsChildOf(transform)) continue;
                if (ownerBoss != null && (col.gameObject == ownerBoss || col.transform.IsChildOf(ownerBoss.transform))) continue;
                if (col.GetComponent<MinionController>() != null || col.GetComponentInParent<MinionController>() != null) continue;

                // 不影響小怪：僅針對玩家（與其防禦／受擊本體）處理推擠與 20 傷害
                PlayerController player = col.GetComponent<PlayerController>() ?? col.GetComponentInParent<PlayerController>();
                if (player == null || !player.IsAlive) continue;

                Rigidbody2D playerRb = player.GetComponent<Rigidbody2D>();
                if (playerRb != null && playerRb.bodyType == RigidbodyType2D.Dynamic)
                {
                    playerRb.MovePosition(playerRb.position + new Vector2(step.x, 0f));
                }
                else
                {
                    player.transform.position += new Vector3(step.x, 0f, 0f);
                }

                if (!damagedPlayers.Contains(player.gameObject))
                {
                    damagedPlayers.Add(player.gameObject);
                    CombatHitInfo hitInfo = new CombatHitInfo(
                        damage: contactDamage,
                        poiseDamage: poiseDamage,
                        hitStunDuration: hitStunDuration,
                        sourceType: DamageSourceType.EnemyAttack,
                        attacker: ownerBoss != null ? ownerBoss : gameObject,
                        hitDirection: moveDirection,
                        canBeParried: true,
                        attackId: "OC_SWEEP_DEBRIS",
                        hitPosition: player.transform.position
                    );
                    CombatHitUtility.SendHit(player.gameObject, hitInfo);
                }
            }
        }

        private bool IsHookHit(CombatHitInfo hitInfo)
        {
            if (!string.IsNullOrEmpty(hitInfo.AttackId) &&
                hitInfo.AttackId.IndexOf("hook", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (hitInfo.Attacker != null)
            {
                if (hitInfo.Attacker.GetComponent<HookShot>() != null ||
                    hitInfo.Attacker.GetComponentInParent<HookShot>() != null)
                {
                    return true;
                }

                if (hitInfo.Attacker.name.IndexOf("hook", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;
            if (hitInfo.Attacker != null &&
                (hitInfo.Attacker.GetComponent<MinionController>() != null ||
                 hitInfo.Attacker.GetComponentInParent<MinionController>() != null))
            {
                return;
            }

            if (IsHookHit(hitInfo))
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 阻擋勾爪命中與拉扯（障礙物不可被勾爪穿透或破壞）</color>");
                return;
            }

            // 擋子彈與其他行動；若非蓄力衝刺來源則不破壞
            Debug.Log($"<color=yellow>[OC_SweepDebris] 阻擋來自 {hitInfo.SourceType} 的攻擊（僅蓄力衝刺可破壞）</color>");
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (isConsumed || other == null) return;
            if (other.GetComponent<HookShot>() != null || other.GetComponentInParent<HookShot>() != null)
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 勾爪接觸障礙物被阻擋</color>");
            }
            if (IsWallCollider(other))
            {
                CheckWallHitForB110();
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (isConsumed || collision == null || collision.collider == null) return;
            if (collision.collider.GetComponent<HookShot>() != null ||
                collision.collider.GetComponentInParent<HookShot>() != null)
            {
                Debug.Log("<color=yellow>[OC_SweepDebris] 勾爪碰撞障礙物被阻擋</color>");
            }
            if (IsWallCollider(collision.collider))
            {
                CheckWallHitForB110();
            }
        }

        private void OnDrawGizmosSelected()
        {
            BoxCollider2D box = GetComponent<BoxCollider2D>();
            Vector2 size = box != null
                ? Vector2.Scale(box.size, transform.lossyScale)
                : new Vector2(1.0f, obstacleHeight);
            Gizmos.color = new Color(0.9f, 0.5f, 0.1f, 0.65f);
            Gizmos.DrawWireCube(transform.position, new Vector3(size.x, size.y, 0.1f));
        }
    }
}