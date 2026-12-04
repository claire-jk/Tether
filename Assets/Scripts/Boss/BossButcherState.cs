using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class BossButcherState : BossState
    {
        private enum SlashPhase
        {
            Windup,
            Dashing,
            Recovery
        }

        private readonly int totalSlashes = 3;
        private readonly float slashDashDistance = 2f;
        private readonly float slashDashSpeed = 14f;
        private readonly float windupDuration = 0.25f;
        private readonly float recoveryDuration = 0.25f;
        private readonly float slashDamage = 20f;
        private readonly Vector2 hitBoxSize = new Vector2(2.6f, 1.8f);

        private int currentSlashIndex;
        private SlashPhase phase;
        private float timer;
        private float movedInCurrentSlash;
        private float slashDirX;
        private bool hitExecutedThisSlash;
        private readonly HashSet<GameObject> hitTargetsThisSlash = new HashSet<GameObject>();

        public BossButcherState(BossController boss) : base(boss, BossStateType.Attack) { }

        public override void Enter()
        {
            base.Enter();
            currentSlashIndex = 0;
            boss.SetFacingLocked(true);
            BeginSlash(0);
            Debug.Log($"<color=orange>[Boss][Butcher] 屠夫擊啟動（共 {totalSlashes} 斬，每斬位移 {slashDashDistance:F1} unit）</color>");
        }

        private void BeginSlash(int index)
        {
            currentSlashIndex = index;
            phase = SlashPhase.Windup;
            timer = 0f;
            movedInCurrentSlash = 0f;
            hitExecutedThisSlash = false;
            hitTargetsThisSlash.Clear();

            slashDirX = ResolveDirXTowardPlayerOrFacing();
            ApplyFlipX(slashDirX);
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SlashPhase.Windup && timer >= windupDuration)
            {
                phase = SlashPhase.Dashing;
                timer = 0f;
                movedInCurrentSlash = 0f;
                hitExecutedThisSlash = false;
                ExecuteSlashHit();
            }
            else if (phase == SlashPhase.Recovery && timer >= recoveryDuration)
            {
                if (currentSlashIndex + 1 < totalSlashes)
                {
                    BeginSlash(currentSlashIndex + 1);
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

            if (phase != SlashPhase.Dashing) return;

            float remaining = Mathf.Max(0f, slashDashDistance - movedInCurrentSlash);
            float step = Mathf.Min(slashDashSpeed * Time.fixedDeltaTime, remaining);

            boss.transform.position += new Vector3(slashDirX * step, 0f, 0f);
            movedInCurrentSlash += step;

            if (!hitExecutedThisSlash)
            {
                ExecuteSlashHit();
            }

            if (movedInCurrentSlash >= slashDashDistance - 0.0001f)
            {
                phase = SlashPhase.Recovery;
                timer = 0f;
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
            hitExecutedThisSlash = true;
            Vector2 center = (Vector2)boss.transform.position + new Vector2(slashDirX * (hitBoxSize.x * 0.45f), 0f);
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