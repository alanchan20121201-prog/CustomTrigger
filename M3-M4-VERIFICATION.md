# M3／M4 驗證記錄（v1.2.0）

- 日期：2026-12-06（Asia/Shanghai）
- 分支：`v1.2-dev`（自 `v1.1-dev` `7e8cedd`）
- 環境：Linux 沙盒、.NET SDK `10.0.401`、建置加 `-p:EnableWindowsTargeting=true`
- 邊界：本輪只做到「可建置＋純邏輯與 headless 引擎測試可執行」。WPF 介面、真實 cmd／PowerShell、UAC 與日誌檔需在 Windows 上跑 `tests/CustomTrigger.Tests`。

## 1. 建置

```text
dotnet build CustomTrigger.slnx -c Release -p:EnableWindowsTargeting=true
Build succeeded. 0 Warning(s) 0 Error(s)
```

發佈（self-contained win-x64、onedir、不 trimming）：

```text
dotnet publish src/CustomTrigger/CustomTrigger.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false \
  -p:DebugType=None -p:DebugSymbols=false -p:EnableWindowsTargeting=true -o <out>
479 files
```

套件：`CustomTrigger-v1.2.0-win-x64.zip`（74,177,486 bytes）
SHA-256 `87a0bfcef4ca66114ef23fa65f7b830e4c716cbaf542f1228aa57b1f124e631e`
`CustomTrigger.dll` `42a4d5bd120af65f618c3716081e4c047598320ff9520d26aff694d81f98ba29`
`CustomTrigger.exe` `830b77eba06c554cc9f8b81fd94de219cffbda03f7d74ef37791b69604d8b03c`；FileVersion 1.2.0。

## 2. 自動測試（本機實際執行）

`tests/CustomTrigger.DataTests`（net10.0，無 WPF）：

```text
M3 data tests: 18 passed, 0 failed
```

覆蓋：值運算式解析、變數名稱與 32 個上限、型別轉換與上限、條件運算子與型別錯誤、文字／數字／清單／字典積木、取值與越界、JSON 鏈、正規表達式、字串操作、setVar 與上一步輸出、迴圈與選單魔法值、環境條件。

`tests/CustomTrigger.HeadlessTests`（net10.0，真實 `RuleExecutionService`）：

```text
M3 headless engine tests: 12 passed, 0 failed
```

覆蓋：V-058、V-059、V-060、V-062、V-066、V-067 的端到端行為；變數缺失；驗證規則；`.ctrule` 往返（V-075／V-076）；腳本開關與同意（V-068／V-069）；引擎在關閉腳本時拒絕執行。

`tests/CustomTrigger.Tests`（Windows harness）：已加入 M3 六條、M4 三條，**本輪未執行**（需 Windows 才能載入 WPF 與 cmd）。

## 3. 尚未驗證

1. WPF 編輯器的新值欄位、插入變數選單、文字片段、腳本同意勾選、設定頁「進階」群組：未經目視與 UIA 檢查。
2. `V-070`／`V-071`（PowerShell／cmd 實際輸出）、`V-072`（逾時終止）、`V-073`（日誌檔內容）需在 Windows 跑 harness 或人工測。
3. `V-078`（不提權）：靜態確認 `UseShellExecute=false`、無 runas；UAC 行為未實測。
4. 觸發器挑選修正（1.1.1）未隨 1.2.0 目視複驗。

## 4. 指令

```powershell
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.DataTests -c Release
dotnet run --project tests/CustomTrigger.HeadlessTests -c Release
dotnet run --project tests/CustomTrigger.Tests -c Release     # Windows
```
