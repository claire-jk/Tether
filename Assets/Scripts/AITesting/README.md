# Tether AI 測試遊玩系統

由 AI 透過「虛擬鍵盤／滑鼠」實際操作遊戲，依規格書（Google Drive 資料夾中的 00～06、B1）驗證所有**非測試、非埋點**功能。
GM 指令與 CSV 埋點不是驗證對象；它們只在少數用例中用來**建立前置條件**（例如把 Boss 血量設到 7560、開無敵），判定一律來自真實輸入與真實遊戲邏輯。

## 架構

| 檔案 | 作用 |
|---|---|
| `Core/TetherInput.cs` | 取代 `UnityEngine.Input` 的薄封裝。正式版行為與原本完全相同；Editor／Development Build 多了 `TetherInput.Virtual`，可注入按鍵與滑鼠世界座標。已將 9 支腳本的 `Input.*` 改為 `TetherInput.*`。 |
| `AITesting/Runtime/AITestRunner.cs` | 執行器：每個用例前重新載入場景、逐步執行協程、逾時與例外捕捉、收集錯誤 Log、輸出報告。F10 開關面板。 |
| `AITesting/Runtime/AITestContext.cs` | 用例 API：檢查點（Check／CheckApprox／Require…）、等待、虛擬輸入驅動 `AIInputDriver`、子彈生成探針 `AIBulletSpawnProbe`。 |
| `AITesting/Runtime/AISandbox.cs` | 在 (2000, 0) 動態搭建測試場地（地板、牆、平台），Boss 停機移開，攝影機跟隨玩家。 |
| `AITesting/Runtime/AIProbeTarget.cs` | 木樁：實作 `IDamageable`，記錄每次命中（傷害、韌性、硬直、來源、AttackId）。 |
| `AITesting/Runtime/AIInvariantMonitor.cs` | 不變量監控（血量範圍、回復次數、切換冷卻、連段上限、Boss 韌性範圍、一階段鎖血、破防韌性為 0、模式與操控角色一致、掉出場景）。 |
| `AITesting/Runtime/AITestReportWriter.cs` | 輸出 `report.md`（中文）、`report.json`、`junit.xml`。 |
| `AITesting/Scenarios/SpecDataScenarios.cs` | `DATA-xx`：逐表稽核規格書數值與場景／ScriptableObject 實際值。 |
| `AITesting/Scenarios/Spec00_01Scenarios.cs` | 00 總覽、01 戰鬥基礎規則的行為測試。 |
| `AITesting/Scenarios/Spec02_06Scenarios.cs` | 02 切換、03 佩妮洛普、04 諾拉、05 移動技能、06 配裝。 |
| `AITesting/Scenarios/SpecB1Scenarios.cs` | B1 老卡爾（Boss 實戰場地）。 |
| `AITesting/Scenarios/AIPlaytestScenario.cs` | `AI-PLAY-01` AI 自由遊玩：啟發式 AI 與 Boss 實戰＋隨機按鍵模糊測試＋不變量監控。 |
| `AITesting/Editor/AITestEditorMenu.cs` | 選單 `Tether/AI 測試/…` 與命令列進入點。 |

所有執行期程式碼都包在 `#if UNITY_EDITOR || DEVELOPMENT_BUILD`，正式版不會包含。

## 使用方式

### 1. 編輯器選單
`Tether → AI 測試 →`
- 執行全部規格測試
- 只跑數值稽核（DATA）／沙盒行為測試（00～06）／Boss 測試（B1）
- AI 自由遊玩（120 秒）
- 開啟報告資料夾

選單會自動開啟 `SampleScene` 並進入 Play 模式後開始。執行期間真實鍵盤滑鼠輸入會被屏蔽，請勿操作。

### 2. Play 模式中按 F10
開啟 AI 測試面板，可選擇範圍、看即時進度、看上次結果。

### 3. 命令列／CI
```
Unity -batchmode -projectPath . -executeMethod Tether.AITesting.EditorTools.AITestEditorMenu.RunFromCommandLine -tetherAITestFilter=DATA,00,01 -tetherAIPlaySeconds=60
```
結束時：全部通過 → exit 0；有失敗或錯誤 → exit 1。
Development Build 也可以直接加 `-tetherAITest [-tetherAITestFilter=…] [-tetherAITestQuit]` 啟動。

### 4. 篩選語法
逗號分隔的編號前綴，例如 `03`（03 全部）、`03-07,B1-12`、`DATA`、`AI-PLAY`。空字串＝全部。

## 報告
- Editor：`<專案根目錄>/AITestReports/<時間>/`（已加入 .gitignore）
- 另存一份於 `Application.persistentDataPath/AITestReports/`

結果分類：
- **通過**：所有檢查點都成立
- **失敗**：任一檢查點不成立，或執行期間出現未預期的 Error／Exception Log
- **受阻**：前置條件無法建立（例如找不到配置、目標沒被命中），不代表功能有問題，但需要人工確認
- **錯誤**：用例本身拋出例外或逾時

## 新增用例
```csharp
public class T03_99_Example : AITestScenario
{
    public override string Id => "03-99";
    public override string Title => "操作 → 預期結果";
    public override string SpecRef => "03 佩妮洛普 3.x";

    public override IEnumerator Run(AITestContext ctx)
    {
        Holder<AIProbeTarget> target = new Holder<AIProbeTarget>();
        yield return AITestSteps.SetupAttackModeWithTarget(ctx, target, 5f);
        yield return ctx.Input.Click(0);
        yield return ctx.WaitSeconds(0.5f);
        ctx.CheckEqual("命中一次", 1, target.Value.CountHits(AIProbeTarget.IsNormalBulletHit));
    }
}
```
執行器以反射自動找到所有 `AITestScenario` 子類別，不需要註冊。

## 已知限制
- 本系統在沒有 Unity 編輯器的環境中撰寫，已用 .NET 編譯器搭配 UnityEngine 參考組件做過編譯驗證，但**尚未在 Unity 內實際執行**。第一次執行時，個別用例的時間容差或前置條件可能需要微調；這類問題會以「受阻」或「失敗」的形式出現在報告中，附上實測值。
- 未自動化的規格用例（需要特定 Boss 招式時機或視覺判斷）：03-03、03-05、03-06、03-12、05-02、05-04、05-06、06-04、B1-01、B1-03～B1-11、B1-13、B1-15～B1-33。可以用 `AI-PLAY-01` 的長時間實戰與不變量監控覆蓋其中一部分的穩定性風險。
