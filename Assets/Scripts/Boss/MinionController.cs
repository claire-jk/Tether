using System.Collections;
using UnityEngine;

namespace Tether.Boss
{
    public class MinionController : MonoBehaviour, IDamageable
    {
        private const float GroundBagExplosionDamage = 150f;
        private const float HighAirBagThresholdY = 2.5f;
        private const float FacingDeadZone = 0.25f;   // 幾乎重疊時不換邊，否則會每格來回翻面

        /// <summary>一次攻擊的階段；整段期間面向固定、站定不動。</summary>
        public enum AttackPhase { None, Telegraph, ActiveHit, Recovery }

        [Header("基礎數值（22 規格）")]
        [SerializeField] private float maxHealth = 300f;
        [SerializeField] private float moveSpeed = 3.0f;
        [SerializeField] private float triggerRange = 1.5f;

        [Header("普攻節奏與範圍（22 規格）")]
        [SerializeField] private float telegraphDuration = 0.5f;   // 預警 0.5s
        [SerializeField] private float activeHitDuration = 0.2f;   // 判定 0.2s
        [SerializeField] private float attackCooldown = 1.5f;      // 冷卻 1.5s
        [Tooltip("判定結束後站在原地、不轉向的秒數，之後才能再朝玩家移動（與下次攻擊的冷卻同時計時）")]
        [SerializeField] private float postAttackStandDuration = 0.8f;
        [SerializeField] private float attackDamage = 10f;         // 傷害 10
        [SerializeField] private Vector2 attackBoxSize = new Vector2(1.5f, 1.5f); // 範圍 1.5 x 1.5
        [SerializeField] private Vector2 attackBoxOffset = new Vector2(0.8f, 0f);

        [Header("視覺與預警表現（可選）")]
        [SerializeField] private SpriteRenderer spriteRenderer;
        [SerializeField] private GameObject telegraphIndicator;
        [SerializeField] private GameObject attackHitboxVisual;
        [SerializeField] private GameObject deathVfxPrefab;

        private float currentHealth;
        private bool isDead = false;
        private bool isAttacking = false;
        private float cooldownTimer = 0f;
        private int facingDir = -1;
        private Transform targetPlayer;
        private Rigidbody2D rb;
        private Coroutine attackCoroutine;

        public bool IsAlive => !isDead && currentHealth > 0f;
        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealth;
        public int FacingDir => facingDir;
        public bool IsAttacking => isAttacking;
        public AttackPhase CurrentAttackPhase { get; private set; } = AttackPhase.None;
        public float TelegraphDuration => telegraphDuration;
        public float ActiveHitDuration => activeHitDuration;
        public float PostAttackStandDuration => postAttackStandDuration;
        /// <summary>死亡當下、物件銷毀之前觸發（外觀層用來留下倒地動作）。</summary>
        public event System.Action Died;

        private void Awake()
        {
            currentHealth = maxHealth;
            rb = GetComponent<Rigidbody2D>();
            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
            }
            if (telegraphIndicator != null) telegraphIndicator.SetActive(false);
            if (attackHitboxVisual != null) attackHitboxVisual.SetActive(false);
        }

