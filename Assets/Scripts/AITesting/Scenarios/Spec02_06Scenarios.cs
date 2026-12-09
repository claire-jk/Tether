#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting.Scenarios
{
    internal static class FireSteps
    {
        /// <summary>按住左鍵 seconds 秒，回傳期間每發普攻彈的生成時間。</summary>
        public static IEnumerator HoldFireAndRecord(AITestContext ctx, float seconds, List<float> times)
        {
            float t0 = Time.time;
            ctx.Input.HoldFire();
            yield return ctx.WaitSeconds(seconds);
            ctx.Input.ReleaseFire();
            yield return ctx.WaitSeconds(0.1f);
            times.Clear();
            times.AddRange(ctx.Bullets.Since(t0, b => b.IsNormal).Select(b => b.Time));
        }

        public static List<float> Intervals(List<float> times)
        {
            List<float> r = new List<float>();
            for (int i = 1; i < times.Count; i++) r.Add(times[i] - times[i - 1]);
            return r;
        }

        /// <summary>檢查連射節奏：段內間隔 shot、段末（每 combo 發）間隔 shot + cooldown。</summary>
        public static void CheckCadence(AITestContext ctx, List<float> times, int combo, float shot, float comboCooldown, string label)
        {
            List<float> iv = Intervals(times);
            if (!ctx.Require(iv.Count >= combo + 1, $"{label}：射出的普攻彈太少（{times.Count} 發）")) return;
            List<float> inCombo = new List<float>();
            List<float> between = new List<float>();
            for (int i = 0; i < iv.Count; i++)
            {
                if ((i + 1) % combo == 0) between.Add(iv[i]);
                else inCombo.Add(iv[i]);
            }
            ctx.Note($"{label} 間隔：{string.Join(", ", iv.Select(AITestContext.F))}");
            float frame = Mathf.Max(Time.fixedDeltaTime, 1f / 60f) * 1.5f;
            if (inCombo.Count > 0) ctx.CheckApprox($"{label}：連段內射擊間隔", shot, inCombo.Average(), frame, "s");
            if (between.Count > 0) ctx.CheckApprox($"{label}：第 {combo} 發後到下一輪（間隔＋連段冷卻）", shot + comboCooldown, between.Average(), frame + 0.02f, "s");
        }

        public static IEnumerator EquipNormalBullet(AITestContext ctx, string id)
        {
            WeaponConfig w = AITestContext.FindWeapon(id);
            if (!ctx.Require(w != null, $"找不到 {id} 配置")) yield break;
            if (!ctx.Require(ctx.EquipAtRestPoint(0, w), $"無法裝備 {id}")) yield break;
            yield return null;
        }
    }

    // ════════════════════════════════════════════════════════════
    // 02 切換系統
    // ════════════════════════════════════════════════════════════

    public class T02_01_BallFliesToTarget : AITestScenario
    {
        public override string Id => "02-01";
        public override string Title => "放出諾拉時游標指向反方向 → 球仍飛向目標";
        public override string SpecRef => "02 切換系統 2.1 放出";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 7f));
            ctx.Input.AimAt((Vector2)ctx.Player.transform.position + new Vector2(-10f, 3f));
            yield return ctx.EnsureMode(GameControlState.Recalled);
            ctx.Input.AimAt((Vector2)ctx.Player.transform.position + new Vector2(-10f, 3f));
            float x0 = ctx.Partner.transform.position.x;
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitUntil(() => ctx.Partner.IsBallFlying, 0.5f);
            yield return ctx.WaitSeconds(0.25f);
            float x1 = ctx.Partner.transform.position.x;
            yield return ctx.WaitUntil(() => !ctx.Partner.IsBallFlying, 2f);
            ctx.Check("球朝目標（右側）飛，而不是游標（左側）", x1 > x0 + 0.5f, "x 增加", $"Δx={AITestContext.F(x1 - x0)}");
            float d = Vector2.Distance(ctx.Partner.transform.position, target.transform.position);
            ctx.Check("球停在目標附近", d < 3f, "< 3 u", $"{AITestContext.F(d)} u");
        }
    }

    public class T02_03_NoAttackRightAfterExpand : AITestScenario
    {
        public override string Id => "02-03";
        public override string Title => "諾拉展開後 0.5 秒內不攻擊";
        public override string SpecRef => "02 切換系統 2.1 放出（展開後攻擊延遲 0.5 秒）";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 5f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.Input.Tap(KeyCode.E);
            AIWait expanding = ctx.WaitUntil(() => ctx.Partner.IsExpandingDeploy || (!ctx.Partner.IsBallFlying && ctx.Mode == GameControlState.Deployed), 2f);
            yield return expanding;
            yield return ctx.WaitUntil(() => !ctx.Partner.IsExpandingDeploy, 2f);
            float expandedAt = Time.time;
            target.ClearHits();
            yield return ctx.WaitSeconds(0.5f);
            int early = target.CountHits(h => AIProbeTarget.IsPartnerHit(h) && !h.AttackerName.Contains("Bullet"));
            yield return ctx.WaitSeconds(2.5f);
            int later = target.CountHits(AIProbeTarget.IsPartnerHit);
            ctx.CheckEqual("展開後 0.5 秒內沒有諾拉攻擊", 0, early);
            ctx.Check("之後諾拉開始攻擊", later > 0, "> 0", later.ToString());
            List<AIProbeTarget.HitRecord> hits = target.HitsSince(expandedAt).Where(AIProbeTarget.IsPartnerHit).ToList();
            if (hits.Count > 0) ctx.Note($"展開後第一次攻擊在 {AITestContext.F(hits[0].Time - expandedAt)}s");
        }
    }

    public class T02_04_RecallRemovesPartnerCollider : AITestScenario
    {
        public override string Id => "02-04";
        public override string Title => "收回後諾拉原位置不再有判定";
        public override string SpecRef => "02 切換系統 2.1 收回";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 6f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            Vector2 oldPos = ctx.Partner.transform.position;
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.WaitSeconds(0.3f);
            Collider2D[] cols = Physics2D.OverlapPointAll(oldPos);
            int partnerCols = cols.Count(c => c.enabled && c.transform.IsChildOf(ctx.Partner.transform)
                && Vector2.Distance(ctx.Partner.transform.position, oldPos) > 0.5f);
            ctx.CheckEqual("諾拉原位置沒有啟用中的諾拉碰撞體", 0, partnerCols);
        }
    }

    public class T02_05_SwitchCooldown : AITestScenario
    {
        public override string Id => "02-05";
        public override string Title => "放出後立刻按 E → 冷卻中無反應；1.5 秒後可切換";
        public override string SpecRef => "02 切換系統 2.2 冷卻";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 6f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.Input.Tap(KeyCode.E);
            float t0 = Time.time;
            yield return ctx.WaitSeconds(0.3f);
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.3f);
            ctx.CheckEqual("冷卻中按 E 不切換", GameControlState.Deployed, ctx.Mode);
            ctx.CheckApprox("切換冷卻剩餘", 1.5f - (Time.time - t0), ctx.Switch.SwitchCooldownRemaining, 0.1f, "s");
            yield return ctx.WaitUntil(() => !ctx.Switch.IsSwitchOnCooldown, 2f);
            ctx.CheckApprox("切換冷卻時長", 1.5f, Time.time - t0, 0.1f, "s");
            yield return ctx.WaitUntil(() => !ctx.Partner.IsBallFlying && !ctx.Partner.IsExpandingDeploy, 2f);
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.2f);
            ctx.CheckEqual("冷卻結束後按 E 切換成功", GameControlState.Recalled, ctx.Mode);
        }
    }

    public class T02_06_TenSwitches : AITestScenario
    {
        public override string Id => "02-06";
        public override string Title => "連續切換 10 次 → 每次都成功、血量不變、沒有錯誤";
        public override string SpecRef => "02 切換系統 2.2、2.3";
        public override float TimeoutSec => 60f;

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 6f));
            ctx.Input.AimAt(target.transform);
            float hp = ctx.Health.CurrentHealth;
            int ok = 0;
            for (int i = 0; i < 10; i++)
            {
                GameControlState before = ctx.Mode;
                yield return ctx.WaitUntil(() => !ctx.Switch.IsSwitchOnCooldown && !ctx.Partner.IsBallFlying && !ctx.Partner.IsExpandingDeploy, 3f);
                yield return ctx.Input.Tap(KeyCode.E);
                yield return ctx.WaitSeconds(0.2f);
                if (ctx.Mode != before) ok++;
            }
            ctx.CheckEqual("10 次切換都成功", 10, ok);
            ctx.CheckApprox("血量不變", hp, ctx.Health.CurrentHealth, 0.001f);
        }
    }

    public class T02_07_SwitchResetsCombo : AITestScenario
    {
        public override string Id => "02-07";
        public override string Title => "普攻連段中切換 → 切回後連段從第 1 發開始";
        public override string SpecRef => "02 切換系統 2.3（切換時中斷普攻連段）";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.35f);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.05f);
            ctx.CheckEqual("切換前連段計數", 2, ctx.Shooting.ComboCount);
            ctx.Cooldowns.ResetAllCooldowns();
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitSeconds(0.1f);
            ctx.CheckEqual("切換後連段歸零", 0, ctx.Shooting.ComboCount);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.1f);
            List<AIBulletSpawnProbe.SpawnRecord> shots = ctx.Bullets.Since(t, b => b.IsNormal);
            ctx.Check("切回後第一發是連段第 1 發", shots.Count > 0 && shots[0].ComboIndex == 1, "第 1 發",
                shots.Count > 0 ? $"第 {shots[0].ComboIndex} 發" : "沒有射擊");
        }
    }

    // ════════════════════════════════════════════════════════════
    // 03 佩妮洛普（攻擊模式）
    // ════════════════════════════════════════════════════════════

    public class T03_01_CoyoteTime : AITestScenario
    {
        public override string Id => "03-01";
        public override string Title => "走出平台邊緣 0.1 秒內按跳躍 → 仍可跳；超過則不行";
        public override string SpecRef => "03 佩妮洛普 3.1 跳躍（土狼時間 0.1 秒）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return Attempt(ctx, 0.05f, true);
            yield return Attempt(ctx, 0.25f, false);
        }

        private static IEnumerator Attempt(AITestContext ctx, float delay, bool expectJump)
        {
            ctx.Teleport(ctx.Sandbox.PlatformRightEdgeTop + new Vector2(-1.5f, 1.2f));
            yield return AITestSteps.WaitGrounded(ctx);
            ctx.Input.Move(1);
            yield return ctx.WaitUntil(() => !ctx.Player.IsGrounded, 2f);
            float leftAt = Time.time;
            yield return ctx.WaitSeconds(delay);
            yield return ctx.Input.Tap(KeyCode.Space);
            ctx.Input.Move(0);
            bool jumped = false;
            yield return ctx.Sample(0.3f, _ => jumped |= ctx.PlayerBody.linearVelocity.y > 3f);
            ctx.Check($"離開平台 {AITestContext.F(delay)}s 後按跳躍：{(expectJump ? "可以跳" : "不能跳")}", jumped == expectJump,
                expectJump ? "跳躍" : "不跳躍", jumped ? "跳躍" : "不跳躍");
            yield return AITestSteps.WaitGrounded(ctx);
        }
    }

    public class T03_02_JumpBuffer : AITestScenario
    {
        public override string Id => "03-02";
        public override string Title => "落地前 0.15 秒內按跳躍 → 落地立即起跳";
        public override string SpecRef => "03 佩妮洛普 3.1 跳躍（跳躍緩衝 0.15 秒）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return AITestSteps.WaitGrounded(ctx);
            yield return ctx.Input.Tap(KeyCode.Space);
            yield return ctx.WaitUntil(() => ctx.PlayerBody.linearVelocity.y < -1f, 2f);
            float floor = ctx.Sandbox.FloorTopY;
            yield return ctx.WaitUntil(() => ctx.PlayerBody.linearVelocity.y < 0f && ctx.Player.transform.position.y - floor < 1.3f, 2f);
            yield return ctx.Input.Tap(KeyCode.Space);
            bool landed = false, rejumped = false;
            yield return ctx.Sample(0.5f, _ =>
            {
                if (ctx.Player.IsGrounded) landed = true;
                if (landed && ctx.PlayerBody.linearVelocity.y > 3f) rejumped = true;
            });
            ctx.Check("落地後立即起跳", rejumped, "起跳", rejumped ? "起跳" : "沒有起跳");
        }
    }

    public class T03_04_ShootIntoWall : AITestScenario
    {
        public override string Id => "03-04";
        public override string Title => "貼牆朝牆射擊 → 子彈被牆擋下、不穿牆、不報錯";
        public override string SpecRef => "03 佩妮洛普 3.2 普攻彈";

        public override IEnumerator Run(AITestContext ctx)
        {
            AIProbeTarget behind = ctx.SpawnTarget(new Vector2(ctx.Sandbox.RightWallInnerX + 3f, ctx.Sandbox.FloorTopY + 1f), 0f, "AI_BehindWall");
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Teleport(new Vector2(ctx.Sandbox.RightWallInnerX - 0.6f, ctx.Sandbox.FloorTopY + 1.2f));
            yield return AITestSteps.WaitGrounded(ctx);
            ctx.Input.AimAt(behind.transform);
            behind.ClearHits();
            yield return FireSteps.HoldFireAndRecord(ctx, 1.5f, new List<float>());
            yield return ctx.WaitSeconds(0.5f);
            ctx.CheckEqual("牆後目標沒有被普攻彈命中", 0, behind.CountHits(AIProbeTarget.IsNormalBulletHit));
        }
    }

    public class T03_07_NormalCadence : AITestScenario
    {
        public override string Id => "03-07";
        public override string Title => "NB_Normal 按住左鍵 → 間隔 0.3 秒、三發後連段冷卻 0.7 秒";
        public override string SpecRef => "03 佩妮洛普 3.2 普攻彈（NB_Normal）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Normal");
            if (ctx.IsBlocked) yield break;
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            List<float> times = new List<float>();
            yield return FireSteps.HoldFireAndRecord(ctx, 4.2f, times);
            FireSteps.CheckCadence(ctx, times, 3, 0.3f, 0.7f, "NB_Normal");
        }
    }

    public class T03_10_LightCadence : AITestScenario
    {
        public override string Id => "03-10";
        public override string Title => "NB_Light 按住左鍵 → 間隔 0.15 秒、連段冷卻 0.35 秒";
        public override string SpecRef => "03 佩妮洛普 3.2 普攻彈（NB_Light）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Light");
            if (ctx.IsBlocked) yield break;
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            int combo = Mathf.Max(1, ctx.Shooting.NbToolConfig != null ? ctx.Shooting.NbToolConfig.comboHits : 3);
            List<float> times = new List<float>();
            yield return FireSteps.HoldFireAndRecord(ctx, 3f, times);
            FireSteps.CheckCadence(ctx, times, combo, 0.15f, 0.35f, "NB_Light");
        }
    }

    public class T03_08_PursuitOnFinalHit : AITestScenario
    {
        public override string Id => "03-08";
        public override string Title => "NB_Normal 三連段 → 只有第 3 發命中觸發諾拉追擊";
        public override string SpecRef => "03 佩妮洛普 3.2、04 諾拉 4.2 追擊";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Normal");
            if (ctx.IsBlocked) yield break;
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            yield return PursuitSteps.FireComboAndCountPursuits(ctx, target.Value, 3, out1 => ctx.Check("一輪 3 發只觸發 1 次追擊", out1 == 1, "1 次", $"{out1} 次"));
        }
    }

    public class T03_09_HeavyPursuitEveryShot : AITestScenario
    {
        public override string Id => "03-09";
        public override string Title => "NB_Heavy 每發命中都觸發追擊";
        public override string SpecRef => "03 佩妮洛普 3.2 普攻彈（NB_Heavy：連段 1 發）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Heavy");
            if (ctx.IsBlocked) yield break;
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            yield return PursuitSteps.FireComboAndCountPursuits(ctx, target.Value, 2, n => ctx.Check("2 發各觸發 1 次追擊", n == 2, "2 次", $"{n} 次"));
        }
    }

    internal static class PursuitSteps
    {
        public static bool IsPursuitHit(AIProbeTarget.HitRecord h, AITestContext ctx) =>
            h.Source == DamageSourceType.PartnerAttack && Mathf.Approximately(h.HitStun, 0.15f)
            && ctx.Partner != null && h.AttackerName == ctx.Partner.name;

        /// <summary>單點左鍵 shots 次（各自等連段冷卻），統計追擊命中次數。</summary>
        public static IEnumerator FireComboAndCountPursuits(AITestContext ctx, AIProbeTarget target, int shots, System.Action<int> verdict)
        {
            yield return AITestSteps.WaitComboIdle(ctx);
            target.ClearHits();
            float t0 = Time.time;
            for (int i = 0; i < shots; i++)
            {
                yield return ctx.Input.Click(0);
                yield return ctx.WaitSeconds(i == shots - 1 ? 0.1f : 0.32f);
                if (ctx.Shooting.ComboCount == 0 && i < shots - 1) yield return ctx.WaitSeconds(1.0f);
            }
            yield return ctx.WaitSeconds(1.5f);
            int normals = target.CountHits(AIProbeTarget.IsNormalBulletHit);
            int pursuits = target.CountHits(h => IsPursuitHit(h, ctx));
            ctx.Note($"普攻彈命中 {normals}，追擊命中 {pursuits}（{AITestContext.F(Time.time - t0)}s）");
            if (!ctx.Require(normals >= shots, $"普攻彈只命中 {normals}/{shots} 發")) yield break;
            verdict(pursuits);
        }
    }

    public class T03_11_JumpResetsCombo : AITestScenario
    {
        public override string Id => "03-11";
        public override string Title => "射兩發後跳躍再射 → 從第 1 發重新計算";
        public override string SpecRef => "03 佩妮洛普 3.2（跳躍中斷普攻連段）";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 6f);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.32f);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.05f);
            yield return ctx.Input.Tap(KeyCode.Space);
            yield return ctx.WaitSeconds(0.3f);
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.1f);
            List<AIBulletSpawnProbe.SpawnRecord> s = ctx.Bullets.Since(t, b => b.IsNormal);
            ctx.Check("跳躍後第一發是連段第 1 發", s.Count > 0 && s[0].ComboIndex == 1, "第 1 發", s.Count > 0 ? $"第 {s[0].ComboIndex} 發" : "沒有射擊");
        }
    }

    public class T03_13_WitherDot : AITestScenario
    {
        public override string Id => "03-13";
        public override string Title => "報喪彈命中 → 每秒 100 傷害（×層數），25 秒後消失";
        public override string SpecRef => "03 佩妮洛普 3.4 AB_Wither、01 1.4";
        public override float TimeoutSec => 45f;

        public override IEnumerator Run(AITestContext ctx)
        {
            WeaponConfig wither = AITestContext.FindWeapon("AB_Wither");
            if (!ctx.Require(wither != null && ctx.EquipAtRestPoint(1, wither), "無法裝備 AB_Wither")) yield break;
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 5f));
            StatusEffectSystem status = target.gameObject.AddComponent<StatusEffectSystem>();
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(target.transform);
            // 收回諾拉，避免諾拉普攻干擾 DoT 計算
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return ctx.Input.Click(1);
            AIWait w = ctx.WaitUntil(() => T01_09_WitherStacks.MourningStacks(status) > 0, 2f);
            yield return w;
            if (!ctx.Require(!w.TimedOut, "報喪彈沒有命中或沒有附加報喪")) yield break;
            yield return ctx.EnsureMode(GameControlState.Recalled);
            float t0 = Time.time;
            yield return ctx.WaitSeconds(5f);
            float dot = target.HitsSince(t0).Where(h => !AIProbeTarget.IsNormalBulletHit(h) && !AIProbeTarget.IsPartnerHit(h) && !AIProbeTarget.IsFunctionalBulletHit(h)).Sum(h => h.Damage);
            ctx.CheckApprox("1 層報喪 5 秒造成的持續傷害", 500f, dot, 100f);
            yield return ctx.WaitUntil(() => T01_09_WitherStacks.MourningStacks(status) == 0, 25f);
            ctx.CheckInRange("報喪持續時間", 24f, 26.2f, Time.time - t0 + 1f, "s");
        }
    }

    public class T03_14_FunctionalOnCooldown : AITestScenario
    {
        public override string Id => "03-14";
        public override string Title => "功能彈冷卻中按右鍵 → 不射出";
        public override string SpecRef => "03 佩妮洛普 3.4 功能彈";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            yield return ctx.Input.Click(1);
            yield return ctx.WaitSeconds(0.3f);
            float t = Time.time;
            yield return ctx.Input.Click(1);
            yield return ctx.WaitSeconds(0.3f);
            ctx.CheckEqual("冷卻中右鍵不射出功能彈", 0, ctx.Bullets.CountSince(t, b => b.IsFunctional));
            ctx.Note($"冷卻剩餘 {AITestContext.F(ctx.Shooting.ActiveFunctionalBulletCooldownRemaining)}s");
        }
    }

    public class T03_15_FormationToggle : AITestScenario
    {
        public override string Id => "03-15";
        public override string Title => "R、R、左鍵 → 收回後左鍵射普攻彈，不射陣勢彈";
        public override string SpecRef => "03 佩妮洛普 3.5 陣勢彈";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            yield return ctx.Input.Tap(KeyCode.R);
            yield return ctx.Input.Tap(KeyCode.R);
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.2f);
            ctx.CheckEqual("沒有射出陣勢彈", 0, ctx.Bullets.CountSince(t, b => b.IsFormation));
            ctx.CheckEqual("射出普攻彈", 1, ctx.Bullets.CountSince(t, b => b.IsNormal));
        }
    }

    public class T03_16_DegradeFormationDamage : AITestScenario
    {
        public override string Id => "03-16";
        public override string Title => "FB_Normal 陣勢在敵人腳下持續 10 秒 → 每秒 15，共約 150 傷害";
        public override string SpecRef => "03 佩妮洛普 3.5 FB_Normal";
        public override float TimeoutSec => 40f;

        public override IEnumerator Run(AITestContext ctx)
        {
            WeaponConfig fb = AITestContext.FindWeapon("FB_Normal");
            if (!ctx.Require(fb != null && ctx.EquipAtRestPoint(2, fb), "無法裝備 FB_Normal")) yield break;
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 4f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return ctx.EnsureMode(GameControlState.Recalled);  // 收回諾拉避免干擾
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(new Vector2(target.transform.position.x, ctx.Sandbox.FloorTopY));
            yield return ctx.Input.Tap(KeyCode.R);
            float t0 = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.WaitSeconds(11.5f);
            float dmg = target.HitsSince(t0).Where(h => !AIProbeTarget.IsNormalBulletHit(h) && !AIProbeTarget.IsPartnerHit(h)).Sum(h => h.Damage);
            ctx.CheckApprox("陣勢 10 秒總傷害", 150f, dmg, 20f);
        }
    }

    public class T03_17_HasteFormation : AITestScenario
    {
        public override string Id => "03-17";
        public override string Title => "站在 FB_Haste 陣勢中射擊 → 射速 ×1.2（間隔 0.25、連段冷卻約 0.58）";
        public override string SpecRef => "03 佩妮洛普 3.5 FB_Haste";
        public override float TimeoutSec => 40f;

        public override IEnumerator Run(AITestContext ctx)
        {
            WeaponConfig fb = AITestContext.FindWeapon("FB_Haste");
            if (!ctx.Require(fb != null && ctx.EquipAtRestPoint(2, fb), "無法裝備 FB_Haste")) yield break;
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Normal");
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 7f);
            ctx.Input.AimAt((Vector2)ctx.Player.transform.position + new Vector2(0.5f, -1.2f));
            yield return ctx.Input.Tap(KeyCode.R);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(0.8f);
            yield return AITestSteps.WaitComboIdle(ctx);
            ctx.Input.AimAt(target.Value.transform);
            List<float> times = new List<float>();
            yield return FireSteps.HoldFireAndRecord(ctx, 3.5f, times);
            FireSteps.CheckCadence(ctx, times, 3, 0.25f, 0.7f / 1.2f, "FB_Haste 中 NB_Normal");
        }
    }

    public class T03_18_BulletsPassFormation : AITestScenario
    {
        public override string Id => "03-18";
        public override string Title => "普攻彈穿過陣勢範圍 → 不被陣勢擋下";
        public override string SpecRef => "03 佩妮洛普 3.5（陣勢不阻擋子彈）";

        public override IEnumerator Run(AITestContext ctx)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 9f);
            ctx.Input.AimAt(new Vector2(ctx.Player.transform.position.x + 4f, ctx.Sandbox.FloorTopY));
            yield return ctx.Input.Tap(KeyCode.R);
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(1.0f);
            yield return AITestSteps.WaitComboIdle(ctx);
            ctx.Input.AimAt(target.Value.transform);
            target.Value.ClearHits();
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(1.0f);
            ctx.CheckEqual("普攻彈穿過陣勢命中後方目標", 1, target.Value.CountHits(AIProbeTarget.IsNormalBulletHit));
        }
    }

    // ════════════════════════════════════════════════════════════
    // 04 諾拉
    // ════════════════════════════════════════════════════════════

    public class T04_02_PartnerAttackInterval : AITestScenario
    {
        public override string Id => "04-02";
        public override string Title => "放出諾拉不操作 → 諾拉獨立普攻間隔 1.3 秒";
        public override string SpecRef => "04 諾拉 4.1 獨立普攻";
        public override float TimeoutSec => 30f;

        public override IEnumerator Run(AITestContext ctx)
        {
            RemembranceConfig normal = AITestContext.FindRemembrance("NM_Normal");
            if (normal != null) ctx.EquipRemembranceAtRestPoint(normal);
            yield return IntervalTest(ctx, 1.3f);
        }

        public static IEnumerator IntervalTest(AITestContext ctx, float expected)
        {
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 4f);
            yield return ctx.WaitSeconds(1.0f);
            float t0 = Time.time;
            yield return ctx.WaitSeconds(expected * 6f + 0.5f);
            List<float> times = target.Value.HitsSince(t0).Where(h => AIProbeTarget.IsPartnerHit(h) && Mathf.Approximately(h.HitStun, 0.2f)).Select(h => h.Time).ToList();
            if (!ctx.Require(times.Count >= 3, $"諾拉普攻命中太少（{times.Count}）")) yield break;
            List<float> iv = FireSteps.Intervals(times);
            ctx.Note($"諾拉普攻間隔：{string.Join(", ", iv.Select(AITestContext.F))}");
            ctx.CheckApprox("諾拉普攻平均間隔", expected, iv.Average(), 0.05f, "s");
        }
    }

    public class T04_03_NmAttackInterval : AITestScenario
    {
        public override string Id => "04-03";
        public override string Title => "裝備 NM_Attack → 諾拉普攻間隔 0.65 秒";
        public override string SpecRef => "04 諾拉 4.1、06 6.3 NM_Attack";
        public override float TimeoutSec => 30f;

        public override IEnumerator Run(AITestContext ctx)
        {
            RemembranceConfig r = AITestContext.FindRemembrance("NM_Attack");
            if (!ctx.Require(r != null && ctx.EquipRemembranceAtRestPoint(r), "無法裝備 NM_Attack")) yield break;
            yield return T04_02_PartnerAttackInterval.IntervalTest(ctx, 0.65f);
        }
    }

    public class T04_04_PursuitDamage : AITestScenario
    {
        public override string Id => "04-04";
        public override string Title => "觸發追擊 → 追擊傷害落在規格範圍";
        public override string SpecRef => "04 諾拉 4.2 追擊";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Normal");
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            yield return AITestSteps.WaitComboIdle(ctx);
            target.Value.ClearHits();
            for (int i = 0; i < 3; i++)
            {
                yield return ctx.Input.Click(0);
                yield return ctx.WaitSeconds(0.32f);
            }
            yield return ctx.WaitSeconds(1.2f);
            List<AIProbeTarget.HitRecord> p = target.Value.Hits.Where(h => PursuitSteps.IsPursuitHit(h, ctx)).ToList();
            if (!ctx.Require(p.Count > 0, "沒有觀察到追擊命中")) yield break;
            ctx.CheckInRange("追擊傷害", 147f, 163f, p[0].Damage);
        }
    }

    public class T04_05_PursuitBullet : AITestScenario
    {
        public override string Id => "04-05";
        public override string Title => "裝備追擊彈，右鍵命中 → 立即觸發一次追擊";
        public override string SpecRef => "03 3.4 AB_Combo、04 4.2";

        public override IEnumerator Run(AITestContext ctx)
        {
            WeaponConfig ab = AITestContext.FindWeapon("AB_Combo");
            if (!ctx.Require(ab != null && ctx.EquipAtRestPoint(1, ab), "無法裝備 AB_Combo（追擊彈）")) yield break;
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            target.Value.ClearHits();
            yield return ctx.Input.Click(1);
            yield return ctx.WaitSeconds(1.2f);
            ctx.Check("功能彈命中", target.Value.CountHits(AIProbeTarget.IsFunctionalBulletHit) == 1, "1", target.Value.CountHits(AIProbeTarget.IsFunctionalBulletHit).ToString());
            ctx.CheckEqual("觸發 1 次追擊", 1, target.Value.CountHits(h => PursuitSteps.IsPursuitHit(h, ctx)));
        }
    }

    public class T04_06_DoubleJumpHeight : AITestScenario
    {
        public override string Id => "04-06";
        public override string Title => "諾拉二段跳最高可達約 2/5 畫面高度";
        public override string SpecRef => "04 諾拉 4.3 移動";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return AITestSteps.WaitGrounded(ctx);
            Holder<float> apex = new Holder<float>();
            yield return AITestSteps.MeasureJump(ctx, apex, secondJumpDelay: 0.35f, sampleSeconds: 2.5f);
            float screen = ctx.ScreenWorldHeight;
            if (!ctx.Require(screen > 0f, "無法取得畫面世界高度")) yield break;
            ctx.CheckApprox("二段跳高度 / 畫面高度", 0.4f, apex.Value / screen, 0.06f);
        }
    }

    // ════════════════════════════════════════════════════════════
    // 05 移動技能
    // ════════════════════════════════════════════════════════════

    public class T05_01_DashDistance : AITestScenario
    {
        public override string Id => "05-01";
        public override string Title => "防禦模式衝刺 → 約 3.2 u；蓄力衝刺距離更長";
        public override string SpecRef => "05 移動技能 5.1";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            ctx.Teleport(new Vector2(ctx.Sandbox.Origin.x - 6f, ctx.Sandbox.FloorTopY + 1.2f));
            yield return AITestSteps.WaitGrounded(ctx);
            Holder<float> dash = new Holder<float>();
            yield return AITestSteps.MeasureDisplacement(ctx, ctx.Input.DashTap(1), 0.4f, dash);
            ctx.CheckApprox("衝刺距離", 3.2f, dash.Value, 0.5f, "u");
            ctx.ClearAllCooldowns();
            yield return AITestSteps.WaitGrounded(ctx);
            Holder<float> charged = new Holder<float>();
            yield return AITestSteps.MeasureDisplacement(ctx, ctx.Input.ChargedDash(1, 0.6f), 0.6f, charged);
            ctx.Check("蓄力衝刺距離大於一般衝刺", charged.Value > dash.Value + 0.5f, $"> {AITestContext.F(dash.Value)}", AITestContext.F(charged.Value));
        }
    }

    public class T05_03_PropOnlyChargeDash : AITestScenario
    {
        public override string Id => "05-03";
        public override string Title => "只允許蓄力衝刺破壞的物件：普通衝刺撞不壞、蓄力衝刺撞壞";
        public override string SpecRef => "05 移動技能 5.2 可破壞物件";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            ctx.Teleport(new Vector2(ctx.Sandbox.Origin.x - 4f, ctx.Sandbox.FloorTopY + 1.2f));
            yield return AITestSteps.WaitGrounded(ctx);
            DestructibleProp prop = PropSteps.SpawnProp(ctx, new Vector2(ctx.Sandbox.Origin.x - 1.5f, ctx.Sandbox.FloorTopY + 1f), DestructionSourceFlags.DefenseChargeDash);
            yield return ctx.Input.DashTap(1);
            yield return ctx.WaitSeconds(0.5f);
            ctx.Check("普通衝刺撞不壞", !prop.IsBroken, "未破壞", prop.IsBroken ? "已破壞" : "未破壞");
            ctx.Teleport(new Vector2(ctx.Sandbox.Origin.x - 5f, ctx.Sandbox.FloorTopY + 1.2f));
            ctx.ClearAllCooldowns();
            yield return AITestSteps.WaitGrounded(ctx);
            yield return ctx.Input.ChargedDash(1, 0.6f);
            yield return ctx.WaitSeconds(0.6f);
            ctx.Check("蓄力衝刺撞壞", prop == null || prop.IsBroken, "已破壞", prop == null || prop.IsBroken ? "已破壞" : "未破壞");
        }
    }

    public class T05_05_BulletBreaksProp : AITestScenario
    {
        public override string Id => "05-05";
        public override string Title => "可被普攻彈破壞的物件 → 射擊後破壞";
        public override string SpecRef => "05 移動技能 5.2 可破壞物件";

        public override IEnumerator Run(AITestContext ctx)
        {
            DestructibleProp prop = PropSteps.SpawnProp(ctx, AITestSteps.TargetAhead(ctx, 5f), DestructionSourceFlags.NormalBullet);
            ctx.Input.AimAt(prop.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(prop.transform);
            yield return FireSteps.HoldFireAndRecord(ctx, 2f, new List<float>());
            yield return ctx.WaitSeconds(0.5f);
            ctx.Check("普攻彈破壞物件", prop == null || prop.IsBroken, "已破壞", prop == null || prop.IsBroken ? "已破壞" : "未破壞");
        }
    }

    public class T05_07_DashNoIFrames : AITestScenario
    {
        public override string Id => "05-07";
        public override string Title => "衝刺不提供無敵：衝刺中受擊照常扣血";
        public override string SpecRef => "05 移動技能 5.1（衝刺無無敵）";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return AITestSteps.WaitGrounded(ctx);
            float hp = ctx.Health.CurrentHealth;
            ctx.Input.Press(KeyCode.D);
            yield return null;
            ctx.Input.Press(KeyCode.LeftShift);
            AIWait w = ctx.WaitUntil(() => ctx.PlayerIsDashing, 0.5f);
            yield return w;
            ctx.Input.Release(KeyCode.LeftShift);
            ctx.Input.Release(KeyCode.D);
            if (!ctx.Require(!w.TimedOut, "衝刺沒有啟動")) yield break;
            ctx.Check("衝刺中不是無敵", !ctx.Player.IsInvincible, "否", ctx.Player.IsInvincible ? "是" : "否");
            ctx.HitControlledCharacter(7f, "AI_DASH_HIT", false);
            yield return null;
            ctx.CheckApprox("衝刺中受擊扣血", hp - 7f, ctx.Health.CurrentHealth, 0.001f);
        }
    }

    internal static class PropSteps
    {
        public static DestructibleProp SpawnProp(AITestContext ctx, Vector2 pos, DestructionSourceFlags flags)
        {
            GameObject go = new GameObject("AI_DestructibleProp");
            go.transform.position = pos;
            BoxCollider2D col = go.AddComponent<BoxCollider2D>();
            col.size = new Vector2(1f, 2f);
            AISandbox.AddVisual(go, col.size, new Color(0.6f, 0.45f, 0.2f, 1f), 4);
            DestructibleProp prop = go.AddComponent<DestructibleProp>();
            prop.SetAllowedSources(flags);
            ctx.Sandbox?.Track(go);
            return prop;
        }
    }

    // ════════════════════════════════════════════════════════════
    // 06 配裝
    // ════════════════════════════════════════════════════════════

    public class T06_01_SwapAtRestPoint : AITestScenario
    {
        public override string Id => "06-01";
        public override string Title => "在休息點把普攻彈換成 NB_Heavy → 射擊行為立即改變";
        public override string SpecRef => "06 配裝 6.1";

        public override IEnumerator Run(AITestContext ctx)
        {
            yield return FireSteps.EquipNormalBullet(ctx, "NB_Heavy");
            if (ctx.IsBlocked) yield break;
            ctx.CheckEqual("裝備欄位的普攻彈", "NB_Heavy", ctx.Shooting.NbToolConfig != null ? ctx.Shooting.NbToolConfig.weaponId : "(null)");
            Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
            yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
            float t = Time.time;
            yield return ctx.Input.Click(0);
            yield return ctx.WaitSeconds(1.0f);
            List<AIProbeTarget.HitRecord> h = target.Value.HitsSince(t).Where(AIProbeTarget.IsNormalBulletHit).ToList();
            if (!ctx.Require(h.Count > 0, "普攻彈沒有命中")) yield break;
            WeaponConfig heavy = ctx.Shooting.NbToolConfig;
            ctx.Note($"NB_Heavy 傷害 {AITestContext.F(h[0].Damage)}（配置 {heavy.minDamage}～{heavy.maxDamage} × {heavy.damageMultiplier}）");
            ctx.CheckInRange("NB_Heavy 傷害落在配置範圍", heavy.minDamage * heavy.damageMultiplier - 0.5f, heavy.maxDamage * heavy.damageMultiplier + 0.5f, h[0].Damage);
        }
    }

    public class T06_02_RecallInvincibility : AITestScenario
    {
        public override string Id => "06-02";
        public override string Title => "NM_Normal：收回後 0.2 秒無敵";
        public override string SpecRef => "06 配裝 6.3 NM_Normal";

        public override IEnumerator Run(AITestContext ctx)
        {
            RemembranceConfig r = AITestContext.FindRemembrance("NM_Normal");
            if (!ctx.Require(r != null && ctx.EquipRemembranceAtRestPoint(r), "無法裝備 NM_Normal")) yield break;
            yield return RecallSteps.MeasureRecallInvincible(ctx, 0.2f);
        }
    }

    public class T06_03_NmAttackNoIFrames : AITestScenario
    {
        public override string Id => "06-03";
        public override string Title => "NM_Attack：收回後沒有無敵";
        public override string SpecRef => "06 配裝 6.3 NM_Attack";

        public override IEnumerator Run(AITestContext ctx)
        {
            RemembranceConfig r = AITestContext.FindRemembrance("NM_Attack");
            if (!ctx.Require(r != null && ctx.EquipRemembranceAtRestPoint(r), "無法裝備 NM_Attack")) yield break;
            yield return RecallSteps.MeasureRecallInvincible(ctx, 0f);
        }
    }

    internal static class RecallSteps
    {
        public static IEnumerator MeasureRecallInvincible(AITestContext ctx, float expected)
        {
            AIProbeTarget target = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 5f));
            ctx.Input.AimAt(target.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return ctx.WaitForPlayerNeutral();
            yield return ctx.Input.Tap(KeyCode.E);
            float t0 = Time.time, last = -1f;
            yield return ctx.Sample(0.6f, _ => { if (ctx.Player.IsRecallInvincibleActive) last = Time.time; });
            float dur = last < 0f ? 0f : last - t0;
            ctx.CheckApprox("收回無敵時長", expected, dur, 0.05f, "s");
        }
    }

    public class T06_05_Parry : AITestScenario
    {
        public override string Id => "06-05";
        public override string Title => "NM_Parry：收回瞬間被可格擋攻擊命中 → 不扣血並反擊";
        public override string SpecRef => "06 配裝 6.3 NM_Parry";

        public override IEnumerator Run(AITestContext ctx)
        {
            RemembranceConfig r = AITestContext.FindRemembrance("NM_Parry");
            if (!ctx.Require(r != null && ctx.EquipRemembranceAtRestPoint(r), "無法裝備 NM_Parry")) yield break;
            AIProbeTarget attacker = ctx.SpawnTarget(AITestSteps.TargetAhead(ctx, 3f), 0f, "AI_Attacker");
            ctx.Input.AimAt(attacker.transform);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return ctx.WaitForPlayerNeutral();
            float hp = ctx.Health.CurrentHealth;
            yield return ctx.Input.Tap(KeyCode.E);
            AIWait w = ctx.WaitUntil(() => ctx.Partner.IsRecallParryWindowActive, 0.5f);
            yield return w;
            if (!ctx.Require(!w.TimedOut, "收回後沒有進入格擋窗口")) yield break;
            attacker.ClearHits();
            ctx.HitControlledCharacter(15f, "AI_PARRY_HIT", true, attacker.gameObject);
            yield return ctx.WaitSeconds(1.2f);
            ctx.CheckApprox("格擋成功不扣血", hp, ctx.Health.CurrentHealth, 0.001f);
            ctx.Check("格擋後對攻擊者反擊", attacker.CountHits(AIProbeTarget.IsPartnerHit) > 0, "> 0", attacker.CountHits(AIProbeTarget.IsPartnerHit).ToString());

            // 不可格擋攻擊仍扣血
            yield return ctx.WaitForPlayerNeutral();
            yield return ctx.EnsureMode(GameControlState.Deployed);
            yield return ctx.WaitForPlayerNeutral();
            hp = ctx.Health.CurrentHealth;
            yield return ctx.Input.Tap(KeyCode.E);
            yield return ctx.WaitUntil(() => ctx.Partner.IsRecallParryWindowActive, 0.5f);
            ctx.HitControlledCharacter(15f, "AI_UNPARRYABLE", false, attacker.gameObject);
            yield return null;
            ctx.CheckApprox("不可格擋攻擊照常扣血", hp - 15f, ctx.Health.CurrentHealth, 0.001f);
        }
    }
}
#endif
