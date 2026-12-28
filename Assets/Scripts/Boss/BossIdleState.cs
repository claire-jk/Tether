using UnityEngine;

namespace Tether.Boss
{
    public class BossIdleState : BossState
    {
        private readonly float approachSpeed = 2.0f; // 走向玩家的移動速度（unit/s）
        private bool openingComboTriggeredThisBattle = false;

        public BossIdleState(BossController boss) : base(boss, BossStateType.Idle) { }

        public override void Enter()
        {
            base.Enter();
            if (!boss.HasCompletedOpeningCombo)
            {
                openingComboTriggeredThisBattle = false;
            }
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();

            if (!boss.HasPlayerEnteredArena || boss.IsBerserkTimelineActive) return;
            if (boss.HasPendingPhaseTransition || boss.IsInBreakdown || boss.IsStunned) return;

            if (boss.CurrentForm == BossFormType.Angry)
            {
                boss.StateMachine.ChangeState(boss.ChaseState);
                return;
            }

            if (!boss.HasCompletedOpeningCombo && !openingComboTriggeredThisBattle)
            {
                openingComboTriggeredThisBattle = true;
                boss.StartOpeningCombo();
                return;
            }

            if (boss.PlayerTransform != null)
            {
                float distanceX = Mathf.Abs(boss.PlayerTransform.position.x - boss.transform.position.x);
                if (distanceX < boss.SwingTriggerRange)
                {
                    boss.StartSwingAttack();
                }
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (!boss.HasPlayerEnteredArena || boss.IsBerserkTimelineActive) return;
            if (boss.PlayerTransform == null || boss.HasPendingPhaseTransition || boss.IsInBreakdown || boss.IsStunned) return;
            if (boss.CurrentForm == BossFormType.Angry || !boss.CanApproachPlayer) return;

            float deltaX = boss.PlayerTransform.position.x - boss.transform.position.x;
            float absDeltaX = Mathf.Abs(deltaX);

            if (absDeltaX >= boss.SwingTriggerRange && absDeltaX > 0.05f)
            {
                float moveDir = Mathf.Sign(deltaX);
                boss.transform.position += new Vector3(moveDir * approachSpeed * Time.fixedDeltaTime, 0f, 0f);
            }
        }
    }
}