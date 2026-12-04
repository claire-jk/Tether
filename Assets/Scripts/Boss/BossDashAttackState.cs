using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossDashAttackState : BossState
    {
        private enum ChargePhase
        {
            Telegraph,  // 預警 0.6 秒紅光
            Dashing,    // 衝刺 6 unit（15 * 0.4 = 6）
            Recovery    // 後搖收招
        }

        private readonly float telegraphDuration = 0.6f; // 預警 0.6 秒紅光
        private readonly float dashDistance = 6f;        // 衝刺 6 unit
        private readonly float dashSpeed = 15f;          // 衝刺速度 15 unit/s -> 0.4s 剛好 6 unit
        private readonly float dashDamage = 15f;         // 傷害 15
        private readonly float recoveryDuration = 0.25f; // 後搖時間
        private readonly Vector2 hitBoxSize = new Vector2(2.2f, 1.8f);

        private ChargePhase currentPhase;
        private float phaseTimer;
        private float movedDistance;
        private Vector2 dashDirection;
        private Color originalSpriteColor;
        private bool hasSavedColor;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public BossDashAttackState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            currentPhase = ChargePhase.Telegraph;
            phaseTimer = 0f;
            movedDistance = 0f;
            hasSavedColor = false;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);

            float dirX = ResolveTargetDirectionX();
            dashDirection = new Vector2(dirX, 0f);
            ApplyFacingFlip(dirX);

            if (boss.SpriteRenderer != null)
            {
                originalSpriteColor = boss.SpriteRenderer.color;
                hasSavedColor = true;
                boss.SpriteRenderer.color = new Color(1f, 0.2f, 0.2f, 1f);
            }

            Debug.Log($"<color=red>[Boss][OC_Charge] 紅光預警開始 ({telegraphDuration:F1}s)，衝刺 {dashDistance:F1} unit，後搖 {recoveryDuration:F2}s，傷害 {dashDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == ChargePhase.Telegraph && phaseTimer >= telegraphDuration)
            {
                currentPhase = ChargePhase.Dashing;
                phaseTimer = 0f;
                movedDistance = 0f;
                RestoreSpriteColor();
                Debug.Log($"<color=red>[Boss][OC_Charge] 開始衝刺 {dashDistance:F1} unit！</color>");
            }
            else if (currentPhase == ChargePhase.Recovery && phaseTimer >= recoveryDuration)
            {
                boss.NotifyAttackCompleted(this);
                if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
                {
                    boss.StateMachine.ChangeState(boss.IdleState);
                }
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (currentPhase != ChargePhase.Dashing) return;

            float remainingDistance = Mathf.Max(0f, dashDistance - movedDistance);
            float stepDist = Mathf.Min(dashSpeed * Time.fixedDeltaTime, remainingDistance);

            boss.transform.position += new Vector3(dashDirection.x * stepDist, 0f, 0f);
            movedDistance += stepDist;

            PerformDashHitCheck();

            if (movedDistance >= dashDistance - 0.0001f)
            {
                currentPhase = ChargePhase.Recovery;
                phaseTimer = 0f;
            }
        }

        public override void Exit()
        {
            base.Exit();
            RestoreSpriteColor();
            boss.SetFacingLocked(false);
        }

        private float ResolveTargetDirectionX()
        {
            if (boss.PlayerTransform != null)
            {
                float dx = boss.PlayerTransform.position.x - boss.transform.position.x;
                if (Mathf.Abs(dx) > 0.01f)
                {
                    return Mathf.Sign(dx);
                }
            }

            return boss.GetFacingSignX();
        }

        private void ApplyFacingFlip(float dirX)
        {
            if (boss.SpriteRenderer != null && Mathf.Abs(dirX) > 0.01f)
            {
                boss.SpriteRenderer.flipX = dirX > 0f;
            }
        }

        private void RestoreSpriteColor()
        {
            if (hasSavedColor && boss.SpriteRenderer != null)
            {
                boss.SpriteRenderer.color = originalSpriteColor;
            }
        }

        private void PerformDashHitCheck()
        {
            Vector2 center = (Vector2)boss.transform.position + new Vector2(dashDirection.x * (hitBoxSize.x * 0.4f), 0f);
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
                    damage: dashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: dashDirection,
                    canBeParried: true,
                    attackId: "OC_CHARGE",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Charge] 透過 CombatHitUtility 命中 {targetRoot.name}，造成 {dashDamage} 點傷害</color>");
            }
        }
    }
}