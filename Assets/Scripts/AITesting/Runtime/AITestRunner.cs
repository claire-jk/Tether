#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tether.AITesting
{
    /// <summary>
    /// AI 測試遊玩系統的主控台。
    ///
    /// 啟動方式：
    ///   1. 編輯器選單：Tether ▸ AI 測試 ▸ …
    ///   2. 執行中按 F10 開啟面板（開發版限定）
    ///   3. 命令列：-tetherAITest [-tetherAITestFilter=03,B1] [-tetherAIPlaySeconds=120] [-tetherAITestQuit]
    ///   4. Unity Test Runner：Tether.AITesting.Tests ▸ AIPlaytestSuite
    ///
    /// 流程：每個用例前重新載入場景 → 建立前置條件（沙盒或 Boss 戰場）→
    ///       AI 以虛擬按鍵與滑鼠操作 → 比對規格 → 產出報告（Markdown / JSON / JUnit XML）。
    /// </summary>
    public class AITestRunner : MonoBehaviour
    {
        public const string ArgRun = "-tetherAITest";
        public const string ArgFilter = "-tetherAITestFilter=";
        public const string ArgPlaySeconds = "-tetherAIPlaySeconds=";
        public const string ArgQuit = "-tetherAITestQuit";

        public static AITestRunner Instance { get; private set; }

        /// <summary>是否正在執行。</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>最近一次完成的報告。</summary>
        public static AITestRunReport LastReport { get; private set; }

        /// <summary>最近一次報告輸出的資料夾。</summary>
        public static string LastReportDirectory { get; private set; }

        /// <summary>AI 自由遊玩的預設時長（秒）。</summary>
        public static float PlaySessionSeconds = 120f;

        [SerializeField] private KeyCode panelKey = KeyCode.F10;

        private bool showPanel;
        private string filterText = string.Empty;
        private string currentScenarioId = string.Empty;
        private int currentIndex;
        private int totalCount;
        private Vector2 scroll;
        private string sceneToReload;
        private readonly List<string> capturedLogs = new List<string>();

        // ════════════════════════════════════════════════════
        // 啟動
        // ════════════════════════════════════════════════════

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            EnsureInstance();

            string[] args = Environment.GetCommandLineArgs();
            if (args.Any(a => a == ArgRun))
            {
                string filter = args.FirstOrDefault(a => a.StartsWith(ArgFilter))?.Substring(ArgFilter.Length) ?? string.Empty;
                string secs = args.FirstOrDefault(a => a.StartsWith(ArgPlaySeconds))?.Substring(ArgPlaySeconds.Length);
                if (!string.IsNullOrEmpty(secs) && float.TryParse(secs, NumberStyles.Float, CultureInfo.InvariantCulture, out float s))
                {
                    PlaySessionSeconds = s;
                }
                bool quit = args.Any(a => a == ArgQuit);
                Instance.StartRun(filter, quit);
            }
        }

        public static AITestRunner EnsureInstance()
        {
            if (Instance != null) return Instance;
            GameObject go = new GameObject("[AITestRunner]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<AITestRunner>();
            return Instance;
        }

        /// <summary>
        /// 開始執行。filter：以逗號分隔的編號前綴（例如 "03,B1-0"），空字串代表全部。
        /// 回傳 false 代表已有執行中的測試。
        /// </summary>
        public static bool Run(string filter = "", bool quitWhenDone = false)
        {
            return EnsureInstance().StartRun(filter, quitWhenDone);
        }

        public bool StartRun(string filter, bool quitWhenDone)
        {
            if (IsRunning) return false;
            filterText = filter ?? string.Empty;
            StartCoroutine(RunAllRoutine(filterText, quitWhenDone));
            return true;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Update()
        {
            if (Input.GetKeyDown(panelKey))
            {
                showPanel = !showPanel;
            }
        }

        // ════════════════════════════════════════════════════
        // 用例清單
        // ════════════════════════════════════════════════════

        public static List<AITestScenario> DiscoverScenarios()
        {
            List<AITestScenario> list = new List<AITestScenario>();
            Type baseType = typeof(AITestScenario);
            foreach (Type t in baseType.Assembly.GetTypes())
            {
                if (t.IsAbstract || !baseType.IsAssignableFrom(t)) continue;
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                list.Add((AITestScenario)Activator.CreateInstance(t));
            }
            list.Sort((a, b) => CompareIds(a.Id, b.Id));
            return list;
        }

        private static int CategoryRank(string id)
        {
            if (id.StartsWith("DATA")) return 0;
            if (id.Length >= 2 && char.IsDigit(id[0]) && char.IsDigit(id[1])) return 1;
            if (id.StartsWith("B")) return 2;
            if (id.StartsWith("INV")) return 3;
            if (id.StartsWith("AI")) return 4;
            return 5;
        }

        private static int CompareIds(string a, string b)
        {
            int ra = CategoryRank(a), rb = CategoryRank(b);
            if (ra != rb) return ra.CompareTo(rb);
            return NaturalKey(a).CompareTo(NaturalKey(b));
        }

        private static string NaturalKey(string id)
        {
            // 把數字補零，讓 03-2 排在 03-10 前面
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            string digits = string.Empty;
            foreach (char c in id)
            {
                if (char.IsDigit(c)) { digits += c; continue; }
                if (digits.Length > 0) { sb.Append(digits.PadLeft(4, '0')); digits = string.Empty; }
                sb.Append(c);
            }
            if (digits.Length > 0) sb.Append(digits.PadLeft(4, '0'));
            return sb.ToString();
        }

        public static bool MatchesFilter(AITestScenario s, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            foreach (string part in filter.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (s.Id.StartsWith(part, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ════════════════════════════════════════════════════
        // 執行
        // ════════════════════════════════════════════════════

        private IEnumerator RunAllRoutine(string filter, bool quitWhenDone)
        {
            IsRunning = true;
            float runStart = Time.realtimeSinceStartup;
            sceneToReload = SceneManager.GetActiveScene().name;

            AITestRunReport report = new AITestRunReport
            {
                runId = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture),
                startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                sceneName = sceneToReload,
                filter = filter
            };

            List<AITestScenario> scenarios = DiscoverScenarios().Where(s => MatchesFilter(s, filter)).ToList();
            totalCount = scenarios.Count;
            Debug.Log($"<color=lime>[AITest] 開始執行 {scenarios.Count} 個 AI 測試用例（篩選：{(string.IsNullOrEmpty(filter) ? "全部" : filter)}）</color>");

            Application.logMessageReceived += OnLogMessage;

            for (currentIndex = 0; currentIndex < scenarios.Count; currentIndex++)
            {
                AITestScenario scenario = scenarios[currentIndex];
                currentScenarioId = scenario.Id;
                AITestResult result = new AITestResult
                {
                    id = scenario.Id,
                    title = scenario.Title,
                    specRef = scenario.SpecRef,
                    category = scenario.Category,
                    Outcome = AITestOutcome.Pass
                };

                float t0 = Time.realtimeSinceStartup;
                yield return RunSingle(scenario, result, report);
                result.durationSec = Time.realtimeSinceStartup - t0;
                report.results.Add(result);

                string color = result.Outcome == AITestOutcome.Pass ? "lime" : result.Outcome == AITestOutcome.Blocked ? "yellow" : "red";
                Debug.Log($"<color={color}>[AITest] {result.id} {result.Outcome}：{result.title}{(string.IsNullOrEmpty(result.reason) ? "" : "｜" + result.reason)}</color>");
            }

            Application.logMessageReceived -= OnLogMessage;

            // 收尾：回到乾淨的場景，關閉虛擬輸入
            TetherInput.Virtual.Disable();
            Time.timeScale = 1f;
            yield return ReloadScene();

            report.totalDurationSec = Time.realtimeSinceStartup - runStart;
            report.passed = report.results.Count(r => r.Outcome == AITestOutcome.Pass);
            report.failed = report.results.Count(r => r.Outcome == AITestOutcome.Fail);
            report.blocked = report.results.Count(r => r.Outcome == AITestOutcome.Blocked);
            report.errors = report.results.Count(r => r.Outcome == AITestOutcome.Error);
            report.skipped = report.results.Count(r => r.Outcome == AITestOutcome.Skipped);

            LastReport = report;
            LastReportDirectory = AITestReportWriter.Write(report);
            IsRunning = false;
            currentScenarioId = string.Empty;

            Debug.Log($"<color=lime>[AITest] 完成：通過 {report.passed}／失敗 {report.failed}／受阻 {report.blocked}／錯誤 {report.errors}。報告：{LastReportDirectory}</color>");

            if (quitWhenDone)
            {
                int code = report.failed + report.errors > 0 ? 1 : 0;
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit(code);
#endif
            }
        }

        private IEnumerator RunSingle(AITestScenario scenario, AITestResult result, AITestRunReport report)
        {
            capturedLogs.Clear();

            // 1. 乾淨的場景
            TetherInput.Virtual.Disable();
            Time.timeScale = 1f;
            yield return ReloadScene();

            // 2. 啟用虛擬輸入、尋找物件
            TetherInput.Virtual.Enable(suppressRealInput: true);
            TetherInput.Virtual.ResetAll();

            AITestContext ctx = new AITestContext(scenario, result);
            string missing = ctx.DiscoverSceneObjects();
            if (!string.IsNullOrEmpty(missing) && scenario.Stage != AITestStage.DataOnly)
            {
                ctx.Block($"場景缺少必要物件：{missing}");
                yield break;
            }

            ctx.MarkStarted();

            // 3. 舞台
            if (scenario.Stage == AITestStage.Sandbox)
            {
                yield return Execute(ctx.PrepareSandbox(), result, 10f, "準備沙盒");
                if (result.Outcome == AITestOutcome.Error) yield break;
                ctx.MarkStarted();
            }

            // 4. 執行用例
            yield return Execute(scenario.Run(ctx), result, scenario.TimeoutSec, scenario.Id);

            ctx.Input.ReleaseAll();
            yield return null;

            // 5. 結論
            if (ctx.Bullets != null) Destroy(ctx.Bullets.gameObject);
            if (scenario is AIPlaytestScenario play && play.Summary != null)
            {
                report.playSession = play.Summary;
            }

            result.unexpectedLogs.AddRange(capturedLogs);
            Finalize(result);
        }

        private static void Finalize(AITestResult result)
        {
            if (result.Outcome == AITestOutcome.Error || result.Outcome == AITestOutcome.Blocked)
            {
                return;
            }

            bool anyFailed = result.checks.Any(c => !c.passed);
            if (anyFailed)
            {
                result.Outcome = AITestOutcome.Fail;
                if (string.IsNullOrEmpty(result.reason))
                {
                    AITestCheck first = result.checks.First(c => !c.passed);
                    result.reason = $"{first.description}：預期 {first.expected}，實際 {first.actual}";
                }
            }
            else if (result.unexpectedLogs.Count > 0)
            {
                result.Outcome = AITestOutcome.Fail;
                result.reason = $"執行期間出現 {result.unexpectedLogs.Count} 則例外／錯誤 Log：{result.unexpectedLogs[0]}";
            }
            else if (result.checks.Count == 0)
            {
                result.Outcome = AITestOutcome.Blocked;
                result.reason = "沒有記錄任何檢查點";
            }
            else
            {
                result.Outcome = AITestOutcome.Pass;
            }
        }

        /// <summary>
        /// 逐步執行用例協程：支援巢狀 IEnumerator，攔截例外與逾時，
        /// 確保單一用例出錯不會中斷整個測試流程。
        /// </summary>
        private IEnumerator Execute(IEnumerator root, AITestResult result, float timeoutSec, string label)
        {
            Stack<IEnumerator> stack = new Stack<IEnumerator>();
            stack.Push(root);
            float deadline = Time.time + timeoutSec;
            float realDeadline = Time.realtimeSinceStartup + timeoutSec * 4f + 30f;

            while (stack.Count > 0)
            {
                if (Time.time > deadline || Time.realtimeSinceStartup > realDeadline)
                {
                    result.Outcome = AITestOutcome.Error;
                    result.reason = $"{label} 逾時（>{timeoutSec:0.#} 秒）";
                    yield break;
                }

                IEnumerator top = stack.Peek();
                bool moved;
                object current = null;
                try
                {
                    moved = top.MoveNext();
                    if (moved) current = top.Current;
                }
                catch (Exception e)
                {
                    result.Outcome = AITestOutcome.Error;
                    result.reason = $"{label} 拋出例外：{e.GetType().Name}: {e.Message}";
                    result.notes.Add(e.ToString());
                    yield break;
                }

                if (!moved)
                {
                    stack.Pop();
                    continue;
                }

                if (current is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }

                yield return current;
            }
        }

        private IEnumerator ReloadScene()
        {
            string sceneName = string.IsNullOrEmpty(sceneToReload) ? SceneManager.GetActiveScene().name : sceneToReload;
            AsyncOperation op = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
            while (op != null && !op.isDone) yield return null;
            // 等待所有 Start() 與第一輪 Update 完成
            yield return null;
            yield return null;
            yield return new WaitForSeconds(0.3f);
        }

        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Assert && type != LogType.Error) return;
            if (capturedLogs.Count >= 20) return;
            string firstLine = string.IsNullOrEmpty(stackTrace) ? string.Empty : stackTrace.Split('\n')[0];
            capturedLogs.Add($"[{type}] {condition} @ {firstLine}");
        }

        // ════════════════════════════════════════════════════
        // 開發版面板（F10）
        // ════════════════════════════════════════════════════

        private void OnGUI()
        {
            if (IsRunning)
            {
                GUI.Box(new Rect(10, 10, 420, 52), GUIContent.none);
                GUI.Label(new Rect(20, 16, 400, 20), $"AI 測試執行中 {currentIndex + 1}/{totalCount}：{currentScenarioId}");
                GUI.Label(new Rect(20, 36, 400, 20), "（輸入已由 AI 接管，請勿操作）");
            }

            if (!showPanel) return;

            Rect area = new Rect(Screen.width - 460, 10, 450, Mathf.Min(Screen.height - 20, 560));
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label("Tether AI 測試遊玩系統（F10 關閉）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("篩選", GUILayout.Width(40));
            filterText = GUILayout.TextField(filterText ?? string.Empty);
            GUILayout.EndHorizontal();
            GUI.enabled = !IsRunning;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("執行規格測試")) StartRun(filterText, false);
            if (GUILayout.Button("AI 自由遊玩")) StartRun("AI-PLAY", false);
            if (GUILayout.Button("全部")) StartRun(string.Empty, false);
            GUILayout.EndHorizontal();
            GUI.enabled = true;

            if (LastReport != null)
            {
                GUILayout.Label($"上次結果：通過 {LastReport.passed}／失敗 {LastReport.failed}／受阻 {LastReport.blocked}／錯誤 {LastReport.errors}");
                GUILayout.Label($"報告：{LastReportDirectory}");
                scroll = GUILayout.BeginScrollView(scroll);
                foreach (AITestResult r in LastReport.results)
                {
                    GUILayout.Label($"{OutcomeIcon(r.Outcome)} {r.id} {r.title}");
                    if (r.Outcome != AITestOutcome.Pass && !string.IsNullOrEmpty(r.reason))
                    {
                        GUILayout.Label("    " + r.reason);
                    }
                }
                GUILayout.EndScrollView();
            }
            GUILayout.EndArea();
        }

        public static string OutcomeIcon(AITestOutcome o)
        {
            switch (o)
            {
                case AITestOutcome.Pass: return "✅";
                case AITestOutcome.Fail: return "❌";
                case AITestOutcome.Blocked: return "⚠️";
                case AITestOutcome.Error: return "💥";
                default: return "⏭️";
            }
        }
    }
}
#endif
