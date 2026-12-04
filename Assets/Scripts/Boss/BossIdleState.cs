using UnityEngine;

namespace Tether.Boss
{
    public class BossIdleState : BossState
    {
        private float intervalTimer;
        private readonly float intervalDuration = 1.0f; // 招式間隔 1 秒
        private readonly float approachSpeed = 2.0f;    // 間隔期間以 2 unit/s 走向玩家

        public BossIdleState(BossController boss) : base(boss, BossStateType.Idle) { }

        public override void Enter()
        {
            base.Enter();
            intervalTimer = 0f;
            Debug.Log("<color=cyan>[Boss] 進入招式間隔 (1.0s，以 2 unit/s 走向玩家)</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();

            // 若有待執行的階段轉場，交由 BossController 在安全時機切入
            if (boss.HasPendingPhaseTransition) return;

            intervalTimer += Time.deltaTime;
            if (intervalTimer >= intervalDuration)
            {
                boss.ExecuteNextSequenceAttack();
            }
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