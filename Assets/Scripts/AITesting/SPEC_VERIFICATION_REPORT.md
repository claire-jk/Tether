# 規格驗證報告（靜態審查）

- 分支：`AI-Testing`（從 `main` @ e4d6472 建立）
- 依據：Google Drive 規格書資料夾（00 總覽、01 戰鬥基礎規則、02 切換系統、03 佩妮洛普、04 諾拉、05 移動技能、06 配裝、B1 縫合者老卡爾）
- 範圍：所有非測試、非埋點功能（GM 指令與 CSV Logger 不是驗證對象）

> 本報告是建置 AI 測試系統時，讀程式碼、場景 YAML 與 ScriptableObject 得到的**靜態**結果。
> 執行期的行為驗證要在 Unity 內執行（`Tether → AI 測試 → 執行全部規格測試`），結果在 `AITestReports/<時間>/report.md`。
> 撰寫環境沒有 Unity 編輯器，所以下列執行期用例**還沒實際跑過**。

## 1. 發現的問題

| # | 嚴重度 | 位置 | 說明 | 對應規格 | 自動化用例 |
|---|---|---|---|---|---|
| 1 | 中 | `SampleScene` → `PlayerShooting.functionalBulletCooldowns` | 場景裡 6 種功能彈的後備冷卻都是 **1.5 秒**，規格是 30／15／20／15／15／20 秒。裝備的 AB 配置與功能彈類型對不上時（例如 GM 直接切換類型、配置遺失）會用這組值，冷卻因此短 10～20 倍。正常配裝走 AB 配置的 `functionalCooldown`，數值正確。 | 03 3.4 | `DATA-03` |
| 2 | 低 | `SwitchManager.ResetSwitchCooldown()`、`PartnerController.ResetRecallEffectCooldown()` | 兩者都呼叫 `CooldownManager.StartCooldown(key, 0f)`，但 `StartCooldown` 在 `duration <= 0` 時直接 return，所以**冷卻不會被清除**。休息點先呼叫了 `ResetAllCooldowns()`，所以休息點本身沒問題；受影響的是 GM 面板「重設切換冷卻／重設收回冷卻」。建議改成 `CooldownManager` 新增 `ClearCooldown(key)`。 | 02 2.2、06 6.3 | （AI 測試改用 `ResetAllCooldowns()`） |
| 3 | 低 | `Bullet.cs:694` 等 13 處 | `GetComponent<T>() ?? GetComponentInParent<T>()`。在 Editor 中，`GetComponent` 找不到元件時回傳的是 Unity 的「假 null」物件，`??` 不會往後找，所以 Editor 與正式版的行為可能不同。例如報喪狀態掛在父物件時，Editor 中可能附加不上。其他位置：`Bullet.cs:159/176/184`、`GameUIManager.cs:215`、`RestPointZone.cs:79`、`BossBerserkTimeline.cs:148/711`、`BossState.cs:68`、`BossController.cs:314/1350`、`HookShot.cs:236/242`。建議改用明確的 `if (x == null)`。 | 01 1.4 | `01-09`、`03-13` |
| 4 | 待確認 | `SwitchManager` + `PartnerController` | 放出流程：飛行 0.5 秒 → `deployExpandDelay` 0.5 秒 → 展開 → `deployAttackStartDelay` 0.5 秒才開始攻擊。如果規格的「展開後 0.5 秒不攻擊」是從按 E 起算，目前的實作會晚約 1 秒。 | 02 2.1 | `02-03`（報告會記下實測的首次攻擊時間） |

## 2. 數值比對（場景／資產 vs 規格）

| 項目 | 結果 |
|---|---|
| NB_Normal／NB_Light／NB_Heavy（傷害、射速、連段、連段冷卻倍率） | 一致。NB_Heavy 的 `fireRateMultiplier = 1`，規格寫「不適用」，不影響行為。 |
| AB_Tranq／AB_Mark／AB_Combo／AB_Target／AB_Wither／AB_Break（冷卻、參數） | 一致 |
| FB_Normal／FB_Heal／FB_Haste（半徑、持續、每秒效果、冷卻） | 一致 |
| NM_Normal／NM_Attack／NM_Parry | 一致 |
| `PartnerController.activeRemembrance`（場景值 NM_Parry） | 場景值與預設配裝不同，但 `Start` 時 `PlayerController.ApplyLoadoutEffects` 會覆寫成配裝的 NM_Normal，執行期正確。 |
| `PartnerController.attackInterval`（場景值 1） | 執行期會以基準 1.3 秒 × 倍率重新計算，正確。 |
| 土狼時間 0.1 秒、跳躍緩衝 0.15 秒、預輸入 0.15 秒 | 一致 |
| 切換冷卻 1.5 秒、受擊無敵 1 秒、回復 40%／3 次／讀條 | 一致（`DATA-01`、`DATA-02` 會在執行期再讀一次場景實際值） |
| 韌性比例 1.875、Boss 一階段鎖血 7500、破防 5 秒、平靜韌性回復每秒 200 | 一致 |

## 3. 自動化覆蓋

| 規格書 | 自動化用例 |
|---|---|
| 數值稽核 | DATA-00、01、02、03、04、05、06、B1 |
| 00 總覽 | 00-01A、00-01B（兩種模式的按鍵表）、00-02、00-03（預輸入）、00-04A～D（行動中斷表）、00-05 |
| 01 戰鬥基礎規則 | 01-01、01-02、01-03、01-04、01-05、01-06、01-06B、01-08、01-09、01-10 |
| 02 切換系統 | 02-01、02-03、02-04、02-05、02-06、02-07 |
| 03 佩妮洛普 | 03-01、03-02、03-04、03-07、03-08、03-09、03-10、03-11、03-13、03-14、03-15、03-16、03-17、03-18 |
| 04 諾拉 | 04-02、04-03、04-04、04-05、04-06 |
| 05 移動技能 | 05-01、05-03、05-05、05-07 |
| 06 配裝 | 06-01、06-02、06-03、06-05 |
| B1 老卡爾 | B1-02、B1-12、B1-14、B1-34 |
| 整體穩定性 | AI-PLAY-01（AI 實戰＋模糊輸入＋11 條不變量） |

未自動化的用例需要特定 Boss 招式時機、視覺或手感判斷，見 `README.md` 的「已知限制」，建議人工驗證。

## 4. 為了測試而改動的遊戲程式

只有一處：9 支腳本的 `UnityEngine.Input.*` 改成 `TetherInput.*`。在正式版中 `TetherInput` 直接轉呼叫 `UnityEngine.Input`，行為不變。虛擬輸入只在 Editor／Development Build 存在，而且只有 AI 測試執行時會啟用。
