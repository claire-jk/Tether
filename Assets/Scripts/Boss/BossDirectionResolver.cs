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
        [Header("基準參考（留空自動尋找）")]
        [SerializeField] private Transform bossTransform;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private Transform arenaCenterTransform;

        private WarningDirectionContext cachedWarningContext;
        private bool hasCachedWarning;

        public WarningDirectionContext CachedWarningContext => cachedWarningContext;
        public bool HasCachedWarning => hasCachedWarning;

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

        /// <summary>
        /// 在「預警發生當下」呼叫：以操控角色位置為判定基準鎖定方位快照。
        /// </summary>
        public WarningDirectionContext CaptureWarningContext(Vector3? customOrigin = null, Transform overridePlayer = null)
        {
            Transform activePlayer = overridePlayer != null ? overridePlayer : (playerTransform != null ? playerTransform : FindPlayerTransform());
            Vector3 playerPos = activePlayer != null ? activePlayer.position : Vector3.zero;
            Vector3 origin = customOrigin ?? (bossTransform != null ? bossTransform.position : (arenaCenterTransform != null ? arenaCenterTransform.position : transform.position));

            float dx = playerPos.x - origin.x;
            float sideSign = Mathf.Abs(dx) > 0.001f ? Mathf.Sign(dx) : 1f;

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

        /// <summary>
        /// 依據預警時鎖定的操控角色位置，判定某個目標點屬於 近側／遠側／順側／反側。
        /// </summary>
        public RelativeSide ResolveSideForPoint(Vector3 targetWorldPos, WarningDirectionContext? contextOverride = null)
        {
            WarningDirectionContext ctx = contextOverride ?? (hasCachedWarning ? cachedWarningContext : CaptureWarningContext());

            float distToPlayerAtWarning = Mathf.Abs(targetWorldPos.x - ctx.playerPosAtWarning.x);
            float distOriginToPlayer = Mathf.Abs(ctx.warningOrigin.x - ctx.playerPosAtWarning.x);

            // 與操控角色同側且更靠近玩家 -> 近側；反之在較遠側 -> 遠側
            float targetDeltaFromOrigin = targetWorldPos.x - ctx.warningOrigin.x;
            bool sameDirectionAsPlayer = Mathf.Sign(targetDeltaFromOrigin) * ctx.sideSign >= 0f;

            if (sameDirectionAsPlayer && distToPlayerAtWarning <= Mathf.Max(distOriginToPlayer, 1.5f))
            {
                return RelativeSide.Near;
            }

            if (!sameDirectionAsPlayer)
            {
                return RelativeSide.Opposite;
            }

            if (distToPlayerAtWarning > distOriginToPlayer + 1.5f)
            {
                return RelativeSide.Far;
            }

            return RelativeSide.SameSide;
        }

        /// <summary>
        /// 依指定相對方位（近側／遠側／順側／反側）計算場地 X 座標偏移。
        /// </summary>
        public Vector3 GetPositionForSide(RelativeSide side, float nearOffset = 2.5f, float farOffset = 7.0f, float sideOffset = 4.0f, float yPos = 0f, WarningDirectionContext? contextOverride = null)
        {
            WarningDirectionContext ctx = contextOverride ?? (hasCachedWarning ? cachedWarningContext : CaptureWarningContext());
            float sign = ctx.sideSign;

            float x = side switch
            {
                RelativeSide.Near => ctx.playerPosAtWarning.x - sign * nearOffset,
                RelativeSide.Far => ctx.warningOrigin.x - sign * farOffset,
                RelativeSide.SameSide => ctx.warningOrigin.x + sign * sideOffset,
                RelativeSide.Opposite => ctx.warningOrigin.x - sign * sideOffset,
                _ => ctx.warningOrigin.x
            };

            return new Vector3(x, yPos, ctx.warningOrigin.z);
        }

        private static Transform FindPlayerTransform()
        {
            GameObject[] objs = UnityEngine.Object.FindObjectsByType<GameObject>();
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] == null) continue;
                string lower = objs[i].name.ToLowerInvariant();
                if (lower.Contains("player") || lower.Contains("penelope") || lower.Contains("佩妮洛普"))
                {
                    return objs[i].transform;
                }
            }
            return null;
        }
    }
}