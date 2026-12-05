using UnityEngine;
using UnityEngine.Events;

namespace Tether.Boss
{
    public class OC_Overcharge : MonoBehaviour, IDestructible, IDamageable
    {
        [Header("過載弱點設定（夥伴球可破壞）")]
        [SerializeField] private DestructionSourceFlags allowedBreakSources = DestructionSourceFlags.PartnerBallFlight;
        [SerializeField] private GameObject breakVfxPrefab;
        [SerializeField] private float breakStaggerPoiseDamage = 25f;
        public UnityEvent onOverchargeBroken;

        private bool isBroken = false;

        public bool IsAlive => !isBroken;

        public bool TryBreak(DestructionSourceFlags source, GameObject instigator, Vector2 hitPoint)
        {
            if (isBroken) return false;
            if ((source & allowedBreakSources) == 0)
            {
                Debug.Log($"<color=yellow>[OC_Overcharge] {name} 需由夥伴球破壞！來源：{source}</color>");
                return false;
            }

            isBroken = true;
            if (breakVfxPrefab != null)
            {
                Vector3 pos = hitPoint == Vector2.zero ? transform.position : (Vector3)hitPoint;
                GameObject vfx = Instantiate(breakVfxPrefab, pos, Quaternion.identity);
                Destroy(vfx, 1.5f);
            }

            SwitchManager switchMgr = FindAnyObjectByType<SwitchManager>();
            switchMgr?.NotifyWeakPointBroken(gameObject, hitPoint == Vector2.zero ? (Vector2)transform.position : hitPoint);

            MX_Overcharge overcharge = GetComponentInParent<MX_Overcharge>() ?? FindAnyObjectByType<MX_Overcharge>();
            overcharge?.TryHitWeakPoint(instigator, source);

            BossController boss = GetComponentInParent<BossController>() ?? FindAnyObjectByType<BossController>();
            if (boss != null && breakStaggerPoiseDamage > 0f)
            {
                CombatHitInfo poiseHit = new CombatHitInfo(
                    damage: 0f,
                    poiseDamage: breakStaggerPoiseDamage,
                    hitStunDuration: 0f,
                    sourceType: DamageSourceType.PartnerAttack,
                    attacker: instigator != null ? instigator : gameObject,
                    hitDirection: Vector2.zero,
                    canBeParried: false,
                    attackId: "OC_OVERCHARGE_BREAK",
                    hitPosition: hitPoint == Vector2.zero ? (Vector2)transform.position : hitPoint
                );
                CombatHitUtility.SendHit(boss.gameObject, poiseHit);
            }

            onOverchargeBroken?.Invoke();
            Debug.Log($"<color=magenta>[OC_Overcharge] {name} 過載弱點已被夥伴球破壞！</color>");
            Destroy(gameObject);
            return true;
        }

        public void ApplyHit(CombatHitInfo hitInfo)
        {
            if (isBroken) return;
            if (hitInfo.SourceType == DamageSourceType.PartnerAttack)
            {
                TryBreak(DestructionSourceFlags.PartnerBallFlight, hitInfo.Attacker, hitInfo.HitPosition);
            }
        }
    }
}