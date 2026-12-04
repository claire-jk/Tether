using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBloodSeekState : BossState
    {
        private enum SeekPhase
        {
            BackHop,
            SlashWindup,
            SlashDashing,
            SlashRecovery
        }

        private readonly float backHopDistance = 3f;
        private readonly float backHopSpeed = 12f;
        private readonly int totalSlashes = 5;
        private readonly float slashDashDistance = 3f;
        private readonly float slashDashSpeed = 18f;
        private readonly float slashWindup = 0.16f;
        private readonly float slashRecovery = 0.16f;
        private readonly float slashDamage = 18f;
        private readonly float wallCheckDistance = 0.35f;
        private readonly LayerMask wallLayerMask = ~0;
        private readonly Vector2 hitBoxSize = new Vector2(2.8f, 1.8f);

        private SeekPhase phase;
        private float timer;
        private float movedDistance;
        private float moveDirX;
        private int currentSlashIndex;
        private bool hitExecutedThisSlash;
        private readonly HashSet<GameObject> hitTargetsThisSlash = new HashSet<GameObject>();

        public BossBloodSeekState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();

            if (!boss.IsPhase2)
            {
                Debug.LogWarning("[Boss][BloodSeek] 尋血為第二階段招式，目前非二階段，改回 Idle");
                boss.StateMachine.ChangeState(boss.IdleState);
                return;
            }

            boss.SetFacingLocked(true);
            currentSlashIndex = 0;
            phase = SeekPhase.BackHop;
            timer = 0f;
            movedDistance = 0f;

            float faceDir = ResolveDirXTowardPlayerOrFacing();
            ApplyFlipX(faceDir);
            moveDirX = -faceDir; // 後跳往面向的反方向

            Debug.Log($"<color=magenta>[Boss][BloodSeek P2] 尋血啟動：後跳 {backHopDistance:F1} unit -> {totalSlashes} 斬（各 {slashDashDistance:F1} unit，撞牆停位移）</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SeekPhase.SlashWindup && timer >= slashWindup)
            {
                phase = SeekPhase.SlashDashing;
                timer = 0f;
                movedDistance = 0f;
                hitExecutedThisSlash = false;
                hitTargetsThisSlash.Clear();

                moveDirX = ResolveDirXTowardPlayerOrFacing();
                ApplyFlipX(moveDirX);
                ExecuteSlashHit();
            }
            else if (phase == SeekPhase.SlashRecovery && timer >= slashRecovery)
            {
                if (currentSlashIndex + 1 < totalSlashes)
                {
                    StartNextSlash(currentSlashIndex + 1);
                }
                else
                {
                    CompleteState();
                }
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase == SeekPhase.BackHop)
            {
                if (IsWallAhead(moveDirX))
                {
                    StartNextSlash(0);
                    return;
                }

                float remainingHop = Mathf.Max(0f, backHopDistance - movedDistance);
                float step = Mathf.Min(backHopSpeed * Time.fixedDeltaTime, remainingHop);
                step = ClampStepAgainstWall(moveDirX, step);

                boss.transform.position += new Vector3(moveDirX * step, 0f, 0f);
                movedDistance += step;

                if (movedDistance >= backHopDistance - 0.0001f || step <= 0.0001f)
                {
                    StartNextSlash(0);
                }
            }
            else if (phase == SeekPhase.SlashDashing)
            {
                if (!hitExecutedThisSlash)
                {
                    ExecuteSlashHit();
                }

                if (IsWallAhead(moveDirX))
                {
                    phase = SeekPhase.SlashRecovery;
                    timer = 0f;
                    return;
                }

                float remainingDash = Mathf.Max(0f, slashDashDistance - movedDistance);
                float step = Mathf.Min(slashDashSpeed * Time.fixedDeltaTime, remainingDash);
                step = ClampStepAgainstWall(moveDirX, step);

                boss.transform.position += new Vector3(moveDirX * step, 0f, 0f);
                movedDistance += step;

                if (movedDistance >= slashDashDistance - 0.0001f || step <= 0.0001f)
                {
                    phase = SeekPhase.SlashRecovery;
                    timer = 0f;
                }
            }
        }

        private void StartNextSlash(int index)
        {
            currentSlashIndex = index;
            phase = SeekPhase.SlashWindup;
            timer = 0f;
            movedDistance = 0f;
            hitExecutedThisSlash = false;
            hitTargetsThisSlash.Clear();

            float faceDir = ResolveDirXTowardPlayerOrFacing();
            ApplyFlipX(faceDir);
        }

        public override void Exit()
        {
            base.Exit();
            boss.SetFacingLocked(false);
        }

        private void CompleteState()
        {
            boss.NotifyAttackCompleted(this);
            if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
            {
                boss.StateMachine.ChangeState(boss.IdleState);
            }
        }

        private float ResolveDirXTowardPlayerOrFacing()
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

        private void ApplyFlipX(float dirX)
        {
            if (boss.SpriteRenderer != null && Mathf.Abs(dirX) > 0.01f)
            {
                boss.SpriteRenderer.flipX = dirX > 0f;
            }
        }

        private bool IsWallAhead(float dirX)
        {
            Vector2 origin = boss.transform.position;
            Vector2 dir = new Vector2(Mathf.Sign(dirX), 0f);
            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, dir, wallCheckDistance, wallLayerMask);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;
                if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;
                return true;
            }
            return false;
        }

        private float ClampStepAgainstWall(float dirX, float desiredStep)
        {
            if (desiredStep <= 0f) return 0f;

            Vector2 origin = boss.transform.position;
            Vector2 dir = new Vector2(Mathf.Sign(dirX), 0f);
            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, dir, desiredStep + wallCheckDistance, wallLayerMask);

            float allowed = desiredStep;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;
                if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;

                float maxSafe = Mathf.Max(0f, hits[i].distance - wallCheckDistance);
                if (maxSafe < allowed)
                {
                    allowed = maxSafe;
                }
            }
            return allowed;
        }

        private void ExecuteSlashHit()
        {
            hitExecutedThisSlash = true;
            Vector2 center = (Vector2)boss.transform.position + new Vector2(moveDirX * (hitBoxSize.x * 0.45f), 0f);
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
                if (hitTargetsThisSlash.Contains(targetRoot)) continue;

                hitTargetsThisSlash.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: slashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: 0.2f,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(moveDirX, 0f),
                    canBeParried: true,
                    attackId: $"BOSS_BLOODSEEK_{currentSlashIndex + 1}",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][BloodSeek 第 {currentSlashIndex + 1} 斬] 命中 {targetRoot.name}，造成 {slashDamage} 傷害</color>");
            }
        }
    }
}