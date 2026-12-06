using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossButcherState : BossState
    {
        private enum SlashPhase
        {
            Windup,
            ActiveHit,
            Recovery
        }

        private readonly int totalSlashes = 3;
        private readonly float slashDashDistance = 2f;
        private readonly float slashDashSpeed = 14f;
        private readonly float firstSlashWindup = 0.6f;
        private readonly float followUpSlashWindup = 0.3f;
        private readonly float hitDuration = 0.2f;
        private readonly float recoveryDuration = 1.0f;
        private readonly float slashDamage = 15f;
        private readonly Vector2 hitBoxSize = new Vector2(2.5f, 2.0f);

        private int currentSlashIndex;
        private SlashPhase phase;
        private float timer;
        private float movedInCurrentSlash;
        private float slashDirX;
        private readonly HashSet<GameObject> hitTargetsThisSlash = new HashSet<GameObject>();

        public BossButcherState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            currentSlashIndex = 0;
            boss.SetFacingLocked(true);
            BeginSlash(0);
            Debug.Log($"<color=orange>[Boss][Butcher] 屠夫擊啟動（共 {totalSlashes} 斬，單斬傷害 {slashDamage}，範圍 {hitBoxSize.x}x{hitBoxSize.y}）</color>");
        }

        private void BeginSlash(int index)
        {
            currentSlashIndex = index;
            phase = SlashPhase.Windup;
            timer = 0f;
            movedInCurrentSlash = 0f;
            hitTargetsThisSlash.Clear();

            if (index == 0)
            {
                slashDirX = ResolveDirXTowardPlayerOrFacing();
                ApplyFlipX(slashDirX);
            }
        }

        private float GetCurrentWindupDuration()
        {
            return currentSlashIndex == 0 ? firstSlashWindup : followUpSlashWindup;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SlashPhase.Windup && timer >= GetCurrentWindupDuration())
            {
                phase = SlashPhase.ActiveHit;
                timer = 0f;
                movedInCurrentSlash = 0f;
                hitTargetsThisSlash.Clear();
                ExecuteSlashHit();
            }
            else if (phase == SlashPhase.ActiveHit)
            {
                ExecuteSlashHit();
                if (timer >= hitDuration)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < totalSlashes)
                    {
                        BeginSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SlashPhase.Recovery;
                    }
                }
            }
            else if (phase == SlashPhase.Recovery && timer >= recoveryDuration)
            {
                CompleteState();
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase != SlashPhase.ActiveHit) return;

            float remaining = Mathf.Max(0f, slashDashDistance - movedInCurrentSlash);
            if (remaining <= 0.0001f) return;

            float step = Mathf.Min(slashDashSpeed * Time.fixedDeltaTime, remaining);
            Vector3 nextPos = boss.transform.position + new Vector3(slashDirX * step, 0f, 0f);
            if (!IsSafePosition(nextPos)) return;

            boss.transform.position = nextPos;
            movedInCurrentSlash += step;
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

        private void ExecuteSlashHit()
        {
            Vector2 center = (Vector2)boss.transform.position + new Vector2(slashDirX * (hitBoxSize.x * 0.45f), 0f);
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
                    hitDirection: new Vector2(slashDirX, 0f),
                    canBeParried: true,
                    attackId: $"BOSS_BUTCHER_{currentSlashIndex + 1}",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Butcher 第 {currentSlashIndex + 1} 斬] 命中 {targetRoot.name}，造成 {slashDamage} 傷害</color>");
            }
        }
    }
}