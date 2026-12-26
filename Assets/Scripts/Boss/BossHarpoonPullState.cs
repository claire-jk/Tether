using UnityEngine;

namespace Tether.Boss
{
    public class BossHarpoonPullState : BossState
    {
        private enum HarpoonPhase
        {
            Aiming,         // 瞄準 0.8 秒（最後 0.2 秒鎖定方向）
            HookFlying,     // 勾爪飛行中
            PullingTarget,  // 物理拉扯目標（15 unit/s，停在前方 1.5 unit，不可穿牆）
            SlashAndStun,   // 拉到位後斬擊（20 傷害）＋暈眩（0.8 秒）
            MissRecovery,   // 未命中後搖（1 秒）
            Finished
        }

        private float aimDuration = 0.8f;
        private float lockRemainingDuration = 0.2f; // 最後 0.2 秒鎖定方向
        private float hookSpeed = 20f;
        private float hookWidth = 0.5f;
        private float hookRange = 20f;

        private float pullSpeed = 15f;
        private float stopDistanceInFront = 1.5f;
        private float slashDamage = 20f;
        private float stunDuration = 0.8f;
        private float missRecoveryDuration = 1.0f;
        private float slashHitRadius = 2.2f;
        private float wallCheckPadding = 0.25f;
        private LayerMask collisionMask = ~0;

        private HarpoonPhase phase;
        private float timer;
        private Vector2 aimDirection = Vector2.right;
        private GameObject hookedTarget;
        private Rigidbody2D hookedRb;
        private Vector2 slashHitPosition;
        private bool slashApplied;
        private HookShot activeHook;
        private HookRopeVisual hookVisual;
        private HookAimLine aimLine;
        private SwitchManager cachedSwitchManager;

        public bool IsFinished => phase == HarpoonPhase.Finished;

        public BossHarpoonPullState(BossController boss) : base(boss, BossStateType.Attack) { }

        public void ConfigureParameters(
            float pullSpeedValue = 15f,
            float stopDistanceValue = 1.5f,
            float slashDamageValue = 20f,
            float stunDurationValue = 0.8f)
        {
            pullSpeed = Mathf.Max(0.1f, pullSpeedValue);
            stopDistanceInFront = Mathf.Max(0f, stopDistanceValue);
            slashDamage = Mathf.Max(0f, slashDamageValue);
            stunDuration = Mathf.Max(0.05f, stunDurationValue);
        }

        public override void Enter()
        {
            base.Enter();
            phase = HarpoonPhase.Aiming;
            Cue("hook_aim", 0f, 0.8f / Mathf.Max(0.05f, aimDuration));
            timer = 0f;
            hookedTarget = null;
            hookedRb = null;
            slashApplied = false;
            activeHook = null;

            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = Object.FindAnyObjectByType<SwitchManager>();
            }
            cachedSwitchManager?.SetHarpoonLock(false);

            boss.SetFacingLocked(true);
            UpdateAimDirection(force: true);

            ReleaseAimLine();
            aimLine = HookAimLine.Spawn(boss.transform, 0.6f, hookRange);
            aimLine?.SetAim(aimDirection, false);

            Debug.Log("<color=purple>[Boss][死亡之勾] 開始瞄準（0.8s，最後 0.2s 鎖定）</color>");
        }

