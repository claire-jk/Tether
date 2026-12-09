#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;

namespace Tether.AITesting
{
    /// <summary>單一測試用例的結論。</summary>
    public enum AITestOutcome
    {
        /// <summary>所有檢查點都符合規格。</summary>
        Pass,
        /// <summary>至少一個檢查點與規格不符。</summary>
        Fail,
        /// <summary>前置條件無法建立（例如場景缺少物件），無法判定。</summary>
        Blocked,
        /// <summary>依篩選條件略過。</summary>
        Skipped,
        /// <summary>測試本身執行時拋出例外或逾時。</summary>
        Error
    }

    /// <summary>測試用例需要的場景準備方式。</summary>
    public enum AITestStage
    {
        /// <summary>
        /// 沙盒：Boss 停機並移到遠處，在遠離戰場的位置生成 AI 專用的地板、牆、平台與受擊木樁。
        /// 用於角色、子彈、切換等不依賴 Boss 招式的規格。
        /// </summary>
        Sandbox,
        /// <summary>原始 Boss 戰場景：玩家進入戰場、Boss 照常運作。</summary>
        BossArena,
        /// <summary>只讀取資料（ScriptableObject、序列化欄位），不需要操作角色。</summary>
        DataOnly
    }

    /// <summary>一個檢查點：預期值與實際值的比對。</summary>
    [Serializable]
    public class AITestCheck
    {
        public string description;
        public bool passed;
        public string expected;
        public string actual;
        public float time;
    }

    /// <summary>一個測試用例的執行結果。</summary>
    [Serializable]
    public class AITestResult
    {
        public string id;
        public string title;
        public string specRef;
        public string category;
        public string outcome;
        public string reason;
        public float durationSec;
        public List<AITestCheck> checks = new List<AITestCheck>();
        public List<string> notes = new List<string>();
        public List<string> unexpectedLogs = new List<string>();

        public AITestOutcome Outcome
        {
            get => Enum.TryParse(outcome, out AITestOutcome o) ? o : AITestOutcome.Error;
            set => outcome = value.ToString();
        }
    }

    /// <summary>整次執行的報告。</summary>
    [Serializable]
    public class AITestRunReport
    {
        public string runId;
        public string startedAt;
        public string unityVersion;
        public string sceneName;
        public string filter;
        public float totalDurationSec;
        public int passed;
        public int failed;
        public int blocked;
        public int errors;
        public int skipped;
        public List<AITestResult> results = new List<AITestResult>();
        public AIPlaySessionSummary playSession;
    }

    /// <summary>AI 自由遊玩（探索式測試）的統計摘要。</summary>
    [Serializable]
    public class AIPlaySessionSummary
    {
        public float durationSec;
        public string endReason;
        public int playerDeaths;
        public float damageTaken;
        public int modeSwitches;
        public int healsUsed;
        public int shotsFired;
        public int functionalShots;
        public int formationShots;
        public float bossHpStart;
        public float bossHpEnd;
        public bool bossDefeated;
        public bool reachedPhase2;
        public List<string> formTimeline = new List<string>();
        public List<string> damageTakenByAttack = new List<string>();
        public List<string> invariantViolations = new List<string>();
        public List<string> exceptions = new List<string>();
    }

    /// <summary>
    /// 所有 AI 測試用例的基底。每個用例對應規格書「測試相關需求」中的一列，
    /// 以 <see cref="Id"/> 對應規格書編號（例如 03-07、B1-12）。
    /// </summary>
    public abstract class AITestScenario
    {
        /// <summary>規格書測試用例編號，例如 "03-07"。自訂用例以 "AI-" 開頭。</summary>
        public abstract string Id { get; }

        /// <summary>簡短描述（建議沿用規格書的「操作 → 預期結果」）。</summary>
        public abstract string Title { get; }

        /// <summary>規格出處，例如 "03 佩妮洛普 3.3 普攻彈"。</summary>
        public abstract string SpecRef { get; }

        /// <summary>分類，預設取編號的前綴（00、01…、B1、AI）。</summary>
        public virtual string Category
        {
            get
            {
                int dash = Id.IndexOf('-');
                return dash > 0 ? Id.Substring(0, dash) : Id;
            }
        }

        public virtual AITestStage Stage => AITestStage.Sandbox;

        /// <summary>超過此秒數（遊戲時間）即判定為逾時錯誤。</summary>
        public virtual float TimeoutSec => 40f;

        /// <summary>
        /// 執行測試。可 yield：null、WaitForSeconds 等 YieldInstruction、或巢狀 IEnumerator。
        /// 前置條件不成立時呼叫 ctx.Block(...) 後 yield break。
        /// </summary>
        public abstract IEnumerator Run(AITestContext ctx);
    }
}
#endif
