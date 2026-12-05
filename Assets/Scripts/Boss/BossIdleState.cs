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

            // 若有待執行的階段轉場，交由 BossController 在安全時機切入
            if (boss.HasPendingPhaseTransition) return;

            // 戰鬥開始固定先播放開場連招（Charge -> Bolt -> Backhand）
            if (!boss.HasCompletedOpeningCombo && !openingComboTriggeredThisBattle)
            {
                openingComboTriggeredThisBattle = true;
                boss.StartOpeningCombo();
                return;
            }

            // 平靜型態與後續追擊階段：只走向玩家，距離小於 2 unit 時使用 OC_Swing（不走招式循環）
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

            if (boss.PlayerTransform == null || boss.HasPendingPhaseTransition) return;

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