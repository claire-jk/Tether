using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossDashAttackState : BossState
    {
        private enum ChargePhase
        {
            Telegraph,  // 預警紅光
            Dashing     // 衝刺判定（無後搖）
        }

        [System.Serializable]
        public class DashAttackSettings
        {
            [Header("預警與衝刺節奏")]
            public float telegraphDuration = 0.6f;
            public float activeDuration = 0.5f;
            public float dashDistance = 6f;
            public float dashSpeed = 15f;
            public Color telegraphColor = new Color(1f, 0.2f, 0.2f, 1f);

            [Header("傷害與判定")]
            public float dashDamage = 15f;
            public float poiseDamage = 0f;
            public float hitStunDuration = 0.2f;
            public Vector2 hitBoxSize = new Vector2(2.2f, 1.8f);
        }

        [Header("衝刺攻擊可調參數")]
        [SerializeField] private DashAttackSettings settings = new DashAttackSettings();

        private ChargePhase currentPhase;
        private float phaseTimer;
        private float movedDistance;
        private Vector2 dashDirection;
        private Color originalSpriteColor;
        private bool hasSavedColor;
        private readonly HashSet<GameObject> damagedTargets = new HashSet<GameObject>();

        public DashAttackSettings Settings => settings;

        public BossDashAttackState(BossController boss, DashAttackSettings customSettings = null)
            : base(boss, BossStateType.Attack)
        {
            if (customSettings != null)
            {
                settings = customSettings;
            }
        }

        public override void Enter()
        {
            base.Enter();
            currentPhase = ChargePhase.Telegraph;
            phaseTimer = 0f;
            movedDistance = 0f;
            hasSavedColor = false;
            damagedTargets.Clear();

            boss.SetFacingLocked(true);
            Cue("charge_windup", 0f, 0.6f / Mathf.Max(0.05f, settings.telegraphDuration));

            float dirX = ResolveTargetDirectionX();
            dashDirection = new Vector2(dirX, 0f);
            ApplyFacingFlip(dirX);

            if (boss.SpriteRenderer != null)
            {
                originalSpriteColor = boss.SpriteRenderer.color;
                hasSavedColor = true;
                boss.SpriteRenderer.color = settings.telegraphColor;
            }

            Debug.Log($"<color=red>[Boss][OC_Charge] 紅光預警開始 ({settings.telegraphDuration:F1}s)，貼地衝刺上限 {settings.dashDistance:F1} unit（判定最長 {settings.activeDuration:F1}s），無後搖，傷害 {settings.dashDamage}</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            phaseTimer += Time.deltaTime;

            if (currentPhase == ChargePhase.Telegraph && phaseTimer >= settings.telegraphDuration)
            {
                currentPhase = ChargePhase.Dashing;
                Cue("charge_dash", 0f, 0.5f / Mathf.Max(0.05f, settings.dashDistance / Mathf.Max(0.1f, settings.dashSpeed)));
                phaseTimer = 0f;
                movedDistance = 0f;
                RestoreSpriteColor();
                Debug.Log($"<color=red>[Boss][OC_Charge] 開始衝刺判定（上限 {settings.dashDistance:F1} unit / {settings.activeDuration:F1}s）！</color>");
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (currentPhase != ChargePhase.Dashing) return;

            float remainingDistance = Mathf.Max(0f, settings.dashDistance - movedDistance);
            float stepDist = Mathf.Min(settings.dashSpeed * Time.fixedDeltaTime, remainingDistance);

            boss.transform.position += new Vector3(dashDirection.x * stepDist, 0f, 0f);
            movedDistance += stepDist;

            PerformDashHitCheck();

            if (movedDistance >= settings.dashDistance - 0.0001f || phaseTimer >= settings.activeDuration)
            {
                FinishChargeWithoutRecovery();
            }
        }

        private void FinishChargeWithoutRecovery()
        {
            RestoreSpriteColor();
            boss.NotifyAttackCompleted(this);
            if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
            {
                boss.StateMachine.ChangeState(boss.IdleState);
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
            Vector2 center = (Vector2)boss.transform.position + new Vector2(dashDirection.x * (settings.hitBoxSize.x * 0.4f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, settings.hitBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out IDamageable damageable))
                    continue;
                if (damagedTargets.Contains(targetRoot)) continue;

                damagedTargets.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: settings.dashDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.hitStunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: dashDirection,
                    canBeParried: true,
                    attackId: "OC_CHARGE",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][OC_Charge] 透過 CombatHitUtility 命中 {targetRoot.name}，造成 {settings.dashDamage} 點傷害</color>");
            }
        }
    }
}