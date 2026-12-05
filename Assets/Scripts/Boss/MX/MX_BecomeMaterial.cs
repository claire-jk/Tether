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

        [Header("0.0 秒勾爪瞄準與拉扯設定")]
        [SerializeField] private float hookAimDuration = 0.6f;
        [SerializeField] private float hookSpeed = 20f;
        [SerializeField] private float hookWidth = 0.5f;
        [SerializeField] private float hookRange = 20f;
        [SerializeField] private float hookPullSpeed = 15f;
        [SerializeField] private float hookStopDistance = 1.5f;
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
        private HookShot activeHook;
        private Rigidbody2D hookedRb;
        private GameObject hookedTarget;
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
        }

        [ContextMenu("測試：啟動 你也來成為素材吧（0.0s 勾爪 + 2.5/5.5/8.5s 三鋸）")]
        public void StartBecomeMaterial()
        {
            StopBecomeMaterial();

            isActive = true;
            hookFinished = false;
            hookHitTarget = false;
            hasPulledTargetPos = false;
            hookedRb = null;
            hookedTarget = null;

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
            // 0.0 秒：勾爪瞄準並發射拉扯
            float elapsed = 0f;
            Vector2 aimDir = ResolveAimDirection();

            float aimTimer = 0f;
            while (aimTimer < hookAimDuration)
            {
                aimTimer += Time.deltaTime;
                elapsed += Time.deltaTime;
                aimDir = ResolveAimDirection();
                yield return null;
            }

            LaunchHookToward(aimDir);

            // 若命中目標，物理拉扯至 Boss 前方 stopDistance（不可穿牆）
            while (!hookFinished)
            {
                if (hookHitTarget && hookedTarget != null)
                {
                    StepHookPullFixedLike();
                }
                elapsed += Time.deltaTime;
                yield return null;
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
                hookFinished = true;
                return;
            }

            hookedTarget = target;
            hookedRb = target.GetComponent<Rigidbody2D>() ?? target.GetComponentInParent<Rigidbody2D>();
            hookHitTarget = true;
        }

        private void HandleHookMiss()
        {
            activeHook = null;
            hookFinished = true;
        }

        private void StepHookPullFixedLike()
        {
            if (hookedTarget == null || !hookedTarget.activeInHierarchy)
            {
                StopPullVelocity();
                hookFinished = true;
                return;
            }

            Vector2 origin = bossTransform != null ? (Vector2)bossTransform.position : (Vector2)transform.position;
            Vector2 currentPos = hookedRb != null ? hookedRb.position : (Vector2)hookedTarget.transform.position;
            float signX = currentPos.x >= origin.x ? -1f : 1f;
            Vector2 desiredStop = origin + new Vector2(signX * hookStopDistance, 0f);

            Vector2 toStop = desiredStop - currentPos;
            float dist = toStop.magnitude;
            if (dist <= 0.08f)
            {
                StopPullVelocity();
                pulledTargetPos = currentPos;
                hasPulledTargetPos = true;
                hookFinished = true;
                return;
            }

            Vector2 stepDir = toStop / dist;
            float stepDist = Mathf.Min(hookPullSpeed * Time.deltaTime, dist);
            Vector2 nextPos = currentPos + stepDir * stepDist;

            if (hookedRb != null)
            {
                hookedRb.MovePosition(nextPos);
            }
            else
            {
                hookedTarget.transform.position = nextPos;
            }

            pulledTargetPos = nextPos;
            hasPulledTargetPos = true;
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
                sawComp.Initialize(sweepDir, OC_Saw.SawLaneBand.LowerLane_0_to_3, bossTransform != null ? bossTransform.gameObject : gameObject);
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