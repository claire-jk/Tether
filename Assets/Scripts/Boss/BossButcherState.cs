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

        [System.Serializable]
        public class ButcherSettings
        {
            [Header("連斬與位移")]
            public int totalSlashes = 3;
            public float slashDashDistance = 2f;
            public float slashDashSpeed = 14f;

            [Header("節奏時間（秒）")]
            public float firstSlashWindup = 0.6f;
            public float followUpSlashWindup = 0.3f;
            public float hitDuration = 0.2f;
            public float recoveryDuration = 1.0f;

            [Header("傷害與判定")]
            public float slashDamage = 15f;
            public float poiseDamage = 0f;
            public float hitStunDuration = 0.2f;
            [Tooltip("判定框後緣離老卡爾中心的距離（身體半寬）；身體內側與背後不算命中")]
            public float hitBoxStart = 0.5f;
            public Vector2 hitBoxSize = new Vector2(1.875f, 2.0f);   // 最遠到 0.5 + 1.875 = 2.375
        }

        [Header("屠夫擊可調參數")]
        [SerializeField] private ButcherSettings settings = new ButcherSettings();

        private int currentSlashIndex;
        private SlashPhase phase;
        private float timer;
        private float movedInCurrentSlash;
        private float slashDirX;
        private readonly HashSet<GameObject> hitTargetsThisSlash = new HashSet<GameObject>();

        public ButcherSettings Settings => settings;

        public BossButcherState(BossController boss, ButcherSettings customSettings = null)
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
            currentSlashIndex = 0;
            boss.SetFacingLocked(true);
            BeginSlash(0);
            Debug.Log($"<color=orange>[Boss][Butcher] 屠夫擊啟動（共 {settings.totalSlashes} 斬，單斬傷害 {settings.slashDamage}，範圍 {settings.hitBoxSize.x}x{settings.hitBoxSize.y}）</color>");
        }

        private void BeginSlash(int index)
        {
            currentSlashIndex = index;
            phase = SlashPhase.Windup;
            timer = 0f;
            movedInCurrentSlash = 0f;
            hitTargetsThisSlash.Clear();

            // butcher 動作的判定在 0.6 秒起、每 0.5 秒一斬
            Cue("butcher", Mathf.Max(0f, 0.6f + 0.5f * index - GetCurrentWindupDuration()));
            Tether.Audio.CombatAudio.Tell(GetCurrentWindupDuration(), boss.transform.position);

            if (index == 0)
            {
                slashDirX = ResolveDirXTowardPlayerOrFacing();
                ApplyFlipX(slashDirX);
            }
        }

        private float GetCurrentWindupDuration()
        {
            return currentSlashIndex == 0 ? settings.firstSlashWindup : settings.followUpSlashWindup;
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SlashPhase.Windup && timer >= GetCurrentWindupDuration())
            {
                phase = SlashPhase.ActiveHit;
                Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Carl_Back, boss.transform.position);
                timer = 0f;
                movedInCurrentSlash = 0f;
                hitTargetsThisSlash.Clear();
                ExecuteSlashHit();
            }
            else if (phase == SlashPhase.ActiveHit)
            {
                ExecuteSlashHit();
                if (timer >= settings.hitDuration)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < Mathf.Max(1, settings.totalSlashes))
                    {
                        BeginSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SlashPhase.Recovery;
                    }
                }
            }
            else if (phase == SlashPhase.Recovery && timer >= settings.recoveryDuration)
            {
                CompleteState();
            }
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase != SlashPhase.ActiveHit) return;

            float remaining = Mathf.Max(0f, settings.slashDashDistance - movedInCurrentSlash);
            if (remaining <= 0.0001f) return;

            float step = Mathf.Min(settings.slashDashSpeed * Time.fixedDeltaTime, remaining);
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
            if (boss.StateMachine.CurrentState == this)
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
            Vector2 center = (Vector2)boss.transform.position + new Vector2(slashDirX * (settings.hitBoxStart + settings.hitBoxSize.x * 0.5f), 0f);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, settings.hitBoxSize, 0f);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out IDamageable damageable))
                    continue;
                if (hitTargetsThisSlash.Contains(targetRoot)) continue;

                hitTargetsThisSlash.Add(targetRoot);
                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: settings.slashDamage,
                    poiseDamage: settings.poiseDamage,
                    hitStunDuration: settings.hitStunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(slashDirX, 0f),
                    canBeParried: true,
                    attackId: $"BOSS_BUTCHER_{currentSlashIndex + 1}",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][Butcher 第 {currentSlashIndex + 1} 斬] 命中 {targetRoot.name}，造成 {settings.slashDamage} 傷害</color>");
            }
        }
    }
}