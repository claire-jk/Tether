#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting.Scenarios
{
    // ════════════════════════════════════════════════════════════
    // 00 總覽：按鍵表、預輸入、行動中斷表
    // ════════════════════════════════════════════════════════════

    public class T00_01A_KeyTableAttackMode : AITestScenario
    {
        public override string Id => "00-01A";
        public override string Title => "攻擊模式逐一按下按鍵表的每個按鍵，反應與按鍵表一致";
        public override string SpecRef => "00 總覽 0.4 按鍵表（攻擊模式）";
        public override float TimeoutSec => 40f;

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 7f);
            if (!ctx.Require(ctx.Mode == GameControlState.Deployed, "無法以 E 進入攻擊模式")) yield break;

            // A/D：移動
            float x0 = ctx.Player.transform.position.x;
            yield return ctx.Input.MoveFor(-1, 0.4f);
            yield return ctx.WaitSeconds(0.2f);
            ctx.Check("A：向左移動", ctx.Player.transform.position.x < x0 - 0.5f, "x 減少 > 0.5", $"Δx={AITestContext.F(ctx.Player.transform.position.x - x0)}");

            // Space：跳躍（無二段跳）
            Holder<float> single = new Holder<float>();
            yield return AITestSteps.MeasureJump(ctx, single);
            yield return AITestSteps.WaitGrounded(ctx);
            Holder<float> doubleTry = new Holder<float>();
            yield return AITestSteps.MeasureJump(ctx, doubleTry, secondJumpDelay: 0.3f);
            ctx.Check("Space：跳躍", single.Value > 1f, "> 1 u", $"{AITestContext.F(single.Value)} u");
            ctx.Check("Space：攻擊模式無二段跳", doubleTry.Value <= single.Value * 1.15f + 0.05f,
                $"≤ 一段跳 {AITestContext.F(single.Value)} u", $"{AITestContext.F(doubleTry.Value)} u");
            yield return AITestSteps.WaitGrounded(ctx);

            // Shift + D：滑步
            ctx.ClearAllCooldowns();
            Holder<float> dx = new Holder<float>();
            yield return AITestSteps.MeasureDisplacement(ctx, ctx.Input.DashTap(1), 0.4f, dx);
            ctx.Check("Shift＋D：滑步向右", dx.Value > 2f, "Δx ≈ 3.2", $"Δx={AITestContext.F(dx.Value)}");

            // 只按 Shift 不按方向：不執行滑步（3.1 特殊狀況）
            ctx.ClearAllCooldowns();
            float xs = ctx.Player.transform.position.x;
            yield return ctx.Input.Tap(KeyCode.LeftShift, 3);
            yield return ctx.WaitSeconds(0.4f);
            ctx.Check("只按 Shift 不執行滑步", Mathf.Abs(ctx.Player.transform.position.x - xs) < 0.3f, "|Δx| < 0.3", $"Δx={AITestContext.F(ctx.Player.transform.position.x - xs)}");

            // 左鍵：普攻彈
            ctx.Input.AimAt(target.Value.transform);
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.2f);
            ctx.Check("左鍵單點：射出普攻彈", ctx.Bullets.CountSince(t, b => b.IsNormal) >= 1, "≥ 1 發", $"{ctx.Bullets.CountSince(t, b => b.IsNormal)} 發");
            yield return AITestSteps.WaitComboIdle(ctx);

            // 右鍵：功能彈
            t = Time.time;
            yield return ctx.Input.Click(1);
            yield return ctx.WaitSeconds(0.2f);
            ctx.Check("右鍵：射出功能彈", ctx.Bullets.CountSince(t, b => b.IsFunctional) == 1, "1 發", $"{ctx.Bullets.CountSince(t, b => b.IsFunctional)} 發");

            // R：取出／收回陣勢彈
            yield return ctx.Input.Tap(KeyCode.R);
            ctx.CheckEqual("R：取出陣勢彈", FormationState.Ready, ctx.Shooting.CurrentFormationState);
            yield return ctx.Input.Tap(KeyCode.R);
            ctx.CheckEqual("再按 R：收回陣勢彈", FormationState.Normal, ctx.Shooting.CurrentFormationState);

            // Q：回復
            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.1f);
            ctx.Check("Q：開始回復讀條", ctx.Player.IsHealing, "讀條中", ctx.Player.IsHealing ? "讀條中" : "未讀條");
            yield return ctx.WaitUntil(() => !ctx.Player.IsHealing, 3f);

            // E：收回諾拉
            ctx.ClearAllCooldowns();
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.2f);
            ctx.CheckEqual("E：收回諾拉（切換至防禦模式）", GameControlState.Recalled, ctx.Mode);
        }
    }

    public class T00_01B_KeyTableDefenseMode : AITestScenario
    {
        public override string Id => "00-01B";
        public override string Title => "防禦模式逐一按下按鍵表的每個按鍵，反應與按鍵表一致";
        public override string SpecRef => "00 總覽 0.4 按鍵表（防禦模式）";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 8f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            if (!ctx.Require(ctx.Mode == GameControlState.Recalled, "無法進入防禦模式")) yield break;

            // A/D：諾拉移動（最高 12 u/s，明顯快於佩妮洛普的 5 u/s）
            float maxSpeed = 0f;
            ctx.Input.Move(1);
            yield return ctx.Sample(0.6f, _ => maxSpeed = Mathf.Max(maxSpeed, Mathf.Abs(ctx.PlayerBody.linearVelocity.x)));
            ctx.Input.Move(0);
            ctx.CheckApprox("D：諾拉地面最高速度", 12f, maxSpeed, 0.6f, "u/s");
            yield return ctx.WaitSeconds(0.3f);

            // Space：跳躍＋二段跳
            Holder<float> single = new Holder<float>();
            yield return AITestSteps.MeasureJump(ctx, single);
            yield return AITestSteps.WaitGrounded(ctx);
            Holder<float> both = new Holder<float>();
            yield return AITestSteps.MeasureJump(ctx, both, secondJumpDelay: 0.35f, sampleSeconds: 2.5f);
            ctx.Check("Space 空中再按：二段跳", both.Value > single.Value * 1.4f, $"> 一段跳 {AITestContext.F(single.Value)} u ×1.4", $"{AITestContext.F(both.Value)} u");
            yield return AITestSteps.WaitGrounded(ctx);

            // Shift＋D：衝刺
            ctx.ClearAllCooldowns();
            Holder<float> dx = new Holder<float>();
            yield return AITestSteps.MeasureDisplacement(ctx, ctx.Input.DashTap(1), 0.4f, dx);
            ctx.Check("Shift＋D：衝刺", dx.Value > 2f, "Δx ≈ 3.2（16 u/s × 0.2 s）", $"Δx={AITestContext.F(dx.Value)}");

            // 左鍵（未取得上挑、下壓）、右鍵、R：無反應
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.Input.Click(1);
            yield return ctx.Input.Tap(KeyCode.R);
            yield return ctx.WaitSeconds(0.3f);
            ctx.CheckEqual("左鍵：防禦模式不射擊", 0, ctx.Bullets.CountSince(t));
            ctx.CheckEqual("R：防禦模式不取出陣勢彈", FormationState.Normal, ctx.Shooting.CurrentFormationState);

            // Q：回復
            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.1f);
            ctx.Check("Q：開始回復讀條", ctx.Player.IsHealing, "讀條中", ctx.Player.IsHealing ? "讀條中" : "未讀條");
            yield return ctx.WaitUntil(() => !ctx.Player.IsHealing, 3f);

            // E：放出諾拉
            ctx.ClearAllCooldowns();
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.2f);
            ctx.CheckEqual("E：放出諾拉（切換至攻擊模式）", GameControlState.Deployed, ctx.Mode);
        }
    }

    public class T00_02_PreInputWithinWindow : AITestScenario
    {
        public override string Id => "00-02";
        public override string Title => "行動進行中，在預輸入時間內輸入下一個指令 → 行動結束時執行";
        public override string SpecRef => "00 總覽 0.4 預輸入";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return AITestSteps.WaitGrounded(ctx);

            // 衝刺 0.2 秒；衝刺開始 0.1 秒後（剩 0.1 秒，在 0.15 秒窗口內）按跳躍
            float dashStart = -1f, dashEnd = -1f, jumpAt = -1f;
            ctx.Input.Press(KeyCode.D);
            yield return null;
            ctx.Input.Press(KeyCode.LeftShift);
            float startT = Time.time;
            bool spacePressed = false;
            while (Time.time - startT < 1.2f)
            {
                bool dashing = ctx.PlayerIsDashing;
                if (dashing && dashStart < 0f) dashStart = Time.time;
                if (!dashing && dashStart > 0f && dashEnd < 0f) dashEnd = Time.time;
                if (dashStart > 0f && !spacePressed && Time.time - dashStart >= 0.1f)
                {
                    ctx.Input.Press(KeyCode.Space);
                    spacePressed = true;
                }
                if (spacePressed && Time.time - dashStart > 0.16f) ctx.Input.Release(KeyCode.Space);
                if (jumpAt < 0f && ctx.PlayerBody.linearVelocity.y > 2f) jumpAt = Time.time;
                if (Time.time - startT > 0.05f) { ctx.Input.Release(KeyCode.LeftShift); ctx.Input.Release(KeyCode.D); }
                yield return null;
            }

            if (!ctx.Require(dashStart > 0f, "衝刺沒有啟動，無法建立「行動進行中」的前置條件")) yield break;
            ctx.Check("預輸入的跳躍有被執行", jumpAt > 0f, "跳躍", jumpAt > 0f ? "有跳躍" : "沒有跳躍");
            if (jumpAt > 0f && dashEnd > 0f)
            {
                ctx.Check("跳躍在衝刺結束時才執行（不中斷衝刺）", jumpAt >= dashEnd - 0.02f && jumpAt - dashEnd <= 0.12f,
                    "衝刺結束後 0～0.12 秒內", $"衝刺結束 {AITestContext.F(dashEnd - dashStart)}s，跳躍 {AITestContext.F(jumpAt - dashStart)}s");
            }
        }
    }

    public class T00_03_PreInputTooEarly : AITestScenario
    {
        public override string Id => "00-03";
        public override string Title => "行動結束前、早於預輸入時間就輸入下一個指令 → 不執行";
        public override string SpecRef => "00 總覽 0.4 預輸入";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return AITestSteps.WaitGrounded(ctx);

            // 蓄力衝刺 0.35 秒；開始 0.05 秒後按跳躍（距離結束 0.3 秒 > 0.15 秒）
            ctx.Input.Press(KeyCode.LeftShift);
            yield return ctx.WaitSeconds(0.55f);
            ctx.Input.Press(KeyCode.D);
            yield return null;
            ctx.Input.Release(KeyCode.LeftShift);

            float dashStart = -1f, dashEnd = -1f;
            bool jumped = false, pressed = false;
            float t0 = Time.time;
            while (Time.time - t0 < 1.4f)
            {
                bool dashing = ctx.PlayerIsDashing;
                if (dashing && dashStart < 0f) dashStart = Time.time;
                if (!dashing && dashStart > 0f && dashEnd < 0f) dashEnd = Time.time;
                if (dashStart > 0f && !pressed && Time.time - dashStart >= 0.05f)
                {
                    ctx.Input.Press(KeyCode.Space);
                    pressed = true;
                }
                if (pressed && Time.time - dashStart > 0.1f) ctx.Input.Release(KeyCode.Space);
                if (Time.time - t0 > 0.1f) ctx.Input.Release(KeyCode.D);
                if (ctx.PlayerBody.linearVelocity.y > 2f) jumped = true;
                yield return null;
            }

            if (!ctx.Require(dashStart > 0f, "蓄力衝刺沒有啟動")) yield break;
            ctx.Note($"蓄力衝刺持續 {AITestContext.F((dashEnd > 0f ? dashEnd : Time.time) - dashStart)} 秒");
            ctx.Check("過早輸入的跳躍被丟棄", !jumped, "不跳躍", jumped ? "有跳躍" : "不跳躍");
        }
    }

    public class T00_04A_ComboInterrupts : AITestScenario
    {
        public override string Id => "00-04A";
        public override string Title => "中斷表：普攻連段被跳躍、滑步、Q、E、R、右鍵、受擊中斷 → 連段計數歸零";
        public override string SpecRef => "00 總覽 0.4 行動中斷表（普攻連段）";
        public override float TimeoutSec => 60f;

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            if (!ctx.Require(ctx.Mode == GameControlState.Deployed, "無法進入攻擊模式")) yield break;

            yield return Case(ctx, "跳躍", ctx.Input.Tap(KeyCode.Space));
            yield return Case(ctx, "滑步", ctx.Input.DashTap(-1));
            yield return Case(ctx, "Q 回復", ctx.Input.Tap(KeyCode.Q));
            yield return ctx.WaitUntil(() => !ctx.Player.IsHealing, 3f);
            yield return Case(ctx, "R 陣勢彈", ctx.Input.Tap(KeyCode.R));
            if (ctx.Shooting.CurrentFormationState == FormationState.Ready) yield return ctx.Input.Tap(KeyCode.R);
            yield return Case(ctx, "右鍵功能彈", ctx.Input.Click(1));
            yield return Case(ctx, "受擊", Hit(ctx));
            yield return Case(ctx, "E 切換", ctx.Input.Tap(KeyCode.E));
        }

        private static IEnumerator Hit(AITestContext ctx)
        {
            ctx.HitControlledCharacter(5f, "AI_INTERRUPT_HIT", canBeParried: false);
            yield return null;
        }

        private static IEnumerator Case(AITestContext ctx, string label, IEnumerator interrupter)
        {
            yield return AITestSteps.WaitGrounded(ctx);
            yield return ctx.WaitForPlayerNeutral();
            ctx.ClearAllCooldowns();
            yield return AITestSteps.WaitComboIdle(ctx);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.05f);
            int before = ctx.Shooting.ComboCount;
            yield return interrupter;
            yield return ctx.WaitSeconds(0.05f);
            int after = ctx.Shooting.ComboCount;
            ctx.Check($"{label} 中斷普攻連段", before >= 1 && after == 0, "中斷前 ≥1、中斷後 0", $"{before} → {after}");
        }
    }

    public class T00_04B_HealInterrupts : AITestScenario
    {
        public override string Id => "00-04B";
        public override string Title => "中斷表：Q 回復讀條被任何行動或受擊中斷 → 不回復、不扣次數";
        public override string SpecRef => "00 總覽 0.4 行動中斷表（Q 回復讀條）、01 1.3";
        public override float TimeoutSec => 80f;

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            if (!ctx.Require(ctx.Mode == GameControlState.Deployed, "無法進入攻擊模式")) yield break;

            yield return Case(ctx, "移動", ctx.Input.MoveFor(-1, 0.15f));
            yield return Case(ctx, "跳躍", ctx.Input.Tap(KeyCode.Space));
            yield return Case(ctx, "滑步", ctx.Input.DashTap(-1));
            yield return Case(ctx, "射擊", ctx.Input.Click(0));
            yield return Case(ctx, "R", ctx.Input.Tap(KeyCode.R));
            if (ctx.Shooting.CurrentFormationState == FormationState.Ready) yield return ctx.Input.Tap(KeyCode.R);
            yield return Case(ctx, "右鍵", ctx.Input.Click(1));
            yield return Case(ctx, "受擊", HitDuringHeal(ctx), expectHpDrop: true);
            yield return Case(ctx, "E 切換", ctx.Input.Tap(KeyCode.E));
        }

        private static IEnumerator HitDuringHeal(AITestContext ctx)
        {
            ctx.HitControlledCharacter(5f, "AI_HEAL_INTERRUPT", canBeParried: false);
            yield return null;
        }

        private static IEnumerator Case(AITestContext ctx, string label, IEnumerator interrupter, bool expectHpDrop = false)
        {
            yield return AITestSteps.WaitGrounded(ctx);
            yield return ctx.WaitForPlayerNeutral();
            ctx.ClearAllCooldowns();
            ctx.RestoreAtRestPoint();
            yield return AITestSteps.DamageTo(ctx, 50f);
            float hp = ctx.Health.CurrentHealth;
            int charges = ctx.Health.CurrentHealCharges;

            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.5f);
            bool wasHealing = ctx.Player.IsHealing;
            yield return interrupter;
            yield return ctx.WaitSeconds(0.1f);
            bool stillHealing = ctx.Player.IsHealing;
            yield return ctx.WaitSeconds(2.0f);

            float hpAfter = ctx.Health.CurrentHealth;
            int chargesAfter = ctx.Health.CurrentHealCharges;
            bool hpOk = expectHpDrop ? hpAfter < hp : Mathf.Approximately(hpAfter, hp);
            ctx.Check($"{label}：讀條被中斷", wasHealing && !stillHealing, "讀條中 → 中斷", $"{(wasHealing ? "讀條中" : "未讀條")} → {(stillHealing ? "仍在讀條" : "中斷")}");
            ctx.Check($"{label}：不回復、不扣次數", hpOk && chargesAfter == charges,
                $"血量{(expectHpDrop ? "僅受到傷害" : $" {AITestContext.F(hp)}")}、次數 {charges}", $"血量 {AITestContext.F(hpAfter)}、次數 {chargesAfter}");
            if (ctx.Mode != GameControlState.Deployed) yield return ctx.EnsureMode(GameControlState.Deployed);
        }
    }

    public class T00_04C_FormationReadySurvives : AITestScenario
    {
        public override string Id => "00-04C";
        public override string Title => "中斷表：陣勢彈取出狀態不被 E 切換、Q 回復中斷";
        public override string SpecRef => "00 總覽 0.4 行動中斷表（陣勢彈取出狀態）、03 3.5";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            if (!ctx.Require(ctx.Mode == GameControlState.Deployed, "無法進入攻擊模式")) yield break;

            yield return ctx.Input.Tap(KeyCode.R);
            if (!ctx.Require(ctx.Shooting.CurrentFormationState == FormationState.Ready, "R 未進入取出狀態")) yield break;

            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.1f);
            ctx.CheckEqual("Q 回復後取出狀態保留", FormationState.Ready, ctx.Shooting.CurrentFormationState);
            yield return ctx.WaitUntil(() => !ctx.Player.IsHealing, 3f);

            yield return ctx.EnsureMode(GameControlState.Recalled);
            ctx.CheckEqual("E 收回後取出狀態保留", FormationState.Ready, ctx.Shooting.CurrentFormationState);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.CheckEqual("再放出後取出狀態仍保留", FormationState.Ready, ctx.Shooting.CurrentFormationState);

            // 取出狀態下按左鍵：射出陣勢彈而不是普攻彈
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.2f);
            ctx.Check("取出狀態下左鍵射出陣勢彈", ctx.Bullets.CountSince(t, b => b.IsFormation) == 1 && ctx.Bullets.CountSince(t, b => b.IsNormal) == 0,
                "陣勢彈 1、普攻彈 0", $"陣勢彈 {ctx.Bullets.CountSince(t, b => b.IsFormation)}、普攻彈 {ctx.Bullets.CountSince(t, b => b.IsNormal)}");
        }
    }

    public class T00_04D_HitDuringDash : AITestScenario
    {
        public override string Id => "00-04D";
        public override string Title => "中斷表：滑步／衝刺中受擊照常扣血、位移照常跑完，受擊硬直在位移結束後才開始";
        public override string SpecRef => "00 總覽 0.4 行動中斷表（滑步、衝刺）、03 3.1、05 5.1";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return AITestSteps.WaitGrounded(ctx);
            float hp0 = ctx.Health.CurrentHealth;

            // 先量一次不受擊的衝刺距離作為基準
            ctx.ClearAllCooldowns();
            Holder<float> baseline = new Holder<float>();
            yield return AITestSteps.MeasureDisplacement(ctx, ctx.Input.DashTap(1), 0.4f, baseline);

            ctx.ClearAllCooldowns();
            float x0 = ctx.Player.transform.position.x;
            ctx.Input.Press(KeyCode.D);
            yield return null;
            ctx.Input.Press(KeyCode.LeftShift);
            AIWait w = ctx.WaitUntil(() => ctx.PlayerIsDashing, 0.5f);
            yield return w;
            ctx.Input.Release(KeyCode.LeftShift);
            ctx.Input.Release(KeyCode.D);
            if (!ctx.Require(!w.TimedOut, "衝刺沒有啟動")) yield break;

            yield return ctx.WaitSeconds(0.05f);
            ctx.HitControlledCharacter(10f, "AI_HIT_DURING_DASH", canBeParried: false);
            bool stunnedWhileDashing = false;
            while (ctx.PlayerIsDashing)
            {
                if (ctx.Player.IsHitStunned) stunnedWhileDashing = true;
                yield return null;
            }
            bool stunnedAfter = false;
            yield return ctx.Sample(0.1f, _ => stunnedAfter |= ctx.Player.IsHitStunned);
            yield return ctx.WaitSeconds(0.3f);
            float dx = ctx.Player.transform.position.x - x0;

            ctx.CheckApprox("衝刺中受擊照常扣血", hp0 - 10f, ctx.Health.CurrentHealth, 0.01f);
            ctx.CheckApprox("衝刺位移照常跑完", baseline.Value, dx, 0.5f, "u");
            ctx.Check("衝刺期間不進入受擊硬直", !stunnedWhileDashing, "否", stunnedWhileDashing ? "是" : "否");
            ctx.Check("衝刺結束後進入受擊硬直", stunnedAfter, "是", stunnedAfter ? "是" : "否");
        }
    }

    public class T00_05_RightClickInDefense : AITestScenario
    {
        public override string Id => "00-05";
        public override string Title => "防禦模式按右鍵 → 無反應，也不會在切換後被執行";
        public override string SpecRef => "00 總覽 0.4（當前模式不可用的按鍵直接忽略）";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 6f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Recalled);

            float t = Time.time;
            yield return ctx.Input.Click(1);
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitUntil(() => !ctx.Partner.IsBallFlying && !ctx.Partner.IsExpandingDeploy, 3f);
            yield return ctx.WaitSeconds(0.8f);

            ctx.CheckEqual("切換後沒有射出功能彈", 0, ctx.Bullets.CountSince(t, b => b.IsFunctional));
            FunctionalBulletType ab = ctx.Shooting.ActiveFunctionalBullet;
            ctx.Check("功能彈沒有進入冷卻", !ctx.Shooting.IsFunctionalBulletOnCooldown(ab), "不在冷卻", $"剩餘 {AITestContext.F(ctx.Shooting.GetFunctionalBulletCooldownRemaining(ab))}s");
        }
    }

    // ════════════════════════════════════════════════════════════
    // 01 戰鬥基礎規則
    // ════════════════════════════════════════════════════════════

    public class T01_01_SingleTargetHit : AITestScenario
    {
        public override string Id => "01-01";
        public override string Title => "兩個敵人重疊，射出一發子彈穿過兩者 → 只有一個敵人受傷";
        public override string SpecRef => "01 戰鬥基礎規則 1.1 命中判定";

        public override IEnumerator Run(AITestContext ctx)
        {
            Vector2 pos = AITestSteps.TargetAhead(ctx, 5f);
            AIProbeTarget a = ctx.SpawnTarget(pos, 0f, "AI_Overlap_A");
            AIProbeTarget b = ctx.SpawnTarget(pos + new Vector2(0.3f, 0f), 0f, "AI_Overlap_B");
            ctx.Input.AimAt(a.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(a.transform);
            a.ClearHits();
            b.ClearHits();

            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(1.0f);

            int hits = a.CountHits(AIProbeTarget.IsNormalBulletHit) + b.CountHits(AIProbeTarget.IsNormalBulletHit);
            ctx.CheckEqual("一發普攻彈只命中一個敵人", 1, hits);
        }
    }

    public class T01_02_NoraImmuneInAttackMode : AITestScenario
    {
        public override string Id => "01-02";
        public override string Title => "攻擊模式讓敵方攻擊打在諾拉身上 → 諾拉不受傷，血量不變";
        public override string SpecRef => "01 戰鬥基礎規則 1.1（攻擊模式中的諾拉不會受到傷害）";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 4f));
            yield return ctx.EnsureMode(GameControlState.Deployed);
            float hp = ctx.Health.CurrentHealth;
            CombatHitInfo hit = new CombatHitInfo(20f, 0f, 0.2f, DamageSourceType.EnemyAttack, target.gameObject, Vector2.left, true, "AI_HIT_NORA");
            CombatHitUtility.SendHit(ctx.Partner.gameObject, hit);
            yield return ctx.WaitSeconds(0.2f);
            ctx.CheckApprox("命中諾拉後共用血量不變", hp, ctx.Health.CurrentHealth, 0.001f);
            ctx.Check("佩妮洛普沒有進入受擊無敵", !ctx.Player.IsDamageInvincible, "否", ctx.Player.IsDamageInvincible ? "是" : "否");
        }
    }

    public class T01_03_InvincibilityAfterHit : AITestScenario
    {
        public override string Id => "01-03";
        public override string Title => "剛受擊，受擊無敵時間內再次被擊中 → 不扣血；1 秒後恢復受傷";
        public override string SpecRef => "01 戰鬥基礎規則 1.1 受擊無敵時間 1 秒";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return AITestSteps.WaitGrounded(ctx);
            float hp0 = ctx.Health.CurrentHealth;
            ctx.HitControlledCharacter(10f, "AI_IFRAME_1", false);
            yield return ctx.WaitSeconds(0.5f);
            ctx.HitControlledCharacter(10f, "AI_IFRAME_2", false);
            yield return null;
            ctx.CheckApprox("無敵中再次被擊中不扣血", hp0 - 10f, ctx.Health.CurrentHealth, 0.001f);
            yield return ctx.WaitSeconds(0.6f);
            ctx.HitControlledCharacter(10f, "AI_IFRAME_3", false);
            yield return null;
            ctx.CheckApprox("無敵結束（>1 秒）後再次受傷", hp0 - 20f, ctx.Health.CurrentHealth, 0.001f);
        }
    }

    public class T01_06_HealChargeLimit : AITestScenario
    {
        public override string Id => "01-06";
        public override string Title => "回復次數 3，連續使用 4 次 Q → 前 3 次回復，第 4 次無反應";
        public override string SpecRef => "01 戰鬥基礎規則 1.3 血量與回復";
        public override float TimeoutSec => 40f;

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return AITestSteps.WaitGrounded(ctx);
            yield return AITestSteps.DamageTo(ctx, 10f);
            float max = ctx.Health.MaxHealth;
            float[] expected = { Mathf.Min(max, 10f + 40f), Mathf.Min(max, 50f + 40f), max };
            for (int i = 0; i < 3; i++)
            {
                float before = ctx.Health.CurrentHealth;
                yield return ctx.Input.Tap(KeyCode.Q);
                yield return ctx.WaitSeconds(1.0f);
                ctx.CheckApprox($"第 {i + 1} 次 Q：讀條 1 秒時尚未回復", before, ctx.Health.CurrentHealth, 0.001f);
                yield return ctx.WaitUntil(() => !ctx.Player.IsHealing, 2f);
                yield return ctx.WaitSeconds(0.1f);
                ctx.CheckApprox($"第 {i + 1} 次 Q：讀條完成回復 40% 最大血量（不超過上限）", expected[i], ctx.Health.CurrentHealth, 0.01f);
                ctx.CheckEqual($"第 {i + 1} 次 Q 後剩餘次數", 2 - i, ctx.Health.CurrentHealCharges);
            }

            yield return AITestSteps.DamageTo(ctx, 60f);
            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.2f);
            ctx.Check("第 4 次 Q 無反應（不讀條）", !ctx.Player.IsHealing, "不讀條", ctx.Player.IsHealing ? "讀條中" : "不讀條");
            yield return ctx.WaitSeconds(2.2f);
            ctx.CheckApprox("第 4 次 Q 不回復", 60f, ctx.Health.CurrentHealth, 0.01f);
        }
    }

    public class T01_06B_HealAtFullHp : AITestScenario
    {
        public override string Id => "01-06B";
        public override string Title => "滿血時按 Q → 照常讀條並扣次數，超出上限的回復無效";
        public override string SpecRef => "01 戰鬥基礎規則 1.3 特殊狀況處理";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return AITestSteps.WaitGrounded(ctx);
            int charges = ctx.Health.CurrentHealCharges;
            yield return ctx.Input.Tap(KeyCode.Q);
            yield return ctx.WaitSeconds(0.1f);
            ctx.Check("滿血時仍開始讀條", ctx.Player.IsHealing, "讀條中", ctx.Player.IsHealing ? "讀條中" : "未讀條");
            yield return ctx.WaitSeconds(2.2f);
            ctx.CheckEqual("滿血時仍扣 1 次回復", charges - 1, ctx.Health.CurrentHealCharges);
            ctx.CheckApprox("血量不超過最大值", ctx.Health.MaxHealth, ctx.Health.CurrentHealth, 0.001f);
        }
    }

    public class T01_08_SwitchKeepsHealth : AITestScenario
    {
        public override string Id => "01-08";
        public override string Title => "切換模式前後血量相同（兩種模式共用一條血）";
        public override string SpecRef => "01 戰鬥基礎規則 1.3、02 2.3";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 4f));
            yield return AITestSteps.DamageTo(ctx, 63f);
            float hp = ctx.Health.CurrentHealth;
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.CheckApprox("放出後血量相同", hp, ctx.Health.CurrentHealth, 0.001f);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            ctx.CheckApprox("收回後血量相同", hp, ctx.Health.CurrentHealth, 0.001f);
            ctx.CheckApprox("諾拉顯示的血量與佩妮洛普相同", ctx.Health.CurrentHealth, ctx.Partner.CurrentHealth, 0.001f);
        }
    }

    public class T01_09_WitherStacks : AITestScenario
    {
        public override string Id => "01-09";
        public override string Title => "報喪彈連續命中 6 次 → 層數停在 5，每次命中都刷新剩餘時間";
        public override string SpecRef => "01 戰鬥基礎規則 1.4 狀態效果、03 3.4 AB_Wither";
        public override float TimeoutSec => 60f;

        public override IEnumerator Run(AITestContext ctx)
        {
            WeaponConfig wither = AITestContext.FindWeapon("AB_Wither");
            if (!ctx.Require(wither != null, "找不到 AB_Wither 配置")) yield break;
            if (!ctx.Require(ctx.EquipAtRestPoint(1, wither), "無法裝備 AB_Wither")) yield break;

            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 5f));
            StatusEffectSystem status = target.gameObject.AddComponent<StatusEffectSystem>();
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(target.transform);

            for (int i = 1; i <= 6; i++)
            {
                ctx.ClearAllCooldowns();
                float before = MourningRemaining(status);
                yield return ctx.Input.Click(1);
                AIWait w = ctx.WaitUntil(() => MourningStacks(status) >= Mathf.Min(i, 5) && MourningRemaining(status) > 24.5f, 2f);
                yield return w;
                ctx.Note($"第 {i} 發：層數 {MourningStacks(status)}，剩餘 {AITestContext.F(MourningRemaining(status))}s（命中前 {AITestContext.F(before)}s）");
                if (i < 6) yield return ctx.WaitSeconds(1.2f);
            }
            ctx.CheckEqual("6 次命中後層數停在 5", 5, MourningStacks(status));
            ctx.Check("第 6 次命中仍刷新剩餘時間", MourningRemaining(status) > 24f, "≈ 25 秒", $"{AITestContext.F(MourningRemaining(status))} 秒");
        }

        public static int MourningStacks(StatusEffectSystem s)
        {
            foreach (ActiveStatusEffect e in s.ActiveEffects)
            {
                if (e.Type == StatusEffectType.MourningMark) return e.Stacks;
            }
            return 0;
        }

        public static float MourningRemaining(StatusEffectSystem s)
        {
            foreach (ActiveStatusEffect e in s.ActiveEffects)
            {
                if (e.Type == StatusEffectType.MourningMark) return e.RemainingDuration;
            }
            return 0f;
        }
    }

    public class T01_10_CooldownPersistsAcrossSwitch : AITestScenario
    {
        public override string Id => "01-10";
        public override string Title => "功能彈冷卻中切換模式後再切回 → 剩餘冷卻與不切換時相同";
        public override string SpecRef => "01 戰鬥基礎規則 1.5 冷卻";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            FunctionalBulletType ab = ctx.Shooting.ActiveFunctionalBullet;
            yield return ctx.Input.Click(1);
            yield return ctx.WaitSeconds(0.1f);
            float r0 = ctx.Shooting.GetFunctionalBulletCooldownRemaining(ab);
            float t0 = Time.time;
            if (!ctx.Require(r0 > 3f, $"功能彈沒有進入冷卻（剩餘 {r0}）")) yield break;

            ctx.Cooldowns.StartCooldown("Switch_E", 0.01f);
            yield return ctx.WaitSeconds(0.05f);
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.2f);
            GameControlState mid = ctx.Mode;
            yield return ctx.WaitSeconds(1.4f);
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(1.2f);

            float elapsed = Time.time - t0;
            float r1 = ctx.Shooting.GetFunctionalBulletCooldownRemaining(ab);
            ctx.CheckEqual("中途確實切到防禦模式", GameControlState.Recalled, mid);
            ctx.CheckEqual("最後切回攻擊模式", GameControlState.Deployed, ctx.Mode);
            ctx.CheckApprox("切換後剩餘冷卻 ＝ 原剩餘 − 經過時間", r0 - elapsed, r1, 0.1f, "s");
        }
    }
}
#endif
