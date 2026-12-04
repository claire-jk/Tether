using UnityEngine;

namespace Tether.Boss
{
    public class BossThrowState : BossState
    {
        private readonly float throwDelay = 0.5f;       // 前搖／投擲延遲 0.5s
        private readonly float recoveryDuration = 0.5f; // 後搖時間 0.5s
        private readonly float throwDamage = 20f;       // 投擲傷害 20

        private float timer;
        private bool hasThrown = false;

        public BossThrowState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            timer = 0f;
            hasThrown = false;
            Debug.Log($"<color=orange>[Boss] 進入投擲狀態 (Throw)！前搖 {throwDelay:F1}s 後投擲（傷害 {throwDamage}）...</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (timer >= throwDelay && !hasThrown)
            {
                hasThrown = true;
                ThrowProjectile();
            }

            if (timer >= throwDelay + recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        private void ThrowProjectile()
        {
            if (boss.ProjectilePrefab == null || boss.PlayerTransform == null) return;

            GameObject projObj = Object.Instantiate(boss.ProjectilePrefab, boss.transform.position, Quaternion.identity);
            Vector2 direction = (boss.PlayerTransform.position - boss.transform.position).normalized;

            BossProjectile proj = projObj.GetComponent<BossProjectile>();
            if (proj != null)
            {
                proj.Initialize(direction, boss.gameObject);
            }
            else if (boss.PlayerTransform != null)
            {
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: throwDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: direction,
                    canBeParried: true,
                    attackId: "BOSS_THROW",
                    hitPosition: boss.PlayerTransform.position
                );

                CombatHitUtility.SendHit(boss.PlayerTransform.gameObject, hitInfo);
            }

            Debug.Log($"<color=red>[Boss] 拋出骨頭/雜魚投擲物！（基準傷害 {throwDamage}）</color>");
        }
    }
}