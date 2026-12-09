# AITestCompileCheck

在沒有 Unity 編輯器的環境（例如雲端 CI／AI session）檢查 `Assets/Scripts` 能否編譯。

```bash
apt-get install -y dotnet-sdk-8.0   # 若尚未安裝
bash Tools/AITestCompileCheck/check.sh
```

- 參考組件：NuGet `UnityEngine.Modules 2021.3.33`（以 sed 把 Unity 6 專有 API 換成 2021.3 名稱）。
- `stubs/`：TMPro、UnityEngine.UI、VisualScripting、UnityEditor 的最小替身，只為通過編譯。
- 只能抓編譯錯誤，不能取代在 Unity 內執行 AI 測試。
