#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using Tether.AITesting.Scenarios;
using Tether.Boss;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// AI 自由遊玩：一個以規則（啟發式）驅動的 AI 玩家，只透過虛擬鍵盤／滑鼠與 Boss 實戰。
    /// 目的不是打贏，而是在長時間、隨機的真實操作下觀察：
    ///   1. 是否有例外或錯誤 Log；
    ///   2. 是否違反規格書的不變量（<see cref="AIInvariantMonitor"/>）；
    ///   3. 戰鬥數據（造成／受到的傷害、切換次數、Boss 型態變化）是否合理。
    /// 行為：
    ///   - 攻擊模式：瞄準 Boss 連射普攻；功能彈冷卻好了就按右鍵；偶爾 R → 左鍵 放陣勢彈。
    ///   - Boss 太靠近：切回防禦模式、反向衝刺或蓄力衝刺拉開距離、二段跳。
    ///   - 血量低於 40%：在防禦模式下按 Q 回復。
    ///   - 每 2～4 秒隨機按一個按鍵表內的按鍵（模糊測試）。
    ///   - 死亡時記錄並復活，繼續遊玩直到時間結束或 Boss 被擊敗。
    /// </summary>
    public class AIPlaytestScenario : AITestScenario
    {
        public override string Id => "AI-PLAY-01";
        public override string Title => "AI 自由遊玩：與 Boss 實戰並監控不變量";
        public override string SpecRef => "全規格書（不變量）";
        public override AITestStage Stage => AITestStage.BossArena;
        public override float TimeoutSec => AITestRunner.PlaySessionSeconds + 30f;

        public AIPlaySessionSummary Summary { get; private set; }

        private static readonly KeyCode[] FuzzKeys =
        {
            KeyCode.A, KeyCode.D, KeyCode.Space, KeyCode.LeftShift, KeyCode.Q, KeyCode.E, KeyCode.R,
            KeyCode.Mouse0, KeyCode.Mouse1, KeyCode.W, KeyCode.S
        };

        public override IEnumerator Run(AITestContext ctx)
        {
            Summary = new AIPlaySessionSummary();
            yield return AITestSteps.PrepareArena(ctx, 9f);
            if (ctx.IsBlocked) yield break;

            BossController boss = ctx.Boss;
            AIInvariantMonitor monitor = AIInvariantMonitor.Attach(ctx);
            System.Random rng = new System.Random(20261209);

            float lastHp = ctx.Health.CurrentHealth;
            int lastCharges = ctx.Health.CurrentHealCharges;
            Summary.bossHpStart = boss.CurrentHealth;
            Summary.formTimeline.Add($"0s {boss.CurrentForm}{(boss.IsPhase2 ? "（二階段）" : "")}");
            BossFormType lastForm = boss.CurrentForm;
            bool lastPhase2 = boss.IsPhase2;
            System.Collections.Generic.Dictionary<string, float> dmgByAttack = new System.Collections.Generic.Dictionary<string, float>();

            float duration = AITestRunner.PlaySessionSeconds;
            float start = Time.time;
            float nextFuzz = start + 3f;
            float nextFormation = start + 8f;
            float burstUntil = 0f;
            float actionLockUntil = 0f;

            while (Time.time - start < duration)
            {
                float now = Time.time;
                ctx.Input.AimAt(boss.transform);

                // ── 統計 ──
                float hp = ctx.Health.CurrentHealth;
                if (hp < lastHp - 0.001f)
                {
                    float d = lastHp - hp;
                    Summary.damageTaken += d;
                    string key = boss.CurrentForm.ToString();
                    dmgByAttack[key] = (dmgByAttack.TryGetValue(key, out float v) ? v : 0f) + d;
                }
                lastHp = hp;
                if (ctx.Health.CurrentHealCharges < lastCharges) Summary.healsUsed += lastCharges - ctx.Health.CurrentHealCharges;
                lastCharges = ctx.Health.CurrentHealCharges;
                if (boss.CurrentForm != lastForm || boss.IsPhase2 != lastPhase2)
                {
                    Summary.formTimeline.Add($"{AITestContext.F(now - start)}s {boss.CurrentForm}{(boss.IsPhase2 ? "（二階段）" : "")}");
                    lastForm = boss.CurrentForm;
                    lastPhase2 = boss.IsPhase2;
                }
                if (boss.IsPhase2) Summary.reachedPhase2 = true;

                if (!boss.IsAlive)
                {
                    Summary.bossDefeated = true;
                    Summary.endReason = "Boss 被擊敗";
                    break;
                }

                if (ctx.Health.IsDead)
                {
                    Summary.playerDeaths++;
                    ctx.Input.ReleaseAll();
                    yield return ctx.WaitSeconds(1.5f);
                    ctx.Health.Revive(1f);
                    ctx.Health.ResetAtRestPoint();
                    lastHp = ctx.Health.CurrentHealth;
                    lastCharges = ctx.Health.CurrentHealCharges;
                    continue;
                }

                // ── 決策 ──
                Vector2 me = ctx.Player.transform.position;
                Vector2 bp = boss.transform.position;
                float dist = Mathf.Abs(bp.x - me.x);
                int away = me.x < bp.x ? -1 : 1;
                bool deployed = ctx.Mode == GameControlState.Deployed;

                if (now >= actionLockUntil)
                {
                    if (hp < ctx.Health.MaxHealth * 0.4f && ctx.Health.CurrentHealCharges > 0 && dist > 5f && !ctx.Player.IsHealing)
                    {
                        ctx.Input.ReleaseFire();
                        if (deployed && !ctx.Switch.IsSwitchOnCooldown) yield return ctx.Input.Tap(KeyCode.E);
                        yield return ctx.Input.Tap(KeyCode.Q);
                        actionLockUntil = Time.time + 2.2f;
                    }
                    else if (dist < 3.5f)
                    {
                        // 危險：拉開距離
                        ctx.Input.ReleaseFire();
                        if (deployed && !ctx.Switch.IsSwitchOnCooldown) yield return ctx.Input.Tap(KeyCode.E);
                        if (rng.NextDouble() < 0.3)
                        {
                            yield return ctx.Input.ChargedDash(away, 0.55f);
                        }
                        else
                        {
                            yield return ctx.Input.DashTap(away);
                            if (rng.NextDouble() < 0.5)
                            {
                                yield return ctx.Input.Tap(KeyCode.Space);
                                yield return ctx.WaitSeconds(0.25f);
                                yield return ctx.Input.Tap(KeyCode.Space);
                            }
                        }
                        actionLockUntil = Time.time + 0.4f;
                    }
                    else if (!deployed)
                    {
                        if (!ctx.Switch.IsSwitchOnCooldown && dist > 5f) yield return ctx.Input.Tap(KeyCode.E);
                        else ctx.Input.Move(dist > 12f ? -away : 0);
                    }
                    else
                    {
                        ctx.Input.Move(dist > 12f ? -away : (dist < 6f ? away : 0));

                        FunctionalBulletType ab = ctx.Shooting.ActiveFunctionalBullet;
                        if (ab != FunctionalBulletType.None && !ctx.Shooting.IsFunctionalBulletOnCooldown(ab))
                        {
                            ctx.Input.ReleaseFire();
                            yield return ctx.Input.Click(1);
                        }
                        else if (now >= nextFormation)
                        {
                            ctx.Input.ReleaseFire();
                            yield return ctx.Input.Tap(KeyCode.R);
                            yield return ctx.WaitSeconds(0.1f);
                            yield return ctx.Input.Click(0);
                            if (ctx.Shooting.CurrentFormationState == FormationState.Ready) yield return ctx.Input.Tap(KeyCode.R);
                            nextFormation = Time.time + 10f + (float)rng.NextDouble() * 8f;
                        }
                        else if (now >= burstUntil)
                        {
                            ctx.Input.HoldFire();
                            burstUntil = now + 1.5f + (float)rng.NextDouble() * 2f;
                        }
                    }
                }

                // ── 模糊輸入 ──
                if (now >= nextFuzz)
                {
                    KeyCode k = FuzzKeys[rng.Next(FuzzKeys.Length)];
                    yield return ctx.Input.Tap(k, 1 + rng.Next(6));
                    nextFuzz = Time.time + 2f + (float)rng.NextDouble() * 2f;
                }

                yield return null;
            }

            ctx.Input.ReleaseAll();
            if (string.IsNullOrEmpty(Summary.endReason)) Summary.endReason = "時間結束";
            Summary.durationSec = Time.time - start;
            Summary.bossHpEnd = boss.CurrentHealth;
            Summary.modeSwitches = monitor.ModeSwitches;
            Summary.shotsFired = ctx.Bullets.CountSince(start, b => b.IsNormal);
            Summary.functionalShots = ctx.Bullets.CountSince(start, b => b.IsFunctional);
            Summary.formationShots = ctx.Bullets.CountSince(start, b => b.IsFormation);
            foreach (var kv in dmgByAttack) Summary.damageTakenByAttack.Add($"{kv.Key}：{AITestContext.F(kv.Value)}");
            Summary.invariantViolations.AddRange(monitor.Violations);
            Object.Destroy(monitor.gameObject);

            ctx.Note($"遊玩 {AITestContext.F(Summary.durationSec)} 秒，結束原因：{Summary.endReason}");
            ctx.Check("AI 有實際射擊（輸入確實驅動遊戲）", Summary.shotsFired > 0, "> 0 發", $"{Summary.shotsFired} 發");
            ctx.Check("AI 有實際切換模式", Summary.modeSwitches > 0, "> 0 次", $"{Summary.modeSwitches} 次");
            ctx.Check("Boss 受到傷害", Summary.bossHpEnd < Summary.bossHpStart || Summary.bossDefeated,
                $"< {AITestContext.F(Summary.bossHpStart)}", AITestContext.F(Summary.bossHpEnd));
            ctx.Check("遊玩期間沒有違反任何不變量", Summary.invariantViolations.Count == 0, "0 條",
                Summary.invariantViolations.Count == 0 ? "0 條" : $"{Summary.invariantViolations.Count} 條：{Summary.invariantViolations[0]}");
        }
    }
}
#endif
