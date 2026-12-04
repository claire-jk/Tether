using UnityEngine;

namespace Tether.Boss
{
    public class BossChaseState : BossState
    {
        private readonly float approachSpeed = 2.0f;

        public BossChaseState(BossController boss) : base(boss, BossStateType.Chase) { }

        public override void Enter()
        {
            base.Enter();
            Debug.Log("<color=yellow>[Boss] 進入逼近狀態 (Chase，2 unit/s)</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            if (boss.HasPendingPhaseTransition) return;
            boss.ExecuteNextSequenceAttack();
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (boss.PlayerTransform == null) return;

            float deltaX = boss.PlayerTransform.position.x - boss.transform.position.x;
            if (Mathf.Abs(deltaX) > 0.05f)
            {
                float moveDir = Mathf.Sign(deltaX);
                boss.transform.position += new Vector3(moveDir * approachSpeed * Time.fixedDeltaTime, 0f, 0f);
            }
        }
    }
}