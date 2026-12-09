#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using Tether.Boss;
using UnityEngine;

namespace Tether.AITesting.Scenarios
{
    /// <summary>多個用例共用的 AI 操作步驟。</summary>
    internal static class AITestSteps
    {
        /// <summary>前方（右側）預設的木樁位置。</summary>
        public static Vector2 TargetAhead(AITestContext ctx, float distance = 5f)
        {
            Vector2 p = ctx.Player != null ? (Vector2)ctx.Player.transform.position : Vector2.zero;
            float floor = ctx.Sandbox != null ? ctx.Sandbox.FloorTopY : p.y - 1f;
            return new Vector2(p.x + distance, floor + 1f);
        }

        /// <summary>生成前方木樁並切到攻擊模式，游標瞄準木樁。</summary>
        public static IEnumerator SetupAttackModeWithTarget(AITestContext ctx, Holder<AIProbeTarget> target, float distance = 5f, float hp = 0f)
        {
            target.Value = ctx.SpawnTarget(TargetAhead(ctx, distance), hp);
            ctx.Input.AimAt(target.Value.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(target.Value.transform);
        }

        /// <summary>等到落地並站穩。</summary>
        public static IEnumerator WaitGrounded(AITestContext ctx, float timeout = 3f)
        {
            yield return ctx.WaitUntil(() => ctx.Player.IsGrounded && Mathf.Abs(ctx.PlayerBody != null ? ctx.PlayerBody.linearVelocity.y : 0f) < 0.05f, timeout);
            yield return ctx.WaitSeconds(0.05f);
        }

        /// <summary>按一次跳躍並量測最高點相對起跳點的高度。</summary>
        public static IEnumerator MeasureJump(AITestContext ctx, Holder<float> apex, float secondJumpDelay = -1f, float sampleSeconds = 1.6f)
        {
            float y0 = ctx.Player.transform.position.y;
            float maxY = y0;
            ctx.Input.Press(KeyCode.Space);
            float pressed = Time.time;
            bool released = false;
            bool secondPressed = false;
            bool secondReleased = false;
            while (Time.time - pressed < sampleSeconds)
            {
                float t = Time.time - pressed;
                maxY = Mathf.Max(maxY, ctx.Player.transform.position.y);
                if (!released && t > 0.05f)
                {
                    ctx.Input.Release(KeyCode.Space);
                    released = true;
                }
                if (secondJumpDelay > 0f && !secondPressed && t >= secondJumpDelay)
                {
                    ctx.Input.Press(KeyCode.Space);
                    secondPressed = true;
                }
                if (secondPressed && !secondReleased && t >= secondJumpDelay + 0.05f)
                {
                    ctx.Input.Release(KeyCode.Space);
                    secondReleased = true;
                }
                if (t > 0.3f && ctx.Player.IsGrounded && (secondJumpDelay < 0f || t > secondJumpDelay + 0.3f)) break;
                yield return null;
            }
            apex.Value = maxY - y0;
        }

        /// <summary>量測一次水平位移（例如滑步）：執行動作後等待 settle 秒。</summary>
        public static IEnumerator MeasureDisplacement(AITestContext ctx, IEnumerator action, float settleSeconds, Holder<float> dx)
        {
            float x0 = ctx.Player.transform.position.x;
            yield return action;
            yield return ctx.WaitSeconds(settleSeconds);
            dx.Value = ctx.Player.transform.position.x - x0;
        }

        /// <summary>讓血量降到指定值（以注入敵方攻擊，走正式受擊流程），並等待無敵結束。</summary>
        public static IEnumerator DamageTo(AITestContext ctx, float targetHp)
        {
            float dmg = ctx.Health.CurrentHealth - targetHp;
            if (dmg > 0f)
            {
                ctx.HitControlledCharacter(dmg, "AI_SETUP_DAMAGE", canBeParried: false);
            }
            yield return ctx.WaitForPlayerNeutral(3f);
            yield return ctx.WaitSeconds(0.1f);
        }

        /// <summary>等待普攻連段完全結束（連段計數歸零且連段冷卻結束）。</summary>
        public static IEnumerator WaitComboIdle(AITestContext ctx)
        {
            yield return ctx.WaitUntil(() => ctx.Shooting.ComboCount == 0, 3f);
            yield return ctx.WaitSeconds(1.2f);
        }

        /// <summary>
        /// Boss 場地準備：玩家放在 Boss 左側（保持場景原本高度）、通知進場、游標瞄準 Boss。
        /// 若場景沒有 Boss 會 Block。
        /// </summary>
        public static IEnumerator PrepareArena(AITestContext ctx, float distance = 8f, bool godMode = false)
        {
            if (!ctx.Require(ctx.Boss != null && ctx.Boss.enabled, "場景中沒有啟用的 BossController")) yield break;
            Vector2 boss = ctx.Boss.transform.position;
            Vector2 p = ctx.Player.transform.position;
            if (Mathf.Abs(p.x - boss.x) > 30f || Mathf.Abs(p.y - boss.y) > 10f)
            {
                ctx.Teleport(new Vector2(boss.x - distance, boss.y + 0.5f));
            }
            ctx.Boss.NotifyPlayerEnteredArena();
            if (godMode && ctx.DevTools != null) ctx.DevTools.GM_SetGodMode(true);
            ctx.Input.AimAt(ctx.Boss.transform);
            yield return WaitGrounded(ctx);
        }

        public static string Vec(Vector2 v) => $"({AITestContext.F(v.x)}, {AITestContext.F(v.y)})";
    }

    /// <summary>協程之間傳遞結果用的容器。</summary>
    public class Holder<T>
    {
        public T Value;
        public Holder() { }
        public Holder(T v) { Value = v; }
    }
}
#endif