        public override void LogicUpdate()
        {
            if (phase == HarpoonPhase.Finished) return;

            base.LogicUpdate();
            timer += Time.deltaTime;

            switch (phase)
            {
                case HarpoonPhase.Aiming:
                    bool isLockedWindow = timer >= (aimDuration - lockRemainingDuration);
                    if (!isLockedWindow)
                    {
                        UpdateAimDirection(force: false);
                    }
                    aimLine?.SetAim(aimDirection, isLockedWindow);

                    if (timer >= aimDuration)
                    {
                        LaunchHook();
                    }
                    break;

                case HarpoonPhase.HookFlying:
                    if (activeHook == null)
                    {
                        DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                            phaseOrAction: "HookFlying_HookMissing",
                            targetName: string.Empty,
                            hit: false,
                            detail: "Source=BossHarpoonPullState,Reason=HookDestroyedWhileFlying"
                        );
                        EnterMissRecovery();
                    }
                    break;

                case HarpoonPhase.SlashAndStun:
                    if (!slashApplied)
                    {
                        slashApplied = true;
                        ReleaseHookVisual();
                        ExecuteSlashAndStun();
                    }

                    if (timer >= stunDuration)
                    {
                        cachedSwitchManager?.SetHarpoonLock(false);
                        CompleteState();
                    }
                    break;

                case HarpoonPhase.MissRecovery:
                    if (timer >= missRecoveryDuration)
                    {
                        CompleteState();
                    }
                    break;
            }
        }

        public override void PhysicsUpdate()
        {
            if (phase == HarpoonPhase.Finished) return;

            base.PhysicsUpdate();

            if (phase != HarpoonPhase.PullingTarget) return;

            if (hookedTarget == null || !hookedTarget.activeInHierarchy)
            {
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "PullingTarget_LostTarget",
                    targetName: hookedTarget != null ? hookedTarget.name : string.Empty,
                    hit: false,
                    detail: "Source=BossHarpoonPullState,Reason=TargetNullOrInactiveDuringPull"
                );
                EnterMissRecovery();
                return;
            }

            Vector2 bossPos = boss.transform.position;
            float faceSignX = aimDirection.x >= 0f ? 1f : -1f;
            Vector2 desiredStopPos = bossPos + new Vector2(faceSignX * stopDistanceInFront, 0f);
            Vector2 currentTargetPos = hookedRb != null ? hookedRb.position : (Vector2)hookedTarget.transform.position;

            Vector2 toStop = desiredStopPos - currentTargetPos;
            float distToStop = toStop.magnitude;

            if (distToStop <= 0.08f)
            {
                StopPullVelocity();
                slashHitPosition = currentTargetPos;
                phase = HarpoonPhase.SlashAndStun;
                Cue("hook_slash");
                timer = 0f;
                slashApplied = false;
                return;
            }

            Vector2 moveDir = toStop / distToStop;
            float maxStep = pullSpeed * Time.fixedDeltaTime;
            float allowedStep = ClampStepWithoutWallClip(currentTargetPos, moveDir, Mathf.Min(maxStep, distToStop));

            if (allowedStep <= 0.005f)
            {
                StopPullVelocity();
                slashHitPosition = currentTargetPos;
                phase = HarpoonPhase.SlashAndStun;
                Cue("hook_slash");
                timer = 0f;
                slashApplied = false;
                return;
            }

            Vector2 nextPos = currentTargetPos + moveDir * allowedStep;
            if (hookedRb != null)
            {
                hookedRb.linearVelocity = moveDir * (allowedStep / Time.fixedDeltaTime);
                hookedRb.MovePosition(nextPos);
            }
            else
            {
                hookedTarget.transform.position = nextPos;
            }
        }

        public override void Exit()
        {
            base.Exit();
            StopPullVelocity();
            cachedSwitchManager?.SetHarpoonLock(false);
            if (activeHook != null)
            {
                Object.Destroy(activeHook.gameObject);
                activeHook = null;
            }
            ReleaseHookVisual();
            ReleaseAimLine();
            boss.SetFacingLocked(false);
            phase = HarpoonPhase.Finished;
        }

        private void UpdateAimDirection(bool force)
        {
            Transform focus = boss.PlayerTransform != null ? boss.PlayerTransform : boss.PartnerTransform;
            if (focus == null)
            {
                if (force)
                {
                    float sign = boss.GetFacingSignX();
                    aimDirection = new Vector2(sign, 0f);
                    ApplyFacingVisual(sign);
                }
                return;
            }

            Vector2 delta = (Vector2)focus.position - (Vector2)boss.transform.position;
            if (delta.sqrMagnitude > 0.0001f)
            {
                aimDirection = delta.normalized;
                float sign = aimDirection.x >= 0f ? 1f : -1f;
                ApplyFacingVisual(sign);
            }
        }

        private void ApplyFacingVisual(float signX)
        {
            if (boss.SpriteRenderer != null && Mathf.Abs(signX) > 0.01f)
            {
                boss.SpriteRenderer.flipX = signX > 0f;
            }
        }

        private void LaunchHook()
        {
            phase = HarpoonPhase.HookFlying;
            Cue("hook_fire");
            timer = 0f;
            ReleaseAimLine();

            float sign = aimDirection.x >= 0f ? 1f : -1f;
            ApplyFacingVisual(sign);

            GameObject hookObj = new GameObject("Boss_HookShot");
            HookShot hook = hookObj.AddComponent<HookShot>();
            activeHook = hook;

            Vector2 origin = (Vector2)boss.transform.position + aimDirection * 0.6f;
            hook.Launch(
                owner: boss.gameObject,
                launchOrigin: origin,
                launchDir: aimDirection,
                moveSpeed: hookSpeed,
                hookWidth: hookWidth,
                range: hookRange,
                blockMask: collisionMask,
                hitCallback: OnHookHitTarget,
                missCallback: OnHookMissOrBlocked
            );

            ReleaseHookVisual();
            // 有綁骨外觀時繩子從槍口拉出；判定用的勾爪仍從 Boss 中心發射
            hookVisual = boss.HookMuzzle != null
                ? HookRopeVisual.Spawn(boss, boss.HookMuzzle, 0f)
                : HookRopeVisual.Spawn(boss, boss.transform, 0.6f);
            hookVisual?.FollowHook(hook.transform, aimDirection);

            Debug.Log($"<color=purple>[Boss][死亡之勾] 勾爪發射！方向 {aimDirection}，速度 {hookSpeed}，射程 {hookRange}</color>");
        }

        private void OnHookHitTarget(GameObject target, Vector2 hitPoint)
        {
            activeHook = null;
            if (target == null || HookShot.IsNoraInAttackMode(target))
            {
                string reason = target == null ? "NullTarget" : "NoraInAttackMode";
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "HookHitRejected",
                    targetName: target != null ? target.name : string.Empty,
                    hit: false,
                    detail: $"Source=BossHarpoonPullState,Reason={reason}"
                );
                EnterMissRecovery();
                return;
            }

            hookedTarget = target;
            hookedRb = target.GetComponent<Rigidbody2D>() ?? target.GetComponentInParent<Rigidbody2D>();
            hookVisual?.AttachTo(target.transform);
            phase = HarpoonPhase.PullingTarget;
            Cue("hook_pull");
            timer = 0f;

            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = Object.FindAnyObjectByType<SwitchManager>();
            }
            cachedSwitchManager?.SetHarpoonLock(true);

            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "HookPullStarted",
                targetName: target.name,
                hit: true,
                detail: $"Source=BossHarpoonPullState,HitPos=({hitPoint.x:F2},{hitPoint.y:F2}),PullSpeed={pullSpeed:F1}"
            );

            Debug.Log($"<color=purple>[Boss][死亡之勾] 命中 {target.name}，開始物理拉扯（{pullSpeed} unit/s，停在前方 {stopDistanceInFront} unit）</color>");
        }

        private void OnHookMissOrBlocked()
        {
            activeHook = null;
            if (phase == HarpoonPhase.HookFlying)
            {
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "HookMissOrBlocked",
                    targetName: string.Empty,
                    hit: false,
                    detail: "Source=BossHarpoonPullState,Reason=HookMissOrBlockedCallback"
                );
                EnterMissRecovery();
            }
        }

        private void ReleaseHookVisual()
        {
            if (hookVisual != null)
            {
                hookVisual.Release();
            }
            hookVisual = null;
        }

        private void ReleaseAimLine()
        {
            if (aimLine != null)
            {
                aimLine.Release();
            }
            aimLine = null;
        }

        private void EnterMissRecovery()
        {
            ReleaseHookVisual();
            ReleaseAimLine();
            StopPullVelocity();
            cachedSwitchManager?.SetHarpoonLock(false);
            hookedTarget = null;
            hookedRb = null;
            phase = HarpoonPhase.MissRecovery;
            Cue("hook_miss");
            timer = 0f;
            Debug.Log($"<color=purple>[Boss][死亡之勾] 未命中／受阻，進入後搖（{missRecoveryDuration:F1}s）</color>");
        }

        private void StopPullVelocity()
        {
            if (hookedRb != null && hookedRb.bodyType == RigidbodyType2D.Dynamic)
            {
                hookedRb.linearVelocity = new Vector2(0f, hookedRb.linearVelocity.y);
            }
        }

        private float ClampStepWithoutWallClip(Vector2 fromPos, Vector2 dir, float desiredDist)
        {
            if (desiredDist <= 0f) return 0f;

            RaycastHit2D[] hits = Physics2D.RaycastAll(fromPos, dir, desiredDist + wallCheckPadding, collisionMask);
            float allowed = desiredDist;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;
                if (hookedTarget != null && (col.gameObject == hookedTarget || col.transform.IsChildOf(hookedTarget.transform))) continue;

                if (!BossEnemyTargetFilter.TryGetValidControllableTarget(col, out GameObject targetRoot, out IDamageable damageable))
                    continue;

                float safeDist = Mathf.Max(0f, hits[i].distance - wallCheckPadding);
                if (safeDist < allowed)
                {
                    allowed = safeDist;
                }
            }

            return allowed;
        }

        private void ExecuteSlashAndStun()
        {
            float signX = aimDirection.x >= 0f ? 1f : -1f;
            ApplyFacingVisual(signX);

            Vector2 center = slashHitPosition.sqrMagnitude > 0.0001f
                ? slashHitPosition
                : ((Vector2)boss.transform.position + new Vector2(signX * stopDistanceInFront, 0f));

            Collider2D[] hits = Physics2D.OverlapCircleAll(center, slashHitRadius);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == boss.gameObject || col.transform.IsChildOf(boss.transform)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (hookedTarget != null && targetRoot != hookedTarget) continue;

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: slashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: stunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: boss.gameObject,
                    hitDirection: new Vector2(signX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARPOON_SLASH",
                    hitPosition: targetRoot.transform.position
                );

                CombatHitUtility.SendHit(targetRoot, hitInfo);
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "SlashAndStun_Hit",
                    targetName: targetRoot.name,
                    hit: true,
                    damage: slashDamage,
                    detail: $"Source=BossHarpoonPullState,Stun={stunDuration:F2}"
                );
                Debug.Log($"<color=red>[Boss][死亡之勾斬擊] 命中 {targetRoot.name}，造成 {slashDamage} 傷害並暈眩 {stunDuration:F1}s</color>");
                return;
            }

            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "SlashAndStun_Missed",
                targetName: hookedTarget != null ? hookedTarget.name : string.Empty,
                hit: false,
                damage: 0f,
                detail: $"Source=BossHarpoonPullState,Reason=NoTargetInSlashRadius({slashHitRadius:F2})"
            );
        }

        private void CompleteState()
        {
            phase = HarpoonPhase.Finished;
            boss.NotifyAttackCompleted(this);
            if (!boss.HasPendingPhaseTransition && boss.StateMachine.CurrentState == this)
            {
                boss.StateMachine.ChangeState(boss.IdleState);
            }
        }
    }
}