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

        [System.Serializable]
        public class BloodSeekSettings
        {
            [Header("後跳與牆壁偵測")]
            public float hopWindupDuration = 0.6f;
            public float backHopSpeed = 14f;
            public float wallCheckDistance = 0.35f;
            public float maxHopDistance = 50f;
            public LayerMask wallLayerMask = ~0;

            [Header("連斬與位移")]
            public int totalSlashes = 5;
            public float slashDashDistance = 3f;
            public float slashDashSpeed = 18f;
            public float firstSlashWindup = 0.6f;
            public float followUpSlashWindup = 0.25f;
            public float hitDuration = 0.2f;
            public float slashRecovery = 1.0f;

            [Header("傷害與判定")]
            public float slashDamage = 15f;
            public float poiseDamage = 0f;
            public float hitStunDuration = 0.2f;
            [Tooltip("判定框後緣離老卡爾中心的距離（身體半寬）；身體內側與背後不算命中")]
            public float hitBoxStart = 0.5f;
            public Vector2 hitBoxSize = new Vector2(1.875f, 2.0f);   // 最遠到 0.5 + 1.875 = 2.375
        }

        [Header("尋血可調參數")]
        [SerializeField] private BloodSeekSettings settings = new BloodSeekSettings();

        // bloodseek_slashes 動作裡各斬的判定時間與後搖起點
        private static readonly float[] SlashHitTimes = { 0.6f, 1.03f, 1.46f, 1.89f, 2.32f };
        private const float SlashRecoveryTime = 2.5f;

        private SeekPhase phase;
        private float timer;
        private float movedDistance;
        private float moveDirX;
        private int currentSlashIndex;
        private readonly HashSet<GameObject> hitTargetsThisSlash = new HashSet<GameObject>();

        public BloodSeekSettings Settings => settings;

        public BossBloodSeekState(BossController boss, BloodSeekSettings customSettings = null)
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
            Cue("bloodseek_windup", 0f, 0.6f / Mathf.Max(0.05f, settings.hopWindupDuration));

            moveDirX = ResolveFarWallDirectionX();
            ApplyFlipX(-moveDirX);

            Debug.Log($"<color=magenta>[Boss][BloodSeek P2] 尋血啟動：後跳預警 {settings.hopWindupDuration:F1}s 後跳向遠側牆邊，隨後 {settings.totalSlashes} 斬（各 {settings.slashDamage} 傷）</color>");
        }

        public override void LogicUpdate()
        {
            base.LogicUpdate();
            timer += Time.deltaTime;

            if (phase == SeekPhase.HopWindup && timer >= settings.hopWindupDuration)
            {
                phase = SeekPhase.BackHopToFarWall;
                Cue("bloodseek_hop");
                timer = 0f;
                movedDistance = 0f;
                moveDirX = ResolveFarWallDirectionX();
                ApplyFlipX(-moveDirX);
            }
            else if (phase == SeekPhase.SlashWindup && timer >= GetCurrentSlashWindup())
            {
                phase = SeekPhase.SlashActiveHit;
                Tether.Audio.GameAudio.Play(Tether.Audio.Sfx.Carl_Back, boss.transform.position);
                timer = 0f;
                movedDistance = 0f;
                hitTargetsThisSlash.Clear();
                ExecuteSlashHit();
            }
            else if (phase == SeekPhase.SlashActiveHit)
            {
                ExecuteSlashHit();
                if (timer >= settings.hitDuration)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < Mathf.Max(1, settings.totalSlashes))
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                        Cue("bloodseek_slashes", SlashRecoveryTime);
                    }
                }
            }
            else if (phase == SeekPhase.SlashRecovery && timer >= settings.slashRecovery)
            {
                CompleteState();
            }
        }

        private float GetCurrentSlashWindup()
        {
            return currentSlashIndex == 0 ? settings.firstSlashWindup : settings.followUpSlashWindup;
        }

        public override void PhysicsUpdate()
        {
            base.PhysicsUpdate();

            if (phase == SeekPhase.BackHopToFarWall)
            {
                if (IsWallAhead(moveDirX) || movedDistance >= settings.maxHopDistance)
                {
                    StartNextSlash(0);
                    return;
                }

                float desiredStep = settings.backHopSpeed * Time.fixedDeltaTime;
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
                    if (currentSlashIndex + 1 < Mathf.Max(1, settings.totalSlashes))
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                        Cue("bloodseek_slashes", SlashRecoveryTime);
                    }
                    return;
                }

                float remainingDash = Mathf.Max(0f, settings.slashDashDistance - movedDistance);
                if (remainingDash <= 0.0001f) return;

                float desiredStep = Mathf.Min(settings.slashDashSpeed * Time.fixedDeltaTime, remainingDash);
                float step = ClampStepAgainstWall(moveDirX, desiredStep);
                Vector3 nextPos = boss.transform.position + new Vector3(moveDirX * step, 0f, 0f);

                if (!IsSafePosition(nextPos))
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < Mathf.Max(1, settings.totalSlashes))
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                        Cue("bloodseek_slashes", SlashRecoveryTime);
                    }
                    return;
                }

                boss.transform.position = nextPos;
                movedDistance += step;

                if (movedDistance >= settings.slashDashDistance - 0.0001f || step <= 0.0001f)
                {
                    timer = 0f;
                    if (currentSlashIndex + 1 < Mathf.Max(1, settings.totalSlashes))
                    {
                        StartNextSlash(currentSlashIndex + 1);
                    }
                    else
                    {
                        phase = SeekPhase.SlashRecovery;
                        Cue("bloodseek_slashes", SlashRecoveryTime);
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

            // 撞牆會提早進下一斬，所以每斬都重新對時
            Cue("bloodseek_slashes", Mathf.Max(0f, SlashHitTimes[Mathf.Min(index, SlashHitTimes.Length - 1)] - GetCurrentSlashWindup()));
            Tether.Audio.CombatAudio.Tell(GetCurrentSlashWindup(), boss.transform.position);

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
            if (boss.StateMachine.CurrentState == this)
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
            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, dir, settings.wallCheckDistance, settings.wallLayerMask);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;
                if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;
                // 角色站地用的碰撞框沒有標籤，也不能當成牆
                if (col.gameObject.layer == Tether.Visual.CharacterHurtbox.IgnoreRaycastLayer) continue;
                return true;
            }
            return false;
        }

        private float ClampStepAgainstWall(float dirX, float desiredStep)
        {
            if (desiredStep <= 0f) return 0f;

            Vector2 origin = boss.transform.position;
            Vector2 dir = new Vector2(Mathf.Sign(dirX), 0f);
            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, dir, desiredStep + settings.wallCheckDistance, settings.wallLayerMask);

            float allowed = desiredStep;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;
                if (col.CompareTag("Player") || col.CompareTag("Partner")) continue;
                // 角色站地用的碰撞框沒有標籤，也不能當成牆
                if (col.gameObject.layer == Tether.Visual.CharacterHurtbox.IgnoreRaycastLayer) continue;

                float maxSafe = Mathf.Max(0f, hits[i].distance - settings.wallCheckDistance);
                if (maxSafe < allowed)
                {
                    allowed = maxSafe;
                }
            }
            return allowed;
        }

        private void ExecuteSlashHit()
        {
            Vector2 center = (Vector2)boss.transform.position + new Vector2(moveDirX * (settings.hitBoxStart + settings.hitBoxSize.x * 0.5f), 0f);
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
                    hitDirection: new Vector2(moveDirX, 0f),
                    canBeParried: true,
                    attackId: $"BOSS_BLOODSEEK_{currentSlashIndex + 1}",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                Debug.Log($"<color=red>[Boss][BloodSeek 第 {currentSlashIndex + 1} 斬] 命中 {targetRoot.name}，造成 {settings.slashDamage} 傷害</color>");
            }
        }
    }
}