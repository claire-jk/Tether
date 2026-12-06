using System;
using UnityEngine;

namespace Tether.Boss
{
    public enum RelativeSide
    {
        Near = 0,       // 近側
        Far = 1,        // 遠側
        SameSide = 2,   // 順側
        Opposite = 3    // 反側
    }

    public struct WarningDirectionContext
    {
        public Vector3 warningOrigin;
        public Vector3 playerPosAtWarning;
        public float sideSign; // -1 為左，+1 為右
        public RelativeSide primarySide;
        public RelativeSide secondarySide;
    }

    public class BossDirectionResolver : MonoBehaviour
    {
        [Header("場地與基準參考（優先以場地中心／左右牆判定）")]
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform arenaCenterTransform;
        [SerializeField] private Transform leftWallTransform;
        [SerializeField] private Transform rightWallTransform;
        [SerializeField] private float defaultArenaHalfWidth = 10f;

        private WarningDirectionContext cachedWarningContext;
        private bool hasCachedWarning;

        public WarningDirectionContext CachedWarningContext => cachedWarningContext;
        public bool HasCachedWarning => hasCachedWarning;
        public float ArenaCenterX => ResolveArenaCenterX();
        public float LeftWallX => ResolveLeftWallX();
        public float RightWallX => ResolveRightWallX();

        private void Awake()
        {
            if (bossTransform == null)
            {
                BossController boss = GetComponent<BossController>() ?? GetComponentInParent<BossController>();
                if (boss != null) bossTransform = boss.transform;
            }

            if (playerTransform == null)
            {
                playerTransform = FindPlayerTransform();
            }
        }

        public float ResolveLeftWallX()
        {
            if (leftWallTransform != null) return leftWallTransform.position.x;
            if (arenaCenterTransform != null) return arenaCenterTransform.position.x - Mathf.Abs(defaultArenaHalfWidth);
            return -Mathf.Abs(defaultArenaHalfWidth);
        }

        public float ResolveRightWallX()
        {
            if (rightWallTransform != null) return rightWallTransform.position.x;
            if (arenaCenterTransform != null) return arenaCenterTransform.position.x + Mathf.Abs(defaultArenaHalfWidth);
            return Mathf.Abs(defaultArenaHalfWidth);
        }

        public float ResolveArenaCenterX()
        {
            if (arenaCenterTransform != null) return arenaCenterTransform.position.x;
            if (leftWallTransform != null && rightWallTransform != null)
            {
                return (leftWallTransform.position.x + rightWallTransform.position.x) * 0.5f;
            }
            if (leftWallTransform != null)
            {
                return leftWallTransform.position.x + Mathf.Abs(defaultArenaHalfWidth);
            }
            if (rightWallTransform != null)
            {
                return rightWallTransform.position.x - Mathf.Abs(defaultArenaHalfWidth);
            }
            return 0f;
        }

        public void OverrideContext(WarningDirectionContext context)
        {
            cachedWarningContext = context;
            hasCachedWarning = true;
        }

        public WarningDirectionContext CaptureWarningContext(Vector3? customOrigin = null, Transform overridePlayer = null)
        {
            Transform activePlayer = overridePlayer != null ? overridePlayer : (playerTransform != null ? playerTransform : FindPlayerTransform());
            Vector3 playerPos = activePlayer != null ? activePlayer.position : Vector3.zero;

            float centerX = ResolveArenaCenterX();
            float baseY = arenaCenterTransform != null
                ? arenaCenterTransform.position.y
                : (customOrigin.HasValue ? customOrigin.Value.y : transform.position.y);
            float baseZ = arenaCenterTransform != null
                ? arenaCenterTransform.position.z
                : (customOrigin.HasValue ? customOrigin.Value.z : transform.position.z);

            Vector3 origin = customOrigin ?? new Vector3(centerX, baseY, baseZ);
            if (!customOrigin.HasValue)
            {
                origin.x = centerX;
            }

            float dxFromCenter = playerPos.x - centerX;
            float sideSign = Mathf.Abs(dxFromCenter) > 0.001f ? Mathf.Sign(dxFromCenter) : 1f;

            cachedWarningContext = new WarningDirectionContext
            {
                warningOrigin = origin,
                playerPosAtWarning = playerPos,
                sideSign = sideSign,
                primarySide = RelativeSide.Near,
                secondarySide = RelativeSide.SameSide
            };
            hasCachedWarning = true;
            return cachedWarningContext;
        }

        public RelativeSide ResolveSideForPoint(Vector3 targetWorldPos, WarningDirectionContext? contextOverride = null)
        {
            WarningDirectionContext ctx = contextOverride ?? (hasCachedWarning ? cachedWarningContext : CaptureWarningContext());

            float distToPlayer = Mathf.Abs(targetWorldPos.x - ctx.playerPosAtWarning.x);
            float distToOppositeWall = Mathf.Abs(targetWorldPos.x - (ctx.sideSign > 0f ? ResolveLeftWallX() : ResolveRightWallX()));
            float distToNearWall = Mathf.Abs(targetWorldPos.x - (ctx.sideSign > 0f ? ResolveRightWallX() : ResolveLeftWallX()));

            float targetDeltaFromCenter = targetWorldPos.x - ResolveArenaCenterX();
            bool sameSideAsPlayer = Mathf.Sign(targetDeltaFromCenter) * ctx.sideSign >= 0f;

            if (sameSideAsPlayer && distToNearWall <= distToOppositeWall)
            {
                return RelativeSide.Near;
            }

            if (!sameSideAsPlayer)
            {
                return RelativeSide.Opposite;
            }

            if (distToPlayer > distToNearWall + 1.5f)
            {
                return RelativeSide.Far;
            }

            return RelativeSide.SameSide;
        }

        public Vector3 GetPositionForSide(RelativeSide side, float nearOffset = 2.5f, float farOffset = 7.0f, float sideOffset = 4.0f, float yPos = 0f, WarningDirectionContext? contextOverride = null)
        {
            WarningDirectionContext ctx = contextOverride ?? (hasCachedWarning ? cachedWarningContext : CaptureWarningContext());
            float sign = ctx.sideSign; // +1 代表操控角色偏右，-1 代表操控角色偏左
            float centerX = ResolveArenaCenterX();
            float nearWallX = sign > 0f ? ResolveRightWallX() : ResolveLeftWallX();
            float farWallX = sign > 0f ? ResolveLeftWallX() : ResolveRightWallX();

            float x = side switch
            {
                RelativeSide.Near => Mathf.Clamp(ctx.playerPosAtWarning.x + sign * nearOffset, ResolveLeftWallX(), ResolveRightWallX()),
                RelativeSide.Far => farWallX,
                RelativeSide.SameSide => nearWallX,
                RelativeSide.Opposite => farWallX,
                _ => centerX
            };

            return new Vector3(x, yPos, ctx.warningOrigin.z);
        }

        private static Transform FindPlayerTransform()
        {
            PlayerController pc = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
            return pc != null ? pc.transform : null;
        }
    }
}