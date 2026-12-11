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
        public float sideSign;          // -1 為左，+1 為右
        public float referenceSign;     // 最近一次基準側別：-1 為左牆，+1 為右牆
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
        [Tooltip("只在指定了場地中心或單側牆時使用；都沒指定時改用 ArenaBounds（17.8 寬）")]
        [SerializeField] private float defaultArenaHalfWidth = 8.9f;
        [Tooltip("老卡爾「退到某一側牆邊」時與牆保持的距離（約為身體半寬），避免站進牆裡或掉出場地")]
        [SerializeField] private float bossWallInset = 1.2f;

        private WarningDirectionContext cachedWarningContext;
        private bool hasCachedWarning;
        private float lastReferenceSign = 1f; // -1 左牆，+1 右牆

        public WarningDirectionContext CachedWarningContext => cachedWarningContext;
        public bool HasCachedWarning => hasCachedWarning;
        public float LastReferenceSign => lastReferenceSign;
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
            return Tether.Core.ArenaBounds.LeftX;
        }

        public float ResolveRightWallX()
        {
            if (rightWallTransform != null) return rightWallTransform.position.x;
            if (arenaCenterTransform != null) return arenaCenterTransform.position.x + Mathf.Abs(defaultArenaHalfWidth);
            return Tether.Core.ArenaBounds.RightX;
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
            return Tether.Core.ArenaBounds.MidX;
        }

        public void SetReferenceSign(float sign)
        {
            if (Mathf.Abs(sign) > 0.001f)
            {
                lastReferenceSign = Mathf.Sign(sign);
                cachedWarningContext.referenceSign = lastReferenceSign;
            }
        }

        public float GetWallXBySign(float sign)
        {
            return sign >= 0f ? ResolveRightWallX() : ResolveLeftWallX();
        }

        /// <summary>
        /// 老卡爾要站到某一側牆邊時的 x：取該側牆，往場內退 bossWallInset。
        /// 圓鋸、刮板等從牆面出現的物件仍用 GetPositionForSide（牆的位置本身）。
        /// </summary>
        public float GetBossStandXForSide(RelativeSide side, WarningDirectionContext? contextOverride = null)
        {
            float wallX = GetPositionForSide(side, contextOverride: contextOverride).x;
            float centerX = ResolveArenaCenterX();
            float inward = wallX >= centerX ? -1f : 1f;
            return wallX + inward * Mathf.Abs(bossWallInset);
        }

        public void OverrideContext(WarningDirectionContext context)
        {
            float resolvedRefSign = Mathf.Abs(context.referenceSign) > 0.001f
                ? Mathf.Sign(context.referenceSign)
                : (Mathf.Abs(context.sideSign) > 0.001f ? Mathf.Sign(context.sideSign) : lastReferenceSign);

            lastReferenceSign = resolvedRefSign;
            context.referenceSign = resolvedRefSign;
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
            lastReferenceSign = sideSign;

            cachedWarningContext = new WarningDirectionContext
            {
                warningOrigin = origin,
                playerPosAtWarning = playerPos,
                sideSign = sideSign,
                referenceSign = lastReferenceSign,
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
            float playerSign = Mathf.Abs(ctx.sideSign) > 0.001f ? Mathf.Sign(ctx.sideSign) : 1f;
            float refSign = Mathf.Abs(ctx.referenceSign) > 0.001f ? Mathf.Sign(ctx.referenceSign) : lastReferenceSign;

            float centerX = ResolveArenaCenterX();
            float nearWallX = GetWallXBySign(playerSign);
            float farWallX = GetWallXBySign(-playerSign);
            float sameRefWallX = GetWallXBySign(refSign);
            float oppositeRefWallX = GetWallXBySign(-refSign);

            float x = side switch
            {
                RelativeSide.Near => nearWallX,
                RelativeSide.Far => farWallX,
                RelativeSide.SameSide => sameRefWallX,
                RelativeSide.Opposite => oppositeRefWallX,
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