using UnityEngine;

namespace Tether.Boss
{
    public class BossChaseState : BossState
    {
        public BossChaseState(BossController boss) : base(boss, BossStateType.Chase) { }

        public override void Enter()
        {
            base.Enter();
            Debug.Log("<color=yellow>[Boss] 進入逼近狀態 (Chase)</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (boss.HasPendingPhaseTransition || boss.IsInBreakdown || boss.IsStunned) return;

            if (boss.CurrentForm == BossFormType.Angry)
            {
                if (!boss.IsWaitingAngryNextSkill)
                {
                    boss.AdvanceAndStartNextAngrySequenceSkill();
                }
                return;
            }

            boss.ExecuteNextSequenceAttack();
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (boss.PlayerTransform == null || boss.HasPendingPhaseTransition || boss.IsInBreakdown || boss.IsStunned || !boss.CanApproachPlayer) return;

            float deltaX = boss.PlayerTransform.position.x - boss.transform.position.x;
            if (Mathf.Abs(deltaX) > 0.05f)
            {
                float moveDir = Mathf.Sign(deltaX);
                boss.transform.position += new Vector3(moveDir * boss.ChaseMoveSpeed * Time.fixedDeltaTime, 0f, 0f);
            }
        }
    }
}