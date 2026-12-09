#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Tether.Boss;
using Tether.Player;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// 每幀檢查規格書中「任何時刻都必須成立」的規則（不變量）。
    /// AI 自由遊玩期間掛在場景上；違反時記錄一次（同一條規則 1 秒內不重複記錄）。
    /// </summary>
    public class AIInvariantMonitor : MonoBehaviour
    {
        private AITestContext ctx;
        private readonly List<string> violations = new List<string>();
        private readonly Dictionary<string, float> lastReported = new Dictionary<string, float>();

        private GameControlState lastMode;
        private float lastModeChangeTime = -999f;
        private float hpBeforeSwitch = -1f;
        private int switchCheckFrame = -1;

        public IReadOnlyList<string> Violations => violations;
        public int ModeSwitches { get; private set; }

        public static AIInvariantMonitor Attach(AITestContext context)
        {
            GameObject go = new GameObject("AI_InvariantMonitor");
            AIInvariantMonitor m = go.AddComponent<AIInvariantMonitor>();
            m.ctx = context;
            m.lastMode = context.Mode;
            return m;
        }

        private void Report(string rule, string detail)
        {
            if (lastReported.TryGetValue(rule, out float t) && Time.time - t < 1f) return;
            lastReported[rule] = Time.time;
            string line = $"[{AITestContext.F(Time.time - ctx.StartTime)}s] {rule}：{detail}";
            violations.Add(line);
            Debug.LogWarning("[AI 不變量] " + line);
        }

        private void LateUpdate()
        {
            if (ctx == null) return;

            HealthSystem hp = ctx.Health;
            if (hp != null)
            {
                if (hp.CurrentHealth < -0.001f || hp.CurrentHealth > hp.MaxHealth + 0.001f)
                    Report("血量超出 [0, 最大值]", $"{hp.CurrentHealth}/{hp.MaxHealth}");
                if (hp.CurrentHealCharges < 0 || hp.CurrentHealCharges > hp.MaxHealCharges)
                    Report("回復次數超出 [0, 上限]", $"{hp.CurrentHealCharges}/{hp.MaxHealCharges}");
            }

            // 模式切換：冷卻與共用血量
            GameControlState mode = ctx.Mode;
            if (mode != lastMode)
            {
                float since = Time.time - lastModeChangeTime;
                if (since < 1.5f - 0.05f)
                    Report("切換冷卻內再次切換模式（02 2.2：冷卻 1.5 秒）", $"距上次切換 {AITestContext.F(since)}s");
                lastModeChangeTime = Time.time;
                lastMode = mode;
                ModeSwitches++;
                switchCheckFrame = Time.frameCount;
            }
            if (hp != null)
            {
                if (switchCheckFrame == Time.frameCount && hpBeforeSwitch >= 0f && hp.CurrentHealth > hpBeforeSwitch + 0.001f)
                    Report("切換模式時血量增加（01 1.3：共用一條血）", $"{hpBeforeSwitch} → {hp.CurrentHealth}");
                hpBeforeSwitch = hp.CurrentHealth;
            }

            if (ctx.Player != null)
            {
                bool expectPartnerControl = mode == GameControlState.Recalled;
                if (ctx.Partner != null && !ctx.Partner.IsBallFlying && !ctx.Partner.IsExpandingDeploy
                    && Time.time - lastModeChangeTime > 1.2f
                    && ctx.Player.IsPartnerControlling != expectPartnerControl)
                {
                    Report("模式與操控角色不一致", $"模式 {mode}，IsPartnerControlling={ctx.Player.IsPartnerControlling}");
                }
                if (ctx.Player.transform.position.y < -50f)
                    Report("角色掉出場景", $"y={AITestContext.F(ctx.Player.transform.position.y)}");
            }

            if (ctx.Shooting != null && ctx.Shooting.NbToolConfig != null)
            {
                int max = Mathf.Max(1, ctx.Shooting.NbToolConfig.comboHits);
                if (ctx.Shooting.ComboCount > max)
                    Report("普攻連段計數超過連段數", $"{ctx.Shooting.ComboCount} > {max}");
            }

            BossController boss = ctx.Boss;
            if (boss != null && boss.enabled)
            {
                if (boss.CurrentPoise < -0.001f || boss.CurrentPoise > boss.MaxPoise + 0.001f)
                    Report("Boss 韌性超出 [0, 最大值]", $"{boss.CurrentPoise}/{boss.MaxPoise}");
                float hpLock = AITestContext.GetField(boss, "phase1HealthLock", 7500f);
                if (!boss.IsPhase2 && boss.IsAlive && hpLock > 0f && boss.CurrentHealth < hpLock - 0.5f)
                    Report("一階段 Boss 血量低於鎖血線（B1：一階段鎖血 7500）", $"{boss.CurrentHealth}/{boss.MaxHealth}");
                if (boss.CurrentForm == BossFormType.Breakdown && boss.CurrentPoise > 0.001f)
                    Report("破防型態時韌性不為 0", $"{boss.CurrentPoise}");
            }
        }
    }
}
#endif