        private void Start()
        {
            FindPlayerIfNeeded();
            IgnoreDebrisCollisions();
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Minion_Drop, transform.position);
        }

        private void OnEnable()
        {
            IgnoreDebrisCollisions();
            Tether.Core.EnemyBodyPassThrough.RequestRescan();
        }

        private void IgnoreDebrisCollisions()
        {
            Collider2D[] myCols = GetComponentsInChildren<Collider2D>();
            if (myCols.Length == 0) return;

            OC_SweepDebris[] sweepDebrisList = FindObjectsByType<OC_SweepDebris>();
            for (int i = 0; i < sweepDebrisList.Length; i++)
            {
                IgnoreDebrisCollisionsWith(myCols, sweepDebrisList[i]);
            }
        }

        private void IgnoreDebrisCollisionsWith(Collider2D[] myCols, OC_SweepDebris debris)
        {
            if (debris == null || myCols == null || myCols.Length == 0) return;
            Collider2D[] debrisCols = debris.GetComponentsInChildren<Collider2D>();
            for (int m = 0; m < myCols.Length; m++)
            {
                for (int d = 0; d < debrisCols.Length; d++)
                {
                    if (myCols[m] != null && debrisCols[d] != null)
                    {
                        Physics2D.IgnoreCollision(myCols[m], debrisCols[d], true);
                    }
                }
            }
        }

        private void FindPlayerIfNeeded()
        {
            if (targetPlayer != null) return;
            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                targetPlayer = player.transform;
            }
        }

        private void Update()
        {
            if (isDead) return;

            if (cooldownTimer > 0f)
            {
                cooldownTimer = Mathf.Max(0f, cooldownTimer - Time.deltaTime);
            }

            FindPlayerIfNeeded();
            CheckInstantSawContact();

            if (isAttacking)
            {
                // 站定：被推擠時也不滑動
                StopHorizontalVelocity();
                return;
            }

            if (targetPlayer == null)
            {
                MoveHorizontal(facingDir);
                return;
            }

            float dx = targetPlayer.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);
            if (absDx > FacingDeadZone)
            {
                facingDir = dx >= 0f ? 1 : -1;
                ApplyFacingVisual();
            }

            if (absDx <= triggerRange)
            {
                StopHorizontalVelocity();
                if (cooldownTimer <= 0f)
                {
                    attackCoroutine = StartCoroutine(AttackRoutine());
                }
            }
            else
            {
                MoveHorizontal(facingDir);
            }
        }

        private void MoveHorizontal(int dir)
        {
            float vx = dir * moveSpeed;
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(vx, rb.linearVelocity.y);
            }
            else
            {
                transform.position += new Vector3(vx * Time.deltaTime, 0f, 0f);
            }
        }

        private void StopHorizontalVelocity()
        {
            if (rb != null && rb.bodyType == RigidbodyType2D.Dynamic)
            {
                rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            }
        }

        private void ApplyFacingVisual()
        {
            Vector3 scale = transform.localScale;
            scale.x = Mathf.Abs(scale.x) * (facingDir >= 0 ? 1f : -1f);
            transform.localScale = scale;
        }

        private IEnumerator AttackRoutine()
        {
            // 面向在進入攻擊的這一格已經決定，之後到站定結束前都不再改變
            isAttacking = true;
            StopHorizontalVelocity();

            // 1. 預警 0.5s
            CurrentAttackPhase = AttackPhase.Telegraph;
            if (telegraphIndicator != null) telegraphIndicator.SetActive(true);
            if (spriteRenderer != null) spriteRenderer.color = new Color(1f, 0.7f, 0.2f, 1f);

            float warnElapsed = 0f;
            while (warnElapsed < telegraphDuration && !isDead)
            {
                warnElapsed += Time.deltaTime;
                yield return null;
            }

            if (telegraphIndicator != null) telegraphIndicator.SetActive(false);
            if (spriteRenderer != null) spriteRenderer.color = Color.white;

            if (isDead)
            {
                isAttacking = false;
                yield break;
            }

            // 2. 判定 0.2s（範圍 1.5 x 1.5，傷害 10）
            CurrentAttackPhase = AttackPhase.ActiveHit;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Minion_Swing, transform.position);
            if (attackHitboxVisual != null) attackHitboxVisual.SetActive(true);
            float hitElapsed = 0f;
            bool dealtDamageThisSwing = false;

            while (hitElapsed < activeHitDuration && !isDead)
            {
                if (!dealtDamageThisSwing)
                {
                    dealtDamageThisSwing = EvaluateMeleeHitBox();
                }
                hitElapsed += Time.deltaTime;
                yield return null;
            }

            if (attackHitboxVisual != null) attackHitboxVisual.SetActive(false);

            // 3. 冷卻 1.5s；其中前 0.8s 站在原地、不轉向，之後才能再朝玩家移動
            cooldownTimer = attackCooldown;
            CurrentAttackPhase = AttackPhase.Recovery;
            float standElapsed = 0f;
            while (standElapsed < postAttackStandDuration && !isDead)
            {
                standElapsed += Time.deltaTime;
                yield return null;
            }

            CurrentAttackPhase = AttackPhase.None;
            isAttacking = false;
            attackCoroutine = null;
        }

        private Vector2 GetAttackCenter()
        {
            return (Vector2)transform.position + new Vector2(attackBoxOffset.x * facingDir, attackBoxOffset.y);
        }

        private bool EvaluateMeleeHitBox()
        {
            Vector2 center = GetAttackCenter();
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, attackBoxSize, 0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                PlayerController player = col.GetComponent<PlayerController>() ?? col.GetComponentInParent<PlayerController>();
                if (player == null || !player.IsAlive) continue;

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: attackDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: gameObject,
                    hitDirection: new Vector2(facingDir, 0f),
                    canBeParried: true,
                    attackId: "MINION_MELEE_10",
                    hitPosition: player.transform.position
                );
                CombatHitUtility.SendHit(player.gameObject, hitInfo);
                return true;
            }
            return false;
        }

        private void CheckInstantSawContact()
        {
            if (isDead) return;
            Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, 0.8f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.GetComponent<OC_Saw>() != null || col.GetComponentInParent<OC_Saw>() != null)
                {
                    KillImmediately("SawContact");
                    return;
                }
            }
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isDead) return;

            if (hitInfo.Attacker != null)
            {
                OC_SweepDebris debris = hitInfo.Attacker.GetComponent<OC_SweepDebris>() ?? hitInfo.Attacker.GetComponentInParent<OC_SweepDebris>();
                if (debris != null)
                {
                    IgnoreDebrisCollisionsWith(GetComponentsInChildren<Collider2D>(), debris);
                    return;
                }

                if (hitInfo.Attacker.GetComponent<OC_Saw>() != null || hitInfo.Attacker.GetComponentInParent<OC_Saw>() != null)
                {
                    KillImmediately("SawHit");
                    return;
                }

                OC_Bag bag = hitInfo.Attacker.GetComponent<OC_Bag>() ?? hitInfo.Attacker.GetComponentInParent<OC_Bag>();
                if (bag != null)
                {
                    // 高空屍袋爆炸直接擊殺；地面屍袋爆炸固定造成 150 傷害
                    bool isHighAirBag = bag.transform.position.y >= HighAirBagThresholdY;
                    if (isHighAirBag)
                    {
                        KillImmediately("HighAirBagExplosion");
                        return;
                    }

                    TakeDamage(GroundBagExplosionDamage);
                    return;
                }
            }

            TakeDamage(hitInfo.Damage);
        }

        public void TakeDamage(float amount)
        {
            if (isDead || amount <= 0f) return;

            currentHealth = Mathf.Max(0f, currentHealth - amount);
            Debug.Log($"<color=yellow>[Minion] {name} 受到 {amount:F1} 傷害，剩餘血量：{currentHealth:F1}/{maxHealth:F1}</color>");

            if (currentHealth <= 0f)
            {
                KillImmediately("HealthDepleted");
            }
        }

        // 供圓鋸或外部直接死亡呼叫
        public void Die()
        {
            KillImmediately("DirectDie");
        }

        public void KillImmediately(string reason)
        {
            if (isDead) return;
            isDead = true;
            currentHealth = 0f;
            Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Minion_Die, transform.position);
            StopHorizontalVelocity();

            if (attackCoroutine != null)
            {
                StopCoroutine(attackCoroutine);
                attackCoroutine = null;
            }
            if (telegraphIndicator != null) telegraphIndicator.SetActive(false);
            if (attackHitboxVisual != null) attackHitboxVisual.SetActive(false);

            if (deathVfxPrefab != null)
            {
                GameObject vfx = Instantiate(deathVfxPrefab, transform.position, Quaternion.identity);
                Destroy(vfx, 1.5f);
            }

            DevToolsGMAndCsvLogger.Instance?.LogMinionDied(
                minionName: gameObject.name,
                cause: reason,
                detail: $"Pos=({transform.position.x:F2},{transform.position.y:F2})"
            );

            Debug.Log($"<color=red>[Minion] {name} 死亡！原因：{reason}</color>");
            Died?.Invoke();
            Destroy(gameObject);
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (isDead || other == null) return;
            if (other.GetComponent<OC_Saw>() != null || other.GetComponentInParent<OC_Saw>() != null)
            {
                KillImmediately("SawTrigger");
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (isDead || collision == null || collision.collider == null) return;
            if (collision.collider.GetComponent<OC_Saw>() != null || collision.collider.GetComponentInParent<OC_Saw>() != null)
            {
                KillImmediately("SawCollision");
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.45f);
            Gizmos.DrawWireSphere(transform.position, triggerRange);

            int dir = Application.isPlaying ? facingDir : -1;
            Vector2 center = (Vector2)transform.position + new Vector2(attackBoxOffset.x * dir, attackBoxOffset.y);
            Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.75f);
            Gizmos.DrawWireCube(center, new Vector3(attackBoxSize.x, attackBoxSize.y, 0.1f));
        }
    }
}