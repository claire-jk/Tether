using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor.Search;
using UnityEngine;

namespace Tether.Boss
{
    public class MX_BecomeMaterial : MonoBehaviour
    {
        [Header("核心與方位引用")]
        [SerializeField] private BossController bossController;
        [SerializeField] private BossDirectionResolver directionResolver;
        [SerializeField] private Transform bossTransform;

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
        [SerializeField] private float leftArenaEdgeX = -10f;
        [SerializeField] private float rightArenaEdgeX = 10f;

        private bool isActive = false;
        private bool hookFinished = false;
        private bool hookHitTarget = false;
        private Vector3 pulledTargetPos;
        private bool hasPulledTargetPos = false;
        private Vector2 lockedAimDir = Vector2.right;
        private Vector2 slashHitPosition;
        private HookShot activeHook;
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
            // 0.0 秒：瞄準 0.8 秒（最後 0.2 秒鎖定方向），隨後發射勾爪
            float elapsed = 0f;
            Vector2 aimDir = ResolveAimDirection();
            lockedAimDir = aimDir;

            float aimTimer = 0f;
            float effectiveAimDuration = Mathf.Max(0f, hookAimDuration);
            float lockStartTime = Mathf.Max(0f, effectiveAimDuration - Mathf.Max(0f, lockRemainingDuration));
            bool directionLocked = false;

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

                yield return null;
            }

            LaunchHookToward(lockedAimDir);

            // 若命中目標，沿 X 軸拉扯至 Boss 前方 stopDistance（維持當前 Y 高度，防穿牆），並設上限防卡死
            float pullTimer = 0f;
            while (!hookFinished)
            {
                if (hookHitTarget && hookedTarget != null)
                {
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
                        Debug.Log($"<color=yellow>[MX_Material] 達最大拉扯時間 {maxHookPullDuration:F1}s，強制結束拉扯並釋放控制</color>");
                    }
                }
                elapsed += Time.deltaTime;
                yield return null;
            }

            // 命中並拉扯完成後，依序執行斬擊（20 傷害）＋暈眩（0.8 秒）
            if (hookHitTarget && hookedTarget != null)
            {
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

            // 以拉到的位置（若未勾中則以當前目標位置）作為方位基準
            RefreshDirectionContextFromPulledOrCurrentTarget();

            // 2.5s：第一把下半場圓鋸（近側）
            if (elapsed < saw1SpawnTime)
            {
                yield return new WaitForSeconds(saw1SpawnTime - elapsed);
                elapsed = saw1SpawnTime;
            }
            SpawnLowerSawForSide(RelativeSide.Near, 1);

            // 5.5s：第二把下半場圓鋸（反側）
            if (elapsed < saw2SpawnTime)
            {
                yield return new WaitForSeconds(saw2SpawnTime - elapsed);
                elapsed = saw2SpawnTime;
            }
            SpawnLowerSawForSide(RelativeSide.Opposite, 2);

            // 8.5s：第三把下半場圓鋸（順側）
            if (elapsed < saw3SpawnTime)
            {
                yield return new WaitForSeconds(saw3SpawnTime - elapsed);
                elapsed = saw3SpawnTime;
            }
            SpawnLowerSawForSide(RelativeSide.SameSide, 3);

            yield return new WaitForSeconds(0.5f);

            cachedSwitchManager?.SetHarpoonLock(false);
            isActive = false;
            routine = null;
            OnBecomeMaterialEnded?.Invoke();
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
        }

        private void HandleHookHit(GameObject target, Vector2 hitPoint)
        {
            activeHook = null;
            if (target == null || HookShot.IsNoraInAttackMode(target))
            {
                cachedSwitchManager?.SetHarpoonLock(false);
                hookFinished = true;
                Debug.Log("<color=yellow>[MX_Material] 勾爪命中無效或目標處於攻擊模式，拉扯階段結束</color>");
                return;
            }

            hookedTarget = target;
            hookedRb = target.GetComponent<Rigidbody2D>() ?? target.GetComponentInParent<Rigidbody2D>();
            hookHitTarget = true;

            if (cachedSwitchManager == null)
            {
                cachedSwitchManager = UnityEngine.Object.FindAnyObjectByType<SwitchManager>();
            }
            cachedSwitchManager?.SetHarpoonLock(true);

            Debug.Log($"<color=cyan>[MX_Material] 勾爪命中 {target.name}，鎖定 E 切換並開始拉扯</color>");
        }

        private void HandleHookMiss()
        {
            activeHook = null;
            cachedSwitchManager?.SetHarpoonLock(false);
            hookFinished = true;
            Debug.Log("<color=yellow>[MX_Material] 勾爪未命中，拉扯階段結束</color>");
        }

        private void StepHookPullFixedLike()
        {
            if (hookedTarget == null || !hookedTarget.activeInHierarchy)
            {
                StopPullVelocity();
                ReleaseHookControl();
                cachedSwitchManager?.SetHarpoonLock(false);
                hookFinished = true;
                Debug.Log("<color=yellow>[MX_Material] 拉扯目標失效，拉扯階段結束</color>");
                return;
            }

            Vector2 origin = bossTransform != null ? (Vector2)bossTransform.position : (Vector2)transform.position;
            Vector2 currentPos = hookedRb != null ? hookedRb.position : (Vector2)hookedTarget.transform.position;
            float signX = currentPos.x >= origin.x ? -1f : 1f;

            // 維持目前 Y 高度，僅沿 X 軸拉近至 Boss 前方 hookStopDistance，避免把玩家拖向半空目標點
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
                Debug.Log($"<color=green>[MX_Material] 勾爪拉扯結束！停在位置 {currentPos}</color>");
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
                Debug.Log($"<color=green>[MX_Material] 勾爪拉扯遇牆停止！停在位置 {currentPos}</color>");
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
                hitApplied = true;
                Debug.Log($"<color=red>[MX_Material][死亡之勾斬擊] 命中 {targetRoot.name}，造成 {slashDamage} 傷害並暈眩 {stunDuration:F1}s</color>");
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
                Debug.Log($"<color=red>[MX_Material][死亡之勾斬擊] 直接命中被勾目標 {hookedTarget.name}，造成 {slashDamage} 傷害並暈眩 {stunDuration:F1}s</color>");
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

            Vector3 origin = bossTransform != null ? bossTransform.position : transform.position;
            Transform activePlayer = FindActivePlayerTransform();
            Vector3 referencePos = hasPulledTargetPos
                ? pulledTargetPos
                : (activePlayer != null ? activePlayer.position : origin);

            float dx = referencePos.x - origin.x;
            float sideSign = Mathf.Abs(dx) > 0.001f ? Mathf.Sign(dx) : 1f;

            WarningDirectionContext ctx = new WarningDirectionContext
            {
                warningOrigin = origin,
                playerPosAtWarning = referencePos,
                sideSign = sideSign,
                primarySide = RelativeSide.Near,
                secondarySide = RelativeSide.SameSide
            };
            directionResolver.CaptureWarningContext(origin, activePlayer);
            directionResolver.OverrideContext(ctx);
        }

        private void SpawnLowerSawForSide(RelativeSide side, int index)
        {
            if (sawPrefab == null) return;

            Vector3 targetPos = directionResolver != null
                ? directionResolver.GetPositionForSide(side, yPos: lowerSawY)
                : new Vector3(transform.position.x, lowerSawY, transform.position.z);

            bool spawnFromLeft = targetPos.x <= (bossTransform != null ? bossTransform.position.x : transform.position.x);
            float startX = spawnFromLeft ? leftArenaEdgeX : rightArenaEdgeX;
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
            Debug.Log($"<color=orange>[MX_Material] 第 {index} 把下半場圓鋸生成（方位：{side}，起點 X={startX:F1}，方向：{sweepDir}，速度={sawMoveSpeed}）</color>");
        }

        private static Transform FindActivePlayerTransform()
        {
            PlayerController pc = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            return pc != null ? pc.transform : null;
        }
    }
}