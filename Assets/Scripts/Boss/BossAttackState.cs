using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossAttackState : BossState
    {
        private enum SwingPhase
        {
            Telegraph,  // 預警 0.6s
            ActiveHit,  // 判定 0.2s
            Recovery    // 後搖 0.8s
        }

        private readonly float telegraphDuration = 0.6f; // 預警 0.6 秒
        private readonly float activeDuration = 0.2f;    // 判定 0.2 秒
        private readonly float recoveryDuration = 0.8f;  // 後搖 0.8 秒
        private readonly float swingDamage = 15f;        // 傷害 15
        private readonly float swingHitStun = 0.2f;      // 受擊硬直 0.2 秒
        private readonly Vector2 hitBoxSize = new Vector2(2f, 2f); // 前方 2x2

        private SwingPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossAttackState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            currentPhase = SwingPhase.Telegraph;
            phaseTimer = 0f;
            damagedTargets.Clear();
            facingDirX = ResolveFacingDirectionX();

            Debug.Log($"<color=orange>[Boss][OC_Swing] 預警開始 ({telegraphDuration:F1}s)，朝向 {(facingDirX >= 0f ? "右" : "左")}，前方 2x2，傷害 {swingDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            switch (currentPhase)
            {
                case SwingPhase.Telegraph:
                    if (phaseTimer >= telegraphDuration)
                    {
                        currentPhase = SwingPhase.ActiveHit;
                        phaseTimer = 0f;
                        Debug.Log($"<color=red>[Boss][OC_Swing] 進入傷害判定 ({activeDuration:F1}s)，前方 2x2 造成 {swingDamage} 傷害</color>");
                        PerformSwingHitCheck();
                    }
                    break;

                case SwingPhase.ActiveHit:
                    PerformSwingHitCheck();
                    if (phaseTimer >= activeDuration)
                    {
                        currentPhase = SwingPhase.Recovery;
                        phaseTimer = 0f;
                        Debug.Log($"<color=yellow>[Boss][OC_Swing] 判定結束，進入後搖 ({recoveryDuration:F1}s)</color>");
                    }
                    break;

                case SwingPhase.Recovery:
                    if (phaseTimer >= recoveryDuration)
                    {
                        boss.NotifyAttackCompleted(this);
                        if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                        {
                            boss.StateMachine.ChangeState(boss.IdleState);
                        }
                    }
                    break;
            }
        }

        private float ResolveFacingDirectionX()
        {
            if (boss != null)
            {
                return boss.GetFacingSignX();
            }

            return 1f;
        }

        private Vector2 GetSwingBoxCenter()
        {
            Vector2 origin = boss.transform.position;
            return origin + new Vector2(facingDirX * (hitBoxSize.x * 0.5f), 0f);
        }

        private void PerformSwingHitCheck()
        {
            Vector2 center = GetSwingBoxCenter();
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
                    damage: swingDamage,
                    poiseDamage: 0f,
                    hitStunDuration: swingHitStun,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(facingDirX, 0f),
                    canBeParried: true,
                    attackId: "OC_SWING",
                    hitPosition: targetRoot.transform.position
                );
                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Swing] 命中 {targetRoot.name}，造成 {swingDamage} 點傷害</color>");
            }
        }
    }
}