using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_BecomeMaterial : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

        [Header("場地寬度統一設定（B1.1 寬 17.8）")]
        [SerializeField] private bool useArenaWidth = true;
        [SerializeField] private float arenaWidth = 17.8f;
        [SerializeField] private float arenaCenterX = 0f;
        [SerializeField] private float arenaEdgeInset = 0f;

        [Header("0.0 秒勾爪瞄準、拉扯、斬擊與暈眩設定")]
        [SerializeField] private float hookAimDuration = 0.8f;
        [SerializeField] private float lockRemainingDuration = 0.2f; // 最後 0.2 秒鎖定方向
        [SerializeField] private float hookSpeed = 20f;
        [SerializeField] private float hookWidth = 0.5f;
        [SerializeField] private float hookRange = 20f;
        [SerializeField] private float hookPullSpeed = 15f;
        [SerializeField] private float hookStopDistance = 1.5f;
        [SerializeField] private float maxHookPullDuration = 1.2f;
        [SerializeField] private float slashDamage = 20f;
        [SerializeField] private float stunDuration = 0.8f;
        [SerializeField] private float slashHitRadius = 2.2f;
        [SerializeField] private float wallCheckPadding = 0.25f;
        [SerializeField] private LayerMask hookCollisionMask = ~0;

        [Header("2.5 / 5.5 / 8.5 秒三把下半場圓鋸設定（近側 → 反側 → 順側）")]
        [SerializeField] private GameObject sawPrefab;
        [SerializeField] private float sawMoveSpeed = 10f;
        [SerializeField] private float saw1SpawnTime = 2.5f;
        [SerializeField] private float saw2SpawnTime = 5.5f;
        [SerializeField] private float saw3SpawnTime = 8.5f;
        [SerializeField] private float lowerSawY = 1.2f;
        [SerializeField] private float leftArenaEdgeX = -8.9f;
        [SerializeField] private float rightArenaEdgeX = 8.9f;

        private bool isActive = false;
        private bool hookFinished = false;
        private bool hookHitTarget = false;
        private Vector3 pulledTargetPos;
        private bool hasPulledTargetPos = false;
        private Vector2 lockedAimDir = Vector2.right;
        private Vector2 slashHitPosition;
        private HookShot activeHook;
        private HookRopeVisual hookVisual;
        private HookAimLine aimLine;
        private Rigidbody2D hookedRb;
        private GameObject hookedTarget;
        private SwitchManager cachedSwitchManager;
        private Coroutine routine;
        private readonly List<GameObject> spawnedSaws = new List<GameObject>();

        public bool IsActive => isActive;
        public event Action OnBecomeMaterialStarted;
        public event Action<RelativeSide, Vector3> OnMaterialSawSpawned;
        public event Action OnBecomeMaterialEnded;

        private void Awake()
        {
            if (bossController == null)
            {
                bossController = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
            }
            if (directionResolver == null)
            {
                directionResolver = GetComponent<BossDirectionResolver>() ?? GetComponentInParent<BossDirectionResolver>();
            }
            if (bossTransform == null)
            {
                bossTransform = bossController != null ? bossController.transform : transform;
            }
            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            }
        }

        private float GetEffectiveArenaWidth()
        {
            return Mathf.Max(0.1f, arenaWidth);
        }

        private float GetEffectiveArenaCenterX()
        {
            if (directionResolver != null)
            {
                return directionResolver.ArenaCenterX;
            }
            return arenaCenterX;
        }

        private float GetResolvedLeftArenaEdgeX()
        {
            if (!useArenaWidth) return leftArenaEdgeX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() - Mathf.Max(0f, halfWidth - arenaEdgeInset);
        }

        private float GetResolvedRightArenaEdgeX()
        {
            if (!useArenaWidth) return rightArenaEdgeX;
            float halfWidth = GetEffectiveArenaWidth() * 0.5f;
            return GetEffectiveArenaCenterX() + Mathf.Max(0f, halfWidth - arenaEdgeInset);
        }

        [ContextMenu("測試：啟動 你也來成為素材吧（0.0s 勾爪 + 2.5/5.5/8.5s 三鋸）")]
        public void StartBecomeMaterial()
        {
            StopBecomeMaterial();

            isActive = true;
            hookFinished = false;
            hookHitTarget = false;
            hasPulledTargetPos = false;
            slashHitPosition = Vector2.zero;
            hookedRb = null;
            hookedTarget = null;

            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            }
            cachedSwitchManager?.SetHarpoonLock(false);

            OnBecomeMaterialStarted?.Invoke();
            routine = StartCoroutine(BecomeMaterialTimelineRoutine());
        }

        public void StopBecomeMaterial()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            if (activeHook != null)
            {
                Destroy(activeHook.gameObject);
                activeHook = null;
            }
            ReleaseHookVisual();
            ReleaseAimLine();

            StopPullVelocity();
            ReleaseHookControl();
            cachedSwitchManager?.SetHarpoonLock(false);
            hookedRb = null;
            hookedTarget = null;

            for (int i = spawnedSaws.Count - 1; i >= 0; i--)
            {
                if (spawnedSaws[i] != null)
                {
                    Destroy(spawnedSaws[i]);
                }
            }
            spawnedSaws.Clear();

            if (isActive)
            {
                isActive = false;
                OnBecomeMaterialEnded?.Invoke();
            }
        }

        private IEnumerator BecomeMaterialTimelineRoutine()
        {
            float elapsed = 0f;
            Vector2 aimDir = ResolveAimDirection();
            lockedAimDir = aimDir;

            float aimTimer = 0f;
            float effectiveAimDuration = Mathf.Max(0f, hookAimDuration);
            float lockStartTime = Mathf.Max(0f, effectiveAimDuration - Mathf.Max(0f, lockRemainingDuration));
            bool directionLocked = false;

            ReleaseAimLine();
            aimLine = HookAimLine.Spawn(bossTransform != null ? bossTransform : transform, 0.6f, hookRange);
            aimLine?.SetAim(aimDir, false);
            CueBoss("hook_aim", 0.8f / Mathf.Max(0.05f, effectiveAimDuration));

            while (aimTimer < effectiveAimDuration)
            {
                float dt = Time.deltaTime;
                aimTimer += dt;
                elapsed += dt;

                if (!directionLocked && aimTimer >= lockStartTime)
                {
                    directionLocked = true;
                    lockedAimDir = aimDir;
                }

                if (!directionLocked)
                {
                    aimDir = ResolveAimDirection();
                    lockedAimDir = aimDir;
                }
                aimLine?.SetAim(lockedAimDir, directionLocked);

                yield return null;
            }

            ReleaseAimLine();
            LaunchHookToward(lockedAimDir);
            CueBoss("hook_fire");
            bool pullCued = false;

            float pullTimer = 0f;
            while (!hookFinished)
            {
                if (hookHitTarget && hookedTarget != null)
                {
                    if (!pullCued)
                    {
                        pullCued = true;
                        CueBoss("hook_pull");
                    }
                    pullTimer += Time.deltaTime;
                    StepHookPullFixedLike();

                    if (!hookFinished && pullTimer >= maxHookPullDuration)
                    {
                        StopPullVelocity();
                        ReleaseHookControl();
                        cachedSwitchManager?.SetHarpoonLock(false);
                        Vector2 endPos = hookedRb != null ? hookedRb.position : (Vector2)hookedTarget.transform.position;
                        pulledTargetPos = endPos;
                        slashHitPosition = endPos;
                        hasPulledTargetPos = true;
                        hookFinished = true;

                        DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                            phaseOrAction: "HookPullTimeout",
                            targetName: hookedTarget != null ? hookedTarget.name : string.Empty,
                            hit: true,
                            detail: $"Source=MX_BecomeMaterial,Reason=MaxPullDurationReached({maxHookPullDuration:F2})"
                        );
                    }
                }
                elapsed += Time.deltaTime;
                yield return null;
            }

            ReleaseHookVisual();
            if (hookHitTarget && hookedTarget != null)
            {
                CueBoss("hook_slash");
                ExecuteSlashAndStun();

                float stunElapsed = 0f;
                float effectiveStun = Mathf.Max(0f, stunDuration);
                while (stunElapsed < effectiveStun)
                {
                    float dt = Time.deltaTime;
                    stunElapsed += dt;
                    elapsed += dt;
                    yield return null;
                }

                cachedSwitchManager?.SetHarpoonLock(false);
                hookedRb = null;
                hookedTarget = null;
            }

            else
            {
                CueBoss("hook_miss");
            }

            RefreshDirectionContextFromPulledOrCurrentTarget();

            if (elapsed < saw1SpawnTime)
            {
                yield return new WaitForSeconds(saw1SpawnTime - elapsed);
                elapsed = saw1SpawnTime;
            }
            CueBoss("operate");
            SpawnLowerSawForSide(RelativeSide.Near, 1);

            if (elapsed < saw2SpawnTime)
            {
                yield return new WaitForSeconds(saw2SpawnTime - elapsed);
                elapsed = saw2SpawnTime;
            }
            SpawnLowerSawForSide(RelativeSide.Opposite, 2);

            if (elapsed < saw3SpawnTime)
            {
                yield return new WaitForSeconds(saw3SpawnTime - elapsed);
                elapsed = saw3SpawnTime;
            }
            SpawnLowerSawForSide(RelativeSide.SameSide, 3);

            yield return new WaitForSeconds(0.5f);

            cachedSwitchManager?.SetHarpoonLock(false);

            // 三把圓鋸都離場後才算結束
            while (spawnedSaws.Exists(o => o != null))
            {
                yield return null;
            }

            isActive = false;
            routine = null;
            OnBecomeMaterialEnded?.Invoke();
        }

        private void CueBoss(string clip, float speed = 1f)
        {
            if (bossController != null) bossController.StateMachine?.CurrentState?.CueFromSkill(clip, 0f, speed);
        }

        private Vector2 ResolveAimDirection()
        {
            Vector3 origin = bossTransform != null ? bossTransform.position : transform.position;
            Transform focus = bossController != null && bossController.PlayerTransform != null
                ? bossController.PlayerTransform
                : FindActivePlayerTransform();

            if (focus != null)
            {
                Vector2 diff = (Vector2)(focus.position - origin);
                if (diff.sqrMagnitude > 0.0001f)
                {
                    return diff.normalized;
                }
            }

            float sign = bossController != null ? bossController.GetFacingSignX() : (transform.localScale.x >= 0f ? 1f : -1f);
            return new Vector2(sign >= 0f ? 1f : -1f, 0f);
        }

        private void LaunchHookToward(Vector2 dir)
        {
            Vector3 origin = bossTransform != null ? bossTransform.position : transform.position;
            GameObject hookObj = new GameObject("MX_Material_HookShot");
            HookShot hook = hookObj.AddComponent<HookShot>();
            activeHook = hook;

            GameObject owner = bossTransform != null ? bossTransform.gameObject : gameObject;
            hook.Launch(
                owner: owner,
                launchOrigin: (Vector2)origin + dir.normalized * 0.6f,
                launchDir: dir.normalized,
                moveSpeed: hookSpeed,
                hookWidth: hookWidth,
                range: hookRange,
                blockMask: hookCollisionMask,
                hitCallback: HandleHookHit,
                missCallback: HandleHookMiss
            );

            ReleaseHookVisual();
            hookVisual = bossController != null && bossController.HookMuzzle != null
                ? HookRopeVisual.Spawn(bossController, bossController.HookMuzzle, 0f)
                : HookRopeVisual.Spawn(bossController, bossTransform != null ? bossTransform : transform, 0.6f);
            hookVisual?.FollowHook(hook.transform, dir.normalized);
        }

        private void ReleaseAimLine()
        {
            if (aimLine != null)
            {
                aimLine.Release();
            }
            aimLine = null;
        }

        private void ReleaseHookVisual()
        {
            if (hookVisual != null)
            {
                hookVisual.Release();
            }
            hookVisual = null;
        }

        private void HandleHookHit(GameObject target, Vector2 hitPoint)
        {
            activeHook = null;
            if (target == null || HookShot.IsNoraInAttackMode(target))
            {
                string reason = target == null ? "NullTarget" : "NoraInAttackMode";
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "HookHitRejected",
                    targetName: target != null ? target.name : string.Empty,
                    hit: false,
                    detail: $"Source=MX_BecomeMaterial,Reason={reason}"
                );
                cachedSwitchManager?.SetHarpoonLock(false);
                hookFinished = true;
                return;
            }

            hookedTarget = target;
            hookedRb = target.GetComponent<Rigidbody2D>() ?? target.GetComponentInParent<Rigidbody2D>();
            hookHitTarget = true;
            hookVisual?.AttachTo(target.transform);

            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            }
            cachedSwitchManager?.SetHarpoonLock(true);

            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "HookPullStarted",
                targetName: target.name,
                hit: true,
                detail: $"Source=MX_BecomeMaterial,HitPos=({hitPoint.x:F2},{hitPoint.y:F2}),PullSpeed={hookPullSpeed:F1}"
            );
        }

        private void HandleHookMiss()
        {
            activeHook = null;
            ReleaseHookVisual();
            cachedSwitchManager?.SetHarpoonLock(false);
            hookFinished = true;

            DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                phaseOrAction: "HookMissOrBlocked",
                targetName: string.Empty,
                hit: false,
                detail: "Source=MX_BecomeMaterial,Reason=HookMissOrBlockedCallback"
            );
        }

        private void StepHookPullFixedLike()
        {
            if (hookedTarget == null || !hookedTarget.activeInHierarchy)
            {
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "PullingTarget_LostTarget",
                    targetName: hookedTarget != null ? hookedTarget.name : string.Empty,
                    hit: false,
                    detail: "Source=MX_BecomeMaterial,Reason=TargetNullOrInactiveDuringPull"
                );
                StopPullVelocity();
                ReleaseHookControl();
                cachedSwitchManager?.SetHarpoonLock(false);
                hookFinished = true;
                return;
            }

            Vector2 origin = bossTransform != null ? (Vector2)bossTransform.position : (Vector2)transform.position;
            Vector2 currentPos = hookedRb != null ? hookedRb.position : (Vector2)hookedTarget.transform.position;
            float signX = currentPos.x >= origin.x ? -1f : 1f;

            Vector2 desiredStop = new Vector2(origin.x + signX * hookStopDistance, currentPos.y);
            Vector2 toStop = desiredStop - currentPos;
            float dist = toStop.magnitude;
            if (dist <= 0.08f)
            {
                StopPullVelocity();
                ReleaseHookControl();
                pulledTargetPos = currentPos;
                slashHitPosition = currentPos;
                hasPulledTargetPos = true;
                hookFinished = true;
                return;
            }

            Vector2 stepDir = toStop / dist;
            float stepDist = Mathf.Min(hookPullSpeed * Time.deltaTime, dist);
            float allowedStep = ClampStepWithoutWallClip(currentPos, stepDir, stepDist);

            if (allowedStep <= 0.005f)
            {
                StopPullVelocity();
                ReleaseHookControl();
                pulledTargetPos = currentPos;
                slashHitPosition = currentPos;
                hasPulledTargetPos = true;
                hookFinished = true;
                return;
            }

            Vector2 nextPos = currentPos + stepDir * allowedStep;
            if (hookedRb != null)
            {
                hookedRb.MovePosition(nextPos);
            }
            else
            {
                hookedTarget.transform.position = nextPos;
            }

            pulledTargetPos = nextPos;
            slashHitPosition = nextPos;
            hasPulledTargetPos = true;
        }

        private float ClampStepWithoutWallClip(Vector2 fromPos, Vector2 dir, float desiredDist)
        {
            if (desiredDist <= 0f) return 0f;

            GameObject ownerObj = bossTransform != null ? bossTransform.gameObject : gameObject;
            Transform ownerRoot = bossTransform != null ? bossTransform : transform;
            RaycastHit2D[] hits = Physics2D.RaycastAll(fromPos, dir, desiredDist + wallCheckPadding, hookCollisionMask);
            float allowed = desiredDist;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i].collider;
                if (col == null || col.isTrigger) continue;
                if (col.gameObject == ownerObj || col.transform.IsChildOf(ownerRoot)) continue;
                if (hookedTarget != null && (col.gameObject == hookedTarget || col.transform.IsChildOf(hookedTarget.transform))) continue;

                bool isTargetDamageable = col.GetComponent<IDamageable>() != null || col.GetComponentInParent<IDamageable>() != null;
                if (isTargetDamageable) continue;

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
            float signX = lockedAimDir.x >= 0f ? 1f : -1f;
            Vector2 origin = bossTransform != null ? (Vector2)bossTransform.position : (Vector2)transform.position;
            GameObject ownerObj = bossTransform != null ? bossTransform.gameObject : gameObject;
            Transform ownerRoot = bossTransform != null ? bossTransform : transform;

            Vector2 center = slashHitPosition.sqrMagnitude > 0.0001f
                ? slashHitPosition
                : (origin + new Vector2(signX * hookStopDistance, 0f));

            Collider2D[] hits = Physics2D.OverlapCircleAll(center, slashHitRadius);
            bool hitApplied = false;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D col = hits[i];
                if (col == null) continue;
                if (col.gameObject == ownerObj || col.transform.IsChildOf(ownerRoot)) continue;

                IDamageable damageable = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                if (damageable == null) continue;

                GameObject targetRoot = damageable is Component comp ? comp.gameObject : col.gameObject;
                if (hookedTarget != null && targetRoot != hookedTarget) continue;

                CombatHitInfo hitInfo = new CombatHitInfo(
                    damage: slashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: stunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: ownerObj,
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
                    detail: $"Source=MX_BecomeMaterial,Stun={stunDuration:F2}"
                );
                hitApplied = true;
                break;
            }

            if (!hitApplied && hookedTarget != null)
            {
                CombatHitInfo fallbackHit = new CombatHitInfo(
                    damage: slashDamage,
                    poiseDamage: 0f,
                    hitStunDuration: stunDuration,
                    sourceType: DamageSourceType.EnemyAttack,
                    attacker: ownerObj,
                    hitDirection: new Vector2(signX, 0f),
                    canBeParried: true,
                    attackId: "BOSS_HARPOON_SLASH",
                    hitPosition: hookedTarget.transform.position
                );
                CombatHitUtility.SendHit(hookedTarget, fallbackHit);
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "SlashAndStun_FallbackHit",
                    targetName: hookedTarget.name,
                    hit: true,
                    damage: slashDamage,
                    detail: $"Source=MX_BecomeMaterial,Stun={stunDuration:F2}"
                );
            }
            else if (!hitApplied)
            {
                DevToolsGMAndCsvLogger.Instance?.LogDeathHook(
                    phaseOrAction: "SlashAndStun_Missed",
                    targetName: string.Empty,
                    hit: false,
                    damage: 0f,
                    detail: $"Source=MX_BecomeMaterial,Reason=NoTargetInSlashRadius({slashHitRadius:F2})"
                );
            }
        }

        private void ReleaseHookControl()
        {
            if (hookedRb != null && hookedRb.bodyType == RigidbodyType2D.Dynamic)
            {
                hookedRb.linearVelocity = new Vector2(0f, hookedRb.linearVelocity.y);
            }

            PlayerController player = hookedTarget != null
                ? (hookedTarget.GetComponent<PlayerController>() ?? hookedTarget.GetComponentInParent<PlayerController>())
                : null;
            if (player != null && !player.enabled)
            {
                player.enabled = true;
            }
        }

        private void StopPullVelocity()
        {
            if (hookedRb != null && hookedRb.bodyType == RigidbodyType2D.Dynamic)
            {
                hookedRb.linearVelocity = new Vector2(0f, hookedRb.linearVelocity.y);
            }
        }

        private void RefreshDirectionContextFromPulledOrCurrentTarget()
        {
            if (directionResolver == null) return;

            Transform activePlayer = FindActivePlayerTransform();
            Vector3 referencePos = hasPulledTargetPos
                ? pulledTargetPos
                : (activePlayer != null ? activePlayer.position : transform.position);

            float centerX = GetEffectiveArenaCenterX();
            float dxFromCenter = referencePos.x - centerX;
            float sideSign = Mathf.Abs(dxFromCenter) > 0.001f ? Mathf.Sign(dxFromCenter) : 1f;

            WarningDirectionContext ctx = new WarningDirectionContext
            {
                warningOrigin = new Vector3(centerX, transform.position.y, transform.position.z),
                playerPosAtWarning = referencePos,
                sideSign = sideSign,
                referenceSign = sideSign,
                primarySide = RelativeSide.Near,
                secondarySide = RelativeSide.SameSide
            };
            directionResolver.CaptureWarningContext(ctx.warningOrigin, activePlayer);
            directionResolver.SetReferenceSign(sideSign);
            directionResolver.OverrideContext(ctx);
        }

        private void SpawnLowerSawForSide(RelativeSide side, int index)
        {
            if (sawPrefab == null) return;

            float centerX = GetEffectiveArenaCenterX();
            float startX;
            if (directionResolver != null)
            {
                startX = directionResolver.GetPositionForSide(side, yPos: lowerSawY).x;
            }
            else
            {
                float refSign = 1f;
                Transform activePlayer = FindActivePlayerTransform();
                if (activePlayer != null && Mathf.Abs(activePlayer.position.x - centerX) > 0.001f)
                {
                    refSign = Mathf.Sign(activePlayer.position.x - centerX);
                }

                float targetSign = side switch
                {
                    RelativeSide.Near or RelativeSide.SameSide => refSign,
                    RelativeSide.Far or RelativeSide.Opposite => -refSign,
                    _ => refSign
                };
                startX = targetSign >= 0f ? GetResolvedRightArenaEdgeX() : GetResolvedLeftArenaEdgeX();
            }

            bool spawnFromLeft = startX <= centerX;
            Vector2 sweepDir = spawnFromLeft ? Vector2.right : Vector2.left;

            Vector3 spawnPos = new Vector3(startX, lowerSawY, transform.position.z);
            GameObject sawObj = Instantiate(sawPrefab, spawnPos, Quaternion.identity);
            spawnedSaws.Add(sawObj);

            OC_Saw sawComp = sawObj.GetComponent<OC_Saw>();
            if (sawComp != null)
            {
                sawComp.Initialize(sweepDir, OC_Saw.SawLaneBand.LowerLane_0_to_3, lowerSawY);
                sawComp.Initialize(
                    sweepDir,
                    OC_Saw.SawLaneBand.LowerLane_0_to_3,
                    bossTransform != null ? bossTransform.gameObject : gameObject,
                    sawMoveSpeed
                );
            }

            OnMaterialSawSpawned?.Invoke(side, spawnPos);
        }

        private static Transform FindActivePlayerTransform()
        {
            PlayerController pc = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            return pc != null ? pc.transform : null;
        }
    }
}