# main → AI-Testing 同步紀錄

排程任務約每 6 小時檢查一次 `main`。有新 commit 時，會把它們合併進 `AI-Testing`，並在此資料夾新增一份 `YYYY-MM-DD-HHMM.md` 紀錄，內容包含：

- 合併了哪些 commit、改了哪些檔案
- 衝突與處理方式
- 編譯檢查結果（`Tools/AITestCompileCheck/check.sh`）
- 新增或改動的功能對照規格書的分析：已實作、未實作、可能的遊玩問題
- AI 測試用例的新增與調整

注意：雲端環境沒有 Unity，無法實際執行遊玩測試。
執行期的 AI 測試需要在 Unity 內用 `Tether → AI 測試` 選單執行。
