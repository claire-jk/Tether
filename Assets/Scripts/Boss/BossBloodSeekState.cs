using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossBloodSeekState : BossState
    {
        private enum SeekPhase
        {
            HopWindup,
            BackHopToFarWall,
            SlashWindup,
            SlashActiveHit,
            SlashRecovery
        }

        private readonly float hopWindupDuration = 0.6f;
        private readonly float backHopSpeed = 14f;
        private readonly int totalSlashes = 5;
        private readonly float slashDashDistance = 3f;
        private readonly float slashDashSpeed = 18f;
        private readonly float firstSlashWindup = 0.6f;
        private readonly float followUpSlashWindup = 0.25f;
        private readonly float hitDuration = 0.2f;
        private readonly float slashRecovery = 1.0f;
        private readonly float slashDamage = 15f;
        private readonly float wallCheckDistance = 0.35f;
        private readonly float maxHopDistance = 50f;
        private readonly LayerMask wallLayerMask = ~0;
        private readonly Vector2 hitBoxSize = new Vector2(2.5f, 2.0f);

        private SeekPhase phase;
        private float timer;
        private float movedDistance;
        private float moveDirX;
        private int currentSlashIndex;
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
            phase = SeekPhase.HopWindup;
            timer = 0f;
            movedDistance = 0f;

            moveDirX = ResolveFarWallDirectionX();
            ApplyFlipX(-moveDirX);

            Debug.Log($"<color=magenta>[Boss][BloodSeek P2] 尋血啟動：後跳預警 {hopWindupDuration:F1}s 後跳向遠側牆邊，隨後 {totalSlashes} 斬（各 {slashDamage} 傷）</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SeekPhase.HopWindup && timer >= hopWindupDuration)
            {
                phase = SeekPhase.BackHopToFarWall;
                timer = 0f;
                movedDistance = 0f;
                moveDirX = ResolveFarWallDirectionX();
                ApplyFlipX(-moveDirX);
            }
            else if (phase == SeekPhase.SlashWindup && timer >= GetCurrentSlashWindup())
            {
                phase = SeekPhase.SlashActiveHit;
                timer = 0f;
                movedDistance = 0f;
                hitTargetsThisSlash.Clear();
                ExecuteSlashHit();
            }
            else if (phase == SeekPhase.SlashActiveHit)
            {
                ExecuteSlashHit();
                if (timer >= hitDuration)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < totalSlashes)
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                    }
                }
            }
            else if (phase == SeekPhase.SlashRecovery && timer >= slashRecovery)
            {
                CompleteState();
            }
        }

        private float GetCurrentSlashWindup()
        {
            return currentSlashIndex == 0 ? firstSlashWindup : followUpSlashWindup;
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase == SeekPhase.BackHopToFarWall)
            {
                if (IsWallAhead(moveDirX) || movedDistance >= maxHopDistance)
                {
                    StartNextSlash(0);
                    return;
                }

                float desiredStep = backHopSpeed * Time.fixedDeltaTime;
                float step = ClampStepAgainstWall(moveDirX, desiredStep);
                Vector3 nextPos = boss.transform.position + new Vector3(moveDirX * step, 0f, 0f);

                if (!IsSafePosition(nextPos))
                {
                    StartNextSlash(0);
                    return;
                }

                boss.transform.position = nextPos;
                movedDistance += step;

                if (step <= 0.0001f || IsWallAhead(moveDirX))
                {
                    StartNextSlash(0);
                }
            }
            else if (phase == SeekPhase.SlashActiveHit)
            {
                if (IsWallAhead(moveDirX))
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < totalSlashes)
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                    }
                    return;
                }

                float remainingDash = Mathf.Max(0f, slashDashDistance - movedDistance);
                if (remainingDash <= 0.0001f) return;

                float desiredStep = Mathf.Min(slashDashSpeed * Time.fixedDeltaTime, remainingDash);
                float step = ClampStepAgainstWall(moveDirX, desiredStep);
                Vector3 nextPos = boss.transform.position + new Vector3(moveDirX * step, 0f, 0f);

                if (!IsSafePosition(nextPos))
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < totalSlashes)
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                    }
                    return;
                }

                boss.transform.position = nextPos;
                movedDistance += step;

                if (movedDistance >= slashDashDistance - 0.0001f || step <= 0.0001f)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < totalSlashes)
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                    }
                }
            }
        }

        private void StartNextSlash(int index)
        {
            currentSlashIndex = index;
            phase = SeekPhase.SlashWindup;
            timer = 0f;
            movedDistance = 0f;
            hitTargetsThisSlash.Clear();

            if (index == 0)
            {
                moveDirX = ResolveDirXTowardPlayerOrFacing();
                ApplyFlipX(moveDirX);
            }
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

        private static bool IsSafePosition(Vector3 pos)
        {
            return float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z) && Mathf.Abs(pos.y) < 10000f;
        }

        private float ResolveFarWallDirectionX()
        {
            if (boss.PlayerTransform != null)
            {
                float dxFromPlayer = boss.transform.position.x - boss.PlayerTransform.position.x;
                if (Mathf.Abs(dxFromPlayer) > 0.01f)
                {
                    return Mathf.Sign(dxFromPlayer);
                }
            }
            return -boss.GetFacingSignX();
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
            Vector2 center = (Vector2)boss.transform.position + new Vector2(moveDirX * (hitBoxSize.x * 0.45f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, hitBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null || !damageable.IsAlive) continue;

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