using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBoltState : BossState
    {
        private enum BoltPhase
        {
            Charging,   // 蓄力 0.3 秒
            Active,     // 判定 0.5 秒
            Recovery    // 後搖 0.25 秒
        }

        private readonly float chargeDuration = 0.3f;      // 蓄力 0.3 秒
        private readonly float activeDuration = 0.5f;      // 判定 0.5 秒
        private readonly float recoveryDuration = 0.25f;    // 後搖 0.25 秒
        private readonly float boltDamage = 25f;           // 傷害 25
        private readonly float boltHitStun = 0.2f;         // 受擊硬直 0.2 秒
        private readonly Vector2 hitBoxSize = new Vector2(3f, 2f); // 前方 3x2

        private BoltPhase currentPhase;
        private float phaseTimer;
        private float facingDirX = 1f;
        private bool chainToBackhandOnComplete;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossBoltState(BossController boss) : base(boss, BossStateType.Attack) { }

        public void SetChainToBackhand(bool chain)
        {
            chainToBackhandOnComplete = chain;
        }

        public override void Enter()
        {
            base.Enter();
            currentPhase = BoltPhase.Charging;
            phaseTimer = 0f;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);
            facingDirX = ResolveFacingDirectionX();

            Debug.Log($"<color=cyan>[Boss][OC_Bolt] 蓄力開始 ({chargeDuration:F1}s)，判定 {activeDuration:F1}s，後搖 {recoveryDuration:F2}s，前方 3x2，傷害 {boltDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == BoltPhase.Charging && phaseTimer >= chargeDuration)
            {
                currentPhase = BoltPhase.Active;
                phaseTimer = 0f;
                Debug.Log($"<color=cyan>[Boss][OC_Bolt] 進入判定階段 ({activeDuration:F1}s)，中心 {GetBoltBoxCenter()}，範圍 3x2</color>");
                PerformBoltHitCheck();
            }
            else if (currentPhase == BoltPhase.Active)
            {
                PerformBoltHitCheck();
                if (phaseTimer >= activeDuration)
                {
                    currentPhase = BoltPhase.Recovery;
                    phaseTimer = 0f;
                }
            }
            else if (currentPhase == BoltPhase.Recovery && phaseTimer >= recoveryDuration)
            {
                bool shouldChainBackhand = chainToBackhandOnComplete;
                chainToBackhandOnComplete = false;

                if (shouldChainBackhand && boss.IsAlive && !boss.IsInBreakdown && !boss.HasPendingPhaseTransition && !boss.IsInvulnerable)
                {
                    boss.ChainIntoBackhandFromOpeningCombo();
                }
                else
                {
                    boss.NotifyAttackCompleted(this);
                    if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                    {
                        boss.StateMachine.ChangeState(boss.IdleState);
                    }
                }
            }
        }

        public override void Exit()
        {
            base.Exit();
            chainToBackhandOnComplete = false;
            boss.SetFacingLocked(false);
        }

        private float ResolveFacingDirectionX()
        {
            if (boss.PlayerTransform != null)
            {
                float dx = boss.PlayerTransform.position.x - boss.transform.position.x;
                if (Mathf.Abs(dx) > 0.01f)
                {
                    float sign = Mathf.Sign(dx);
                    if (boss.SpriteRenderer != null)
                    {
                        boss.SpriteRenderer.flipX = sign > 0f;
                    }
                    return sign;
                }
            }

            return boss.GetFacingSignX();
        }

        private Vector2 GetBoltBoxCenter()
        {
            return (Vector2)boss.transform.position + new Vector2(facingDirX * (hitBoxSize.x * 0.5f), 0f);
        }

        private void PerformBoltHitCheck()
        {
            Vector2 center = GetBoltBoxCenter();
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
                    damage: boltDamage,
                    poiseDamage: 0f,
                    hitStunDuration: boltHitStun,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(facingDirX, 0f),
                    canBeParried: true,
                    attackId: "OC_BOLT",
                    hitPosition: targetRoot.transform.position
                );
                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Bolt] 命中 {targetRoot.name}，造成 {boltDamage} 點傷害</color>");
            }
        }
    }
}