#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using Tether.Boss;
using UnityEngine;

namespace Tether.AITesting.Scenarios
{
    /// <summary>Boss 場地用例的共用基底：在原場景與老卡爾實戰，玩家預設開啟無敵（GM）避免死亡干擾。</summary>
    public abstract class ArenaScenario : AITestScenario
    {
        public override AITestStage Stage => AITestStage.BossArena;
        protected virtual bool GodMode => true;

        public sealed override IEnumerator Run(AITestContext ctx)
        {
            yield return AITestSteps.PrepareArena(ctx, 8f, GodMode);
            if (ctx.IsBlocked) yield break;
            yield return RunArena(ctx, ctx.Boss);
        }

        protected abstract IEnumerator RunArena(AITestContext ctx, BossController boss);

        /// <summary>記錄 Boss 每次血量／韌性變化。</summary>
        protected class BossDeltaRecorder
        {
            public readonly List<float> HpDrops = new List<float>();
            public readonly List<float> PoiseDrops = new List<float>();
            private float lastHp, lastPoise;
            private readonly BossController boss;

            public BossDeltaRecorder(BossController b)
            {
                boss = b;
                lastHp = b.CurrentHealth;
                lastPoise = b.CurrentPoise;
                b.OnHealthChanged += OnHp;
                b.OnPoiseChanged += OnPoise;
            }

            private void OnHp(float cur, float max) { if (cur < lastHp) HpDrops.Add(lastHp - cur); lastHp = cur; }
            private void OnPoise(float cur, float max) { if (cur < lastPoise) PoiseDrops.Add(lastPoise - cur); lastPoise = cur; }

            public void Dispose()
            {
                boss.OnHealthChanged -= OnHp;
                boss.OnPoiseChanged -= OnPoise;
            }
        }
    }

    public class T01_04_PoiseRatio : ArenaScenario
    {
        public override string Id => "01-04";
        public override string Title => "對 Boss 造成傷害 → 韌性削減 ＝ 傷害 ÷ 1.875（1875 傷害 → 1000 韌性）";
        public override string SpecRef => "01 戰鬥基礎規則 1.2 韌性";

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            boss.GM_JumpToForm(BossFormType.Berserk);   // 避開平靜型態的韌性回復
            yield return ctx.WaitSeconds(0.2f);
            boss.GM_SetPoise(boss.MaxPoise);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            // 收回諾拉以免夥伴攻擊混入（夥伴攻擊同樣遵守比例，但分開觀察較清楚）
            yield return ctx.EnsureMode(GameControlState.Recalled);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            ctx.Input.AimAt(boss.transform);

            BossDeltaRecorder rec = new BossDeltaRecorder(boss);
            float hp0 = boss.CurrentHealth, poise0 = boss.CurrentPoise;
            for (int i = 0; i < 3; i++)
            {
                ctx.Input.AimAt(boss.transform);
                yield return ctx.Input.Click(0);
                yield return ctx.WaitSeconds(0.32f);
            }
            yield return ctx.WaitSeconds(1.0f);
            rec.Dispose();

            float dmg = hp0 - boss.CurrentHealth;
            float poise = poise0 - boss.CurrentPoise;
            if (!ctx.Require(dmg > 0f, "沒有對 Boss 造成傷害（可能未命中或 Boss 不可攻擊）")) yield break;
            if (boss.CurrentForm == BossFormType.Breakdown) { ctx.Block("測試中 Boss 進入破防，無法比較"); yield break; }
            ctx.Note($"總傷害 {AITestContext.F(dmg)}，總削韌 {AITestContext.F(poise)}（{rec.HpDrops.Count} 次扣血／{rec.PoiseDrops.Count} 次削韌）");
            ctx.CheckApprox("削韌 ÷ 傷害 ＝ 1 / 1.875", 1f / 1.875f, poise / dmg, 0.01f);
            ctx.CheckApprox("以此比例 1875 傷害對應的削韌", 1000f, 1875f * poise / dmg, 15f);
        }
    }

    public class T01_05_DashNoPoise : ArenaScenario
    {
        public override string Id => "01-05";
        public override string Title => "防禦模式衝刺穿過 Boss → 韌性不變";
        public override string SpecRef => "01 戰鬥基礎規則 1.2、05 5.1";

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            boss.GM_JumpToForm(BossFormType.Berserk);
            yield return ctx.EnsureMode(GameControlState.Recalled);
            boss.GM_SetPoise(boss.MaxPoise * 0.8f);
            float poise = boss.CurrentPoise;
            Vector2 b = boss.transform.position;
            ctx.Teleport(new Vector2(b.x - 2.5f, ctx.Player.transform.position.y));
            yield return null;
            yield return ctx.Input.DashTap(1);
            yield return ctx.WaitSeconds(0.4f);
            ctx.ClearAllCooldowns();
            yield return ctx.Input.ChargedDash(1, 0.6f);
            yield return ctx.WaitSeconds(0.5f);
            if (boss.CurrentForm == BossFormType.Breakdown) { ctx.Block("Boss 進入破防，無法比較"); yield break; }
            ctx.CheckApprox("衝刺／蓄力衝刺後 Boss 韌性不變", poise, boss.CurrentPoise, 0.01f);
        }
    }

    public class TB1_02_CalmPoiseRegen : ArenaScenario
    {
        public override string Id => "B1-02";
        public override string Title => "平靜型態被削韌 → 韌性很快回滿（每秒 200），不會被打成破防";
        public override string SpecRef => "B1 老卡爾 平靜型態";

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            if (!ctx.Require(boss.CurrentForm == BossFormType.Calm, $"Boss 起始型態不是平靜（{boss.CurrentForm}）")) yield break;
            boss.GM_SetPoise(boss.MaxPoise - 400f);
            ctx.CheckEqual("型態仍為平靜", BossFormType.Calm, boss.CurrentForm);
            yield return ctx.WaitSeconds(2.2f);
            if (boss.CurrentForm != BossFormType.Calm) { ctx.Block($"等待期間型態變為 {boss.CurrentForm}"); yield break; }
            ctx.CheckApprox("2 秒後韌性回滿", boss.MaxPoise, boss.CurrentPoise, 1f);
        }
    }

    public class TB1_12_Phase1HpLock : ArenaScenario
    {
        public override string Id => "B1-12";
        public override string Title => "一階段把血量打到 7500 以下 → 鎖在 7500 並轉入二階段";
        public override string SpecRef => "B1 老卡爾 階段轉換（一階段鎖血 7500）";
        public override float TimeoutSec => 40f;

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            if (!ctx.Require(!boss.IsPhase2, "Boss 已在二階段")) yield break;
            boss.GM_JumpToForm(BossFormType.Berserk);
            boss.GM_SetHealth(7560f);
            yield return ctx.EnsureMode(GameControlState.Deployed);
            float minHpPhase1 = boss.CurrentHealth;
            bool reachedPhase2 = false;
            ctx.Input.HoldFire();
            float t0 = Time.time;
            while (Time.time - t0 < 15f && !reachedPhase2)
            {
                ctx.Input.AimAt(boss.transform);
                if (!boss.IsPhase2) minHpPhase1 = Mathf.Min(minHpPhase1, boss.CurrentHealth);
                reachedPhase2 = boss.IsPhase2;
                yield return null;
            }
            ctx.Input.ReleaseFire();
            ctx.CheckApprox("一階段血量最低停在 7500", 7500f, minHpPhase1, 0.5f);
            ctx.Check("之後轉入二階段", reachedPhase2, "二階段", reachedPhase2 ? "二階段" : $"仍在一階段（血量 {AITestContext.F(boss.CurrentHealth)}）");
        }
    }

    public class TB1_14_BreakdownRecovers : ArenaScenario
    {
        public override string Id => "B1-14";
        public override string Title => "韌性歸 0 → 破防 5 秒，結束後韌性回滿、恢復原本行動";
        public override string SpecRef => "B1 老卡爾 破防型態、01 1.2";
        public override float TimeoutSec => 30f;

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            boss.GM_JumpToForm(BossFormType.Berserk);
            yield return ctx.WaitSeconds(0.3f);
            BossFormType before = boss.CurrentForm;
            boss.GM_SetPoise(0f);
            yield return null;
            ctx.CheckEqual("韌性歸 0 進入破防", BossFormType.Breakdown, boss.CurrentForm);
            float t0 = Time.time;
            float poiseDuring = boss.CurrentPoise;
            AIWait w = ctx.WaitUntil(() => boss.CurrentForm != BossFormType.Breakdown, 10f);
            yield return w;
            float expected = AITestContext.GetField(boss, "breakdownDurationSec", 5f);
            ctx.CheckApprox("破防時長", expected, Time.time - t0, 0.15f, "s");
            ctx.CheckApprox("破防期間韌性為 0", 0f, poiseDuring, 0.001f);
            yield return ctx.WaitSeconds(0.1f);
            ctx.CheckApprox("破防結束韌性回滿", boss.MaxPoise, boss.CurrentPoise, 1f);
            ctx.Note($"破防前型態 {before}，破防後型態 {boss.CurrentForm}");
            ctx.Check("破防後回到非破防型態", boss.CurrentForm != BossFormType.Breakdown, "非破防", boss.CurrentForm.ToString());
        }
    }

    public class TB1_34_DefeatUnlocksNmAttack : ArenaScenario
    {
        public override string Id => "B1-34";
        public override string Title => "擊敗老卡爾 → 解鎖 NM_Attack";
        public override string SpecRef => "B1 老卡爾 擊敗獎勵、06 6.3";
        public override float TimeoutSec => 40f;

        protected override IEnumerator RunArena(AITestContext ctx, BossController boss)
        {
            InventoryData inv = ctx.Player.Inventory;
            if (!ctx.Require(inv != null, "玩家沒有 InventoryData")) yield break;
            string snapshot = JsonUtility.ToJson(inv);   // 測試結束還原，避免改到資產
            try
            {
                inv.ResetToDefault();
                ctx.Check("擊敗前未擁有 NM_Attack", !inv.HasRemembrance("NM_Attack"), "未擁有", inv.HasRemembrance("NM_Attack") ? "已擁有" : "未擁有");
                boss.GM_JumpToForm(BossFormType.Angry, 2);
                yield return ctx.WaitSeconds(0.5f);
                boss.GM_SetHealth(40f);
                yield return ctx.EnsureMode(GameControlState.Deployed);
                ctx.Input.HoldFire();
                float t0 = Time.time;
                while (Time.time - t0 < 15f && boss.IsAlive)
                {
                    ctx.Input.AimAt(boss.transform);
                    yield return null;
                }
                ctx.Input.ReleaseFire();
                if (!ctx.Require(!boss.IsAlive, $"15 秒內未擊敗 Boss（血量 {AITestContext.F(boss.CurrentHealth)}）")) yield break;
                yield return ctx.WaitSeconds(0.5f);
                ctx.Check("擊敗後解鎖 NM_Attack", inv.HasRemembrance("NM_Attack"), "已擁有", inv.HasRemembrance("NM_Attack") ? "已擁有" : "未擁有");
            }
            finally
            {
                JsonUtility.FromJsonOverwrite(snapshot, inv);
                inv.RebuildRuntimeSets();
            }
        }
    }
}
#endif
