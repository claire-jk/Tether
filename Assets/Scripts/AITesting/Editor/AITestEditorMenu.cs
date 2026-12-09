using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tether.AITesting.EditorTools
{
    /// <summary>
    /// 編輯器選單：Tether/AI 測試/…
    /// 選單會開啟 SampleScene、進入 Play 模式，並在進入後自動開始執行。
    /// 命令列（CI）：
    ///   Unity -batchmode -projectPath . -executeMethod Tether.AITesting.EditorTools.AITestEditorMenu.RunFromCommandLine
    ///         [-tetherAITestFilter=03,B1] [-tetherAIPlaySeconds=120]
    ///   結束時以失敗＋錯誤數是否為 0 決定 exit code。
    /// </summary>
    [InitializeOnLoad]
    public static class AITestEditorMenu
    {
        private const string PendingKey = "Tether.AITest.PendingFilter";
        private const string PendingFlagKey = "Tether.AITest.Pending";
        private const string BatchKey = "Tether.AITest.Batch";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        static AITestEditorMenu()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("Tether/AI 測試/執行全部規格測試", priority = 1)]
        public static void RunAllSpec() => Launch("DATA,00,01,02,03,04,05,06,B1");

        [MenuItem("Tether/AI 測試/只跑數值稽核（DATA）", priority = 2)]
        public static void RunData() => Launch("DATA");

        [MenuItem("Tether/AI 測試/只跑沙盒行為測試（00～06）", priority = 3)]
        public static void RunSandbox() => Launch("00,01,02,03,04,05,06");

        [MenuItem("Tether/AI 測試/只跑 Boss 測試（B1）", priority = 4)]
        public static void RunBoss() => Launch("B1,01-04,01-05");

        [MenuItem("Tether/AI 測試/AI 自由遊玩（120 秒）", priority = 20)]
        public static void RunPlay() => Launch("AI-PLAY");

        [MenuItem("Tether/AI 測試/全部（規格＋自由遊玩）", priority = 21)]
        public static void RunEverything() => Launch("");

        [MenuItem("Tether/AI 測試/開啟報告資料夾", priority = 40)]
        public static void OpenReports()
        {
            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AITestReports");
            Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }

        private static void Launch(string filter)
        {
            if (EditorApplication.isPlaying)
            {
                AITestRunner.Run(filter);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
            SessionState.SetBool(PendingFlagKey, true);
            SessionState.SetString(PendingKey, filter);
            EditorApplication.isPlaying = true;
        }

        /// <summary>批次模式進入點（-executeMethod）。</summary>
        public static void RunFromCommandLine()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            string filter = args.FirstOrDefault(a => a.StartsWith(AITestRunner.ArgFilter));
            filter = filter != null ? filter.Substring(AITestRunner.ArgFilter.Length) : "";
            string secs = args.FirstOrDefault(a => a.StartsWith("-tetherAIPlaySeconds="));
            if (secs != null) SessionState.SetString("Tether.AITest.PlaySeconds", secs.Substring("-tetherAIPlaySeconds=".Length));
            SessionState.SetBool(BatchKey, true);
            EditorSceneManager.OpenScene(ScenePath);
            SessionState.SetBool(PendingFlagKey, true);
            SessionState.SetString(PendingKey, filter);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingFlagKey, false))
            {
                SessionState.SetBool(PendingFlagKey, false);
                string filter = SessionState.GetString(PendingKey, "");
                string secs = SessionState.GetString("Tether.AITest.PlaySeconds", "");
                if (float.TryParse(secs, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) && s > 0f)
                {
                    AITestRunner.PlaySessionSeconds = s;
                }
                AITestRunner.Run(filter, quitWhenDone: SessionState.GetBool(BatchKey, false));
            }
            else if (change == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(BatchKey, false))
            {
                SessionState.SetBool(BatchKey, false);
                AITestRunReport r = AITestRunner.LastReport;
                int code = r == null ? 2 : (r.failed + r.errors > 0 ? 1 : 0);
                EditorApplication.Exit(code);
            }
        }
    }
}
