#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using UnityEngine;

namespace Tether.AITesting
{
    /// <summary>
    /// 輸出 AI 測試報告：
    ///   report.md   給企劃／QA 閱讀（依規格書文件分組，列出每個檢查點的預期與實際）
    ///   report.json 給工具或後續分析
    ///   junit.xml   給 CI（GitHub Actions、Jenkins 等）顯示測試結果
    /// 位置：Application.persistentDataPath/AITestReports/{runId}/；
    /// 在編輯器中另外複製一份到專案根目錄的 AITestReports/（已加入 .gitignore）。
    /// </summary>
    public static class AITestReportWriter
    {
        public static string Write(AITestRunReport report)
        {
            string dir = Path.Combine(Application.persistentDataPath, "AITestReports", report.runId);
            WriteTo(dir, report);

#if UNITY_EDITOR
            try
            {
                string projectDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AITestReports", report.runId));
                WriteTo(projectDir, report);
                dir = projectDir;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AITest] 無法寫入專案目錄報告：{e.Message}");
            }
#endif
            return dir;
        }

        private static void WriteTo(string dir, AITestRunReport report)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "report.md"), BuildMarkdown(report), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "report.json"), JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "junit.xml"), BuildJUnit(report), new UTF8Encoding(false));
        }

        public static string BuildMarkdown(AITestRunReport r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Tether AI 測試遊玩報告");
            sb.AppendLine();
            sb.AppendLine("| 項目 | 內容 |");
            sb.AppendLine("| :--- | :--- |");
            sb.AppendLine($"| 執行編號 | {r.runId} |");
            sb.AppendLine($"| 開始時間 | {r.startedAt} |");
            sb.AppendLine($"| Unity | {r.unityVersion} |");
            sb.AppendLine($"| 場景 | {r.sceneName} |");
            sb.AppendLine($"| 篩選 | {(string.IsNullOrEmpty(r.filter) ? "全部" : r.filter)} |");
            sb.AppendLine($"| 總耗時 | {r.totalDurationSec:0.0} 秒 |");
            sb.AppendLine($"| 結果 | ✅ 通過 {r.passed}　❌ 失敗 {r.failed}　⚠️ 受阻 {r.blocked}　💥 錯誤 {r.errors} |");
            sb.AppendLine();
            sb.AppendLine("> 判定說明：❌ 失敗＝實際行為與規格書不符；⚠️ 受阻＝前置條件無法在目前場景建立，未能判定；💥 錯誤＝測試執行中出現例外或逾時。");
            sb.AppendLine();

            // 總表
            sb.AppendLine("## 總表");
            sb.AppendLine();
            sb.AppendLine("| 編號 | 結果 | 用例 | 規格出處 | 說明 |");
            sb.AppendLine("| :--- | :---: | :--- | :--- | :--- |");
            foreach (AITestResult t in r.results)
            {
                sb.AppendLine($"| {t.id} | {AITestRunner.OutcomeIcon(t.Outcome)} | {Esc(t.title)} | {Esc(t.specRef)} | {Esc(t.reason)} |");
            }
            sb.AppendLine();

            // 依分類展開
            foreach (IGrouping<string, AITestResult> group in r.results.GroupBy(x => x.category))
            {
                sb.AppendLine($"## {group.Key}");
                sb.AppendLine();
                foreach (AITestResult t in group)
                {
                    sb.AppendLine($"### {AITestRunner.OutcomeIcon(t.Outcome)} {t.id} {Esc(t.title)}");
                    sb.AppendLine();
                    sb.AppendLine($"- 規格：{Esc(t.specRef)}");
                    sb.AppendLine($"- 結果：{t.outcome}（{t.durationSec:0.0} 秒）");
                    if (!string.IsNullOrEmpty(t.reason)) sb.AppendLine($"- 原因：{Esc(t.reason)}");
                    if (t.checks.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("| | 檢查點 | 預期 | 實際 | 時間 |");
                        sb.AppendLine("| :---: | :--- | :--- | :--- | ---: |");
                        foreach (AITestCheck c in t.checks)
                        {
                            sb.AppendLine($"| {(c.passed ? "✅" : "❌")} | {Esc(c.description)} | {Esc(c.expected)} | {Esc(c.actual)} | {c.time:0.00}s |");
                        }
                    }
                    if (t.notes.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("<details><summary>AI 紀錄</summary>");
                        sb.AppendLine();
                        foreach (string n in t.notes) sb.AppendLine($"- {Esc(n)}");
                        sb.AppendLine();
                        sb.AppendLine("</details>");
                    }
                    if (t.unexpectedLogs.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("**執行中出現的例外／錯誤：**");
                        foreach (string l in t.unexpectedLogs) sb.AppendLine($"- `{l.Replace("`", "'")}`");
                    }
                    sb.AppendLine();
                }
            }

            if (r.playSession != null)
            {
                AIPlaySessionSummary p = r.playSession;
                sb.AppendLine("## AI 自由遊玩摘要");
                sb.AppendLine();
                sb.AppendLine("| 項目 | 數值 | 規格參考 |");
                sb.AppendLine("| :--- | :--- | :--- |");
                sb.AppendLine($"| 遊玩時長 | {p.durationSec:0.0} 秒（{Esc(p.endReason)}） | B1 目標 90～120 秒 |");
                sb.AppendLine($"| Boss 血量 | {p.bossHpStart:0} → {p.bossHpEnd:0}{(p.bossDefeated ? "（擊敗）" : "")} | |");
                sb.AppendLine($"| 進入第二階段 | {(p.reachedPhase2 ? "是" : "否")} | B1.3 |");
                sb.AppendLine($"| 玩家死亡 | {p.playerDeaths} | |");
                sb.AppendLine($"| 受到傷害 | {p.damageTaken:0} | |");
                sb.AppendLine($"| 模式切換 | {p.modeSwitches} | |");
                sb.AppendLine($"| Q 回復 | {p.healsUsed} | |");
                sb.AppendLine($"| 普攻彈／功能彈／陣勢彈 | {p.shotsFired}／{p.functionalShots}／{p.formationShots} | |");
                sb.AppendLine();
                if (p.formTimeline.Count > 0)
                {
                    sb.AppendLine("**型態時間軸**");
                    sb.AppendLine();
                    foreach (string s in p.formTimeline) sb.AppendLine($"- {Esc(s)}");
                    sb.AppendLine();
                }
                if (p.damageTakenByAttack.Count > 0)
                {
                    sb.AppendLine("**受到傷害來源（最常命中玩家的招式）**");
                    sb.AppendLine();
                    foreach (string s in p.damageTakenByAttack) sb.AppendLine($"- {Esc(s)}");
                    sb.AppendLine();
                }
                sb.AppendLine("**不變量違規**");
                sb.AppendLine();
                if (p.invariantViolations.Count == 0) sb.AppendLine("- 無");
                foreach (string s in p.invariantViolations) sb.AppendLine($"- {Esc(s)}");
                sb.AppendLine();
                if (p.exceptions.Count > 0)
                {
                    sb.AppendLine("**例外**");
                    sb.AppendLine();
                    foreach (string s in p.exceptions) sb.AppendLine($"- `{s.Replace("`", "'")}`");
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("|", "／").Replace("\r", " ").Replace("\n", " ");
        }

        public static string BuildJUnit(AITestRunReport r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<testsuites name=\"Tether AI Playtest\" tests=\"{r.results.Count}\" failures=\"{r.failed}\" errors=\"{r.errors}\" skipped=\"{r.blocked + r.skipped}\" time=\"{r.totalDurationSec:0.###}\">");
            foreach (IGrouping<string, AITestResult> group in r.results.GroupBy(x => x.category))
            {
                AITestResult[] items = group.ToArray();
                sb.AppendLine($"  <testsuite name=\"{X(group.Key)}\" tests=\"{items.Length}\" failures=\"{items.Count(i => i.Outcome == AITestOutcome.Fail)}\" errors=\"{items.Count(i => i.Outcome == AITestOutcome.Error)}\" skipped=\"{items.Count(i => i.Outcome == AITestOutcome.Blocked || i.Outcome == AITestOutcome.Skipped)}\">");
                foreach (AITestResult t in items)
                {
                    sb.Append($"    <testcase classname=\"{X(group.Key)}\" name=\"{X(t.id + " " + t.title)}\" time=\"{t.durationSec:0.###}\"");
                    switch (t.Outcome)
                    {
                        case AITestOutcome.Pass:
                            sb.AppendLine(" />");
                            break;
                        case AITestOutcome.Fail:
                            sb.AppendLine(">");
                            sb.AppendLine($"      <failure message=\"{X(t.reason)}\">{X(Details(t))}</failure>");
                            sb.AppendLine("    </testcase>");
                            break;
                        case AITestOutcome.Error:
                            sb.AppendLine(">");
                            sb.AppendLine($"      <error message=\"{X(t.reason)}\">{X(Details(t))}</error>");
                            sb.AppendLine("    </testcase>");
                            break;
                        default:
                            sb.AppendLine(">");
                            sb.AppendLine($"      <skipped message=\"{X(t.reason)}\" />");
                            sb.AppendLine("    </testcase>");
                            break;
                    }
                }
                sb.AppendLine("  </testsuite>");
            }
            sb.AppendLine("</testsuites>");
            return sb.ToString();
        }

        private static string Details(AITestResult t)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(t.specRef);
            foreach (AITestCheck c in t.checks)
            {
                sb.AppendLine($"{(c.passed ? "[OK]" : "[NG]")} {c.description}: expected {c.expected}, actual {c.actual}");
            }
            foreach (string l in t.unexpectedLogs) sb.AppendLine(l);
            return sb.ToString();
        }

        private static string X(string s) => SecurityElement.Escape(s ?? string.Empty);
    }
}
#endif
