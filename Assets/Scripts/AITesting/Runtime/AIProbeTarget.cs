#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// AI 測試專用的受擊目標。實作 IDamageable 並標記為 Enemy，
    /// 子彈、諾拉普攻、追擊、陣地都會把它當成一般敵人處理；
    /// 每一次命中都會被完整記錄（時間、傷害、削韌、來源、攻擊 ID），供測試比對規格。
    /// 與 GM 木樁不同：可設定有限血量（測試目標死亡、重新選目標等規則）。
    /// </summary>
    public class AIProbeTarget : MonoBehaviour, IDamageable
    {
        public struct HitRecord
        {
            public float Time;
            public int Frame;
            public float Damage;
            public float Poise;
            public float HitStun;
            public DamageSourceType Source;
            public string AttackId;
            public string AttackerName;
            public bool CanBeParried;
        }

        [Tooltip("<= 0 代表血量無限")]
        public float maxHealth = 0f;

        private readonly List<HitRecord> hits = new List<HitRecord>();
        private float currentHealth;
        private bool dead;

        public IReadOnlyList<HitRecord> Hits => hits;
        public bool IsAlive => !dead;
        public float CurrentHealth => maxHealth > 0f ? currentHealth : float.PositiveInfinity;

        public float TotalDamage
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < hits.Count; i++) sum += hits[i].Damage;
                return sum;
            }
        }

        private void Awake()
        {
            currentHealth = maxHealth;
        }

        public void Configure(float hp)
        {
            maxHealth = hp;
            currentHealth = hp;
            dead = false;
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (dead) return;

            hits.Add(new HitRecord
            {
                Time = UnityEngine.Time.time,
                Frame = UnityEngine.Time.frameCount,
                Damage = hitInfo.Damage,
                Poise = hitInfo.PoiseDamage,
                HitStun = hitInfo.HitStunDuration,
                Source = hitInfo.SourceType,
                AttackId = hitInfo.AttackId ?? string.Empty,
                AttackerName = hitInfo.Attacker != null ? hitInfo.Attacker.name : string.Empty,
                CanBeParried = hitInfo.CanBeParried
            });

            if (maxHealth > 0f)
            {
                currentHealth -= Mathf.Max(0f, hitInfo.Damage);
                if (currentHealth <= 0f)
                {
                    Kill();
                }
            }
        }

        /// <summary>舊版介面相容（部分程式直接呼叫 TakeDamage）。</summary>
        public void TakeDamage(float amount)
        {
            ApplyHit(new CombatHitInfo(amount, 0f, 0f, DamageSourceType.Environment, null, default, false, "LegacyTakeDamage"));
        }

        public void Kill()
        {
            dead = true;
            Collider2D col = GetComponent<Collider2D>();
            if (col != null) col.enabled = false;
            gameObject.SetActive(false);
        }

        public void ClearHits()
        {
            hits.Clear();
        }

        /// <summary>取得指定時間之後的命中紀錄。</summary>
        public List<HitRecord> HitsSince(float time)
        {
            List<HitRecord> list = new List<HitRecord>();
            for (int i = 0; i < hits.Count; i++)
            {
                if (hits[i].Time >= time) list.Add(hits[i]);
            }
            return list;
        }

        public int CountHits(System.Predicate<HitRecord> predicate)
        {
            int n = 0;
            for (int i = 0; i < hits.Count; i++)
            {
                if (predicate(hits[i])) n++;
            }
            return n;
        }

        // ── 依攻擊 ID 分類（由 PlayerShooting 命名規則推得）─────

        public static bool IsNormalBulletHit(HitRecord h) =>
            h.Source == DamageSourceType.PlayerBullet && h.AttackId.StartsWith("PLY_NORMAL");

        public static bool IsFunctionalBulletHit(HitRecord h) =>
            h.AttackId.StartsWith("FUNC_");

        public static bool IsPartnerHit(HitRecord h) => h.Source == DamageSourceType.PartnerAttack;
    }
}
#endif
