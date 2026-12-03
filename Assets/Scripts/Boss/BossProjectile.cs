using UnityEngine;

namespace Tether.Boss
{
    [RequireComponent(typeof(DestructibleProp))]
    public class BossProjectile : MonoBehaviour
    {
        [SerializeField] private float speed = 12f;
        [SerializeField] private float damage = 15f;
        [SerializeField] private float lifeTime = 5f;

        private Vector2 moveDirection;
        private DestructibleProp destructibleProp;
        private GameObject ownerBoss;
        private bool isConsumed = false;

        public float Damage => damage;

        private void Awake()
        {
            destructibleProp = GetComponent<DestructibleProp>();
            ConfigureChargeDashOnlyDestruction();
        }

        private void OnEnable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken += HandleProjectileBroken;
            }
        }

        private void OnDisable()
        {
            if (destructibleProp != null)
            {
                destructibleProp.OnBroken -= HandleProjectileBroken;
            }
        }

        private void ConfigureChargeDashOnlyDestruction()
        {
            if (destructibleProp == null) return;

            // 05-03 / 05-04：殘骸設為只有蓄力衝刺能破壞的 DestructibleProp
            destructibleProp.SetAllowedSources(DestructionSourceFlags.DefenseChargeDash);
        }

        public void Initialize(Vector2 direction, GameObject bossOwner = null)
        {
            moveDirection = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector2.left;
            ownerBoss = bossOwner;
            ConfigureChargeDashOnlyDestruction();

            CancelInvoke(nameof(ExpireProjectile));
            if (lifeTime > 0f)
            {
                Invoke(nameof(ExpireProjectile), lifeTime);
            }
        }

        private void ExpireProjectile()
        {
            if (isConsumed) return;
            isConsumed = true;
            Destroy(gameObject);
        }

        private void HandleProjectileBroken(DestructibleProp prop, DestructionSourceFlags source, GameObject instigator)
        {
            if (isConsumed) return;
            isConsumed = true;
            CancelInvoke(nameof(ExpireProjectile));
            Debug.Log($"<color=cyan>[Boss 殘骸] 已被蓄力衝刺破壞！來源：{source}，觸發者：{instigator?.name ?? "Unknown"}</color>");
        }

        private void Update()
        {
            if (isConsumed || (destructibleProp != null && destructibleProp.IsBroken)) return;
            transform.Translate(moveDirection * speed * Time.deltaTime, Space.World);
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (isConsumed || other == null) return;
            if (destructibleProp != null && destructibleProp.IsBroken) return;
            if (ownerBoss != null && (other.gameObject == ownerBoss || other.transform.IsChildOf(ownerBoss.transform))) return;

            if (other.CompareTag("Player"))
            {
                PlayerController player = other.GetComponent<PlayerController>() ?? other.GetComponentInParent<PlayerController>();
                if (player != null)
                {
                    player.TakeDamageFromEnemy(damage);
                    Debug.Log($"<color=red>[Boss 投射物] 命中玩家！造成 {damage} 點傷害</color>");
                }
                isConsumed = true;
                CancelInvoke(nameof(ExpireProjectile));
                Destroy(gameObject);
            }
            else if (other.CompareTag("Partner"))
            {
                PartnerController partner = other.GetComponent<PartnerController>() ?? other.GetComponentInParent<PartnerController>();
                if (partner != null)
                {
                    partner.TakeDamage(damage);
                    Debug.Log($"<color=red>[Boss 投射物] 命中夥伴！造成 {damage} 點傷害</color>");
                }
                isConsumed = true;
                CancelInvoke(nameof(ExpireProjectile));
                Destroy(gameObject);
            }
        }
    }
}