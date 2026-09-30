using UnityEngine;
using Tether.Boss;
using System;

public class Bullet : MonoBehaviour
{
    [Header("基礎設定")]
    [SerializeField] private float speed = 15f;
    [SerializeField] private float lifeTime = 3f;
    [SerializeField] private Vector2 bulletSize = new Vector2(1f, 1f);

    [Header("防卡地保護設定")]
    [SerializeField] private float spawnProtectionTime = 0.15f;

    [Header("彈藥類型與數值")]
    [SerializeField] private bool isUtilityBullet = false;
    [SerializeField] private bool isFormationBullet = false; // 是否為陣勢彈子彈
    [SerializeField] private float damage = 10f;
    [SerializeField] private float repairAmount = 25f;

    [Header("特效設定")]
    [SerializeField] private GameObject hitEffectPrefab;
    [SerializeField] private float hitEffectDestroyTime = 1.0f;

    private GameObject formationPrefabToSpawn; // 撞擊時產生的陣勢 Prefab
    private Action<GameObject> onFormationCreated; // 回呼函式，用來傳回產生的陣勢實例

    public float Speed { get => speed; set => speed = value; }
    public float Damage { get => damage; set => damage = value; }
    public bool IsUtilityBullet { get => isUtilityBullet; set => isUtilityBullet = value; }

    private Vector2 moveDirection;
    private Rigidbody2D rb;
    private float spawnTime;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
    }

    private void Start()
    {
        spawnTime = Time.time;
        Vector3 currentScale = transform.localScale;
        transform.localScale = new Vector3(currentScale.x * bulletSize.x, currentScale.y * bulletSize.y, currentScale.z);
        Destroy(gameObject, lifeTime);
    }

    // 普通子彈初始化
    public void Initialize(Vector2 direction, Collider2D ownerCollider)
    {
        SetupBulletDirectionAndCollision(direction, ownerCollider);
    }

    // ★ 陣勢彈專用初始化
    public void InitializeAsFormationBullet(Vector2 direction, Collider2D ownerCollider, GameObject formationPrefab, Action<GameObject> onCreated)
    {
        this.isFormationBullet = true;
        this.formationPrefabToSpawn = formationPrefab;
        this.onFormationCreated = onCreated;

        SetupBulletDirectionAndCollision(direction, ownerCollider);

        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null) sr.color = Color.yellow; // 可選擇變色識別陣勢彈
    }

    private void SetupBulletDirectionAndCollision(Vector2 direction, Collider2D ownerCollider)
    {
        moveDirection = direction.normalized;
        float angle = Mathf.Atan2(moveDirection.y, moveDirection.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0, 0, angle);

        Collider2D bulletCollider = GetComponent<Collider2D>();
        GameObject playerObj = GameObject.FindWithTag("Player");

        if (playerObj != null && bulletCollider != null)
        {
            Collider2D[] playerColliders = playerObj.GetComponentsInChildren<Collider2D>();
            foreach (var col in playerColliders)
            {
                Physics2D.IgnoreCollision(bulletCollider, col);
            }
        }
        else if (bulletCollider != null && ownerCollider != null)
        {
            Physics2D.IgnoreCollision(bulletCollider, ownerCollider);
        }
    }

    private void FixedUpdate()
    {
        if (rb != null)
        {
            rb.linearVelocity = moveDirection * speed;
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (collision.GetComponent<Bullet>() != null) return;
        if (collision.CompareTag("Player")) return;
        if (collision.GetComponent<FormationArea>() != null) return;

        // 1. 忽略/處理夥伴碰撞
        PartnerController partner = collision.GetComponentInParent<PartnerController>();
        if (partner != null || collision.CompareTag("Partner"))
        {
            if (isUtilityBullet)
            {
                partner?.RepairHealth(repairAmount);
                SpawnHitEffect(collision.ClosestPoint(transform.position), -moveDirection);
                Destroy(gameObject);
                return;
            }
            else
            {
                // 普通彈與陣勢彈都穿透夥伴，不對夥伴發動陣勢
                return;
            }
        }

        // ★ 陣勢彈撞擊處理
        if (isFormationBullet)
        {
            Vector2 hitPoint = collision.ClosestPoint(transform.position);

            if (formationPrefabToSpawn != null)
            {
                // 生成陣勢 (圈圈)
                GameObject spawnedFormation = Instantiate(formationPrefabToSpawn, hitPoint, Quaternion.identity);

                // 傳回 PlayerShooting 進行紀錄與冷卻觸發
                onFormationCreated?.Invoke(spawnedFormation);

                Debug.Log($"<color=yellow>[FormationBullet] 陣勢彈成功擊中 {collision.name}！於 {hitPoint} 展開陣勢！</color>");
            }

            SpawnHitEffect(hitPoint, -moveDirection);
            Destroy(gameObject); // 銷毀子彈自身
            return;
        }

        // 3. 普攻彈命中 Boss
        if (collision.CompareTag("Enemy") || collision.CompareTag("Boss"))
        {
            BossController boss = collision.GetComponentInParent<BossController>();
            if (boss != null) boss.TakeDamage(damage);

            SpawnHitEffect(collision.ClosestPoint(transform.position), -moveDirection);
            Destroy(gameObject);
            return;
        }

        // 防卡地保護
        if (Time.time - spawnTime < spawnProtectionTime) return;

        // 4. 擊中地形障礙物
        SpawnHitEffect(collision.ClosestPoint(transform.position), -moveDirection);
        Destroy(gameObject);
    }

    private void SpawnHitEffect(Vector3 spawnPosition, Vector2 hitNormal)
    {
        if (hitEffectPrefab == null) return;
        float angle = Mathf.Atan2(hitNormal.y, hitNormal.x) * Mathf.Rad2Deg;
        Quaternion rotation = Quaternion.AngleAxis(angle, Vector3.forward);
        GameObject effect = Instantiate(hitEffectPrefab, spawnPosition, rotation);
        Destroy(effect, hitEffectDestroyTime);
    }
}