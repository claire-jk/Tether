using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    [RequireComponent(typeof(DestructibleProp))]
    public class OC_SweepDebris : MonoBehaviour, IDamageable, ISweepDebrisInitializable
    {
        [Header("障礙物掃場設定（21 規格）")]
        [SerializeField] private float obstacleHeight = 10.0f;
        [SerializeField] private float sweepSpeed = 6.0f;
        [SerializeField] private float contactDamage = 20.0f;
        [SerializeField] private float poiseDamage = 0f;
        [SerializeField] private float hitStunDuration = 0.25f;
        [SerializeField] private Vector2 defaultMoveDirection = Vector2.left;
        [SerializeField] private float lifeTime = 12.0f;

        [Header("破壞與勾爪阻擋")]
        [SerializeField] private DestructionSourceFlags requiredBreakSource = DestructionSourceFlags.DefenseChargeDash;

        private Vector2 moveDirection;
        private DestructibleProp destructibleProp;
        private GameObject ownerBoss;
        private bool isConsumed = false;
        private readonly HashSet<GameObject> damagedPlayers = new HashSet<GameObject>();

        public bool IsAlive => !isConsumed && (destructibleProp == null || !destructibleProp.IsBroken);
        public float Damage => contactDamage;

        private void Awake()
        {
            destructibleProp = GetComponent<DestructibleProp>();
            moveDirection = defaultMoveDirection.sqrMagnitude > 0.0001f ? defaultMoveDirection.normalized : Vector2.left;
            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
        }

        private void OnEnable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken += HandleDebrisBroken;
            }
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
            if (lifeTime > 0f)
            {
                Destroy(gameObject, lifeTime);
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
            ApplyObstacleColliderHeight();
            ConfigureChargeDashOnlyDestruction();
        }

        private void HandleDebrisBroken(DestructibleProp prop, DestructionSourceFlags source, GameObject instigator)
        {
            if (isConsumed) return;
            isConsumed = true;
            Debug.Log($"<color=cyan>[OC_SweepDebris] 障礙物已被破壞！來源：{source}，觸發者：{instigator?.name ?? "Unknown"}</color>");
        }

        private void Update()
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;

            Vector2 step = moveDirection * sweepSpeed * Time.deltaTime;
            transform.position += (Vector3)step;
            PushAndDamagePlayers(step);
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

                // 不影響小怪：僅針對玩家（與其防禦／受擊本體）處理推擠與 20 傷害
                PlayerController player = col.GetComponent<PlayerController>() ?? col.GetComponentInParent<PlayerController>();
                if (player == null || !player.IsAlive) continue;

                Rigidbody2D playerRb = player.GetComponent<Rigidbody2D>();
                if (playerRb != null && playerRb.bodyType == RigidbodyType2D.Dynamic)
                {
                    playerRb.position += new Vector2(step.x, 0f);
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

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;
            // 擋子彈與勾爪；若非蓄力衝刺來源則不破壞
            Debug.Log($"<color=yellow>[OC_SweepDebris] 阻擋來自 {hitInfo.SourceType} 的攻擊（僅蓄力衝刺可破壞）</color>");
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