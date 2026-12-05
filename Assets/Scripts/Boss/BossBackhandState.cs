using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBackhandState : BossState
    {
        private enum BackhandPhase
        {
            Warning,    // 預警 0.3 秒
            Active,     // 判定 0.2 秒（背後 2x2）
            Recovery    // 後搖 2.0 秒
        }

        private readonly float warningDuration = 0.3f;    // 預警 0.3 秒
        private readonly float activeDuration = 0.2f;     // 判定 0.2 秒
        private readonly float recoveryDuration = 2.0f;   // 後搖 2.0 秒
        private readonly Vector2 hitBoxSize = new Vector2(2f, 2f); // 背後 2x2
        private readonly float backhandDamage = 20f;      // 傷害 20

        private BackhandPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossBackhandState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            currentPhase = BackhandPhase.Warning;
            phaseTimer = 0f;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);
            facingDirX = ResolveFacingDirectionX();

            Debug.Log($"<color=orange>[Boss][OC_Backhand] 預警開始 ({warningDuration:F1}s)，判定 {activeDuration:F1}s（背後 2x2），後搖 {recoveryDuration:F1}s，傷害 {backhandDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == BackhandPhase.Warning && phaseTimer >= warningDuration)
            {
                currentPhase = BackhandPhase.Active;
                phaseTimer = 0f;
                Debug.Log($"<color=orange>[Boss][OC_Backhand] 進入判定階段 ({activeDuration:F1}s)，中心 {GetBackHitBoxCenter()}，範圍 2x2</color>");
                PerformBackhandHitCheck();
            }
            else if (currentPhase == BackhandPhase.Active)
            {
                PerformBackhandHitCheck();
                if (phaseTimer >= activeDuration)
                {
                    currentPhase = BackhandPhase.Recovery;
                    phaseTimer = 0f;
                }
            }
            else if (currentPhase == BackhandPhase.Recovery && phaseTimer >= recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private float ResolveFacingDirectionX()
        {
            float sign = boss.GetFacingSignX();
            return Mathf.Abs(sign) > 0.01f ? Mathf.Sign(sign) : 1f;
        }

        private Vector2 GetBackHitBoxCenter()
        {
            float backDirX = -facingDirX;
            return (Vector2)boss.transform.position + new Vector2(backDirX * (hitBoxSize.x * 0.5f + 0.5f), 0f);
        }

        private void PerformBackhandHitCheck()
        {
            Vector2 center = GetBackHitBoxCenter();
            Vector2 backDir = new Vector2(-facingDirX, 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, hitBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>();
                if (damageable == null) damageable = col.GetComponentInParent<IDamageable>();
                if (damageable == null) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (damagedTargets.Contains(targetRoot)) continue;

                damagedTargets.Add(targetRoot);

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: backhandDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: backDir,
                    canBeParried: true,
                    attackId: "OC_BACKHAND",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>★★ [OC_Backhand] 背後 2x2 命中 {targetRoot.name}！造成 {backhandDamage} 傷害 ★★</color>");
            }
        }
    }
}