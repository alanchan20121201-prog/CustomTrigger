# v1.2 施工包（M3 資料與變數＋M4 腳本、匯入匯出）

- 基準：`DESIGN.md` v1.12 §21.4／§21.5／§21.8、`M2-BUILD-PACK.md` 的凍結邊界。
- 分支：`v1.2-dev`（自 `v1.1-dev` `7e8cedd` 開出）；版本 1.2.0。
- 完成定義：V-058–V-078 共 21 條有結果（本機可程式化的全過；需 Windows／實體環境的列例外）＋ M1／M1.5／M2 回歸＋文件更新。

## 1. 範圍

做：M3 全部（變數、型別、條件運算子、資料積木、魔法變數）與 M4 全部（腳本積木、全域開關、逐條同意、腳本日誌、`.ctrule` 匯入匯出、匯入停用）。

不做（維持凍結）：視覺系統、M1.5 編輯器版面、M2 觸發器與長時執行語義、網路、服務、喚醒計時器、提權。`schemaVersion` 仍為 3。

## 2. 資料模型決策

### 2.1 值的三種寫法（DESIGN §21.8.1）

`{ "literal": … }`、`{ "variable": "名稱" }`、`{ "magic": "previousOutput|item|index|menuChoice|now" }`；`now` 可加 `"format": "iso"|"time"`。純量（字串／數字／布林）一律視為字面值，v1.0／v1.1 規則不需遷移。

### 2.2 積木參數（新增 11 種）

| 積木 | `type` | `params` | 輸出 |
|---|---|---|---|
| 設定變數 | `setVar` | `name`（文字）、`value`（值） | 無 |
| 文字 | `text` | `parts`（值陣列，串接）或 `text` | 文字 |
| 數字 | `number` | `value`（值） | 數字 |
| 清單 | `list` | `items`（值：JSON 陣列或每行一項） | 清單 |
| 字典 | `dictionary` | `json`（值：JSON 物件） | 字典 |
| 取得清單項目 | `getItem` | `list`、`index`（1 起算，負數從尾） | 該項 |
| 清單項目數 | `count` | `list` | 數字 |
| 取得字典值 | `getKey` | `dictionary`、`key` | 值（找不到＝錯誤） |
| JSON 解析 | `parseJson` | `text` | 任意型別 |
| 正規表達式 | `regex` | `text`、`pattern`、`mode`（first／all／replace）、`replacement` | 文字或清單 |
| 字串操作 | `stringOp` | `mode`（join／split／replace／trim／case／length／substring）＋對應欄位 | 文字或數字 |
| 執行腳本（M4） | `script` | `language`（powershell／cmd）、`script`、`timeoutSeconds`（15–600）、`workingDir` | 標準輸出（文字） |

### 2.3 限制與錯誤碼

變數名稱 1–50 字元（中英數字與底線）、一次執行最多 32 個；文字 1 MB、清單 10,000 項、字典 1,000 鍵；索引 1 起算、負數從尾端。錯誤碼：`variable_name`、`variable_limit`、`variable_not_found`、`type_error`、`text_limit`、`list_limit`、`dictionary_limit`、`json_invalid`、`index_out_of_range`、`key_not_found`、`regex_invalid`、`regex_timeout`、`substring_range`、`split_separator`、`script_disabled`、`script_consent_required`、`script_language`、`script_empty`、`script_start_failed`、`script_exit`、`timeout`。

### 2.4 執行與續跑

變數只在單輪內存在；**重啟後續跑不還原變數**（檢查點格式未擴充）。`forEach` 的清單若在續跑時已無法重建（引用變數），剩餘迴圈記 `skipped(variable_lost)`，不假裝跑完。`previousOutput` 依既有 LastOutput 語義，在迴圈子環境內不回流父層。

## 3. 工作項與狀態

| W | 項目 | 狀態 |
|---|---|---|
| W1 | 值模型、變數存放、literal／variable／magic 解析 | 完成 |
| W2 | 型別轉換、限制、錯誤碼 | 完成 |
| W3 | 條件運算子與環境條件（型別化） | 完成 |
| W4 | 11 種資料積木（含 JSON／Regex／字串） | 完成 |
| W5 | 引擎接線：參數解析、LastValue、輸出鏈、forEach 清單、if／elseIf | 完成 |
| W6 | 驗證：變數名稱與上限、正規表達式、動態路徑 | 完成 |
| W7 | 積木目錄、圖示、摘要、chip | 完成 |
| W8 | 編輯器：值欄位＋插入變數選單、文字片段、各積木參數面板 | 完成（未做視覺簽核） |
| W9 | 腳本積木：全域開關、逐條同意、cmd／PowerShell、逾時終止、完整日誌 | 完成（執行需 Windows 實測） |
| W10 | `.ctrule` 匯出／匯入：新 id、停用、腳本同意清除、格式驗證 | 完成 |
| W11 | 主視窗匯入／匯出與預覽、設定頁進階開關 | 完成 |
| W12 | 測試：DataTests 18、HeadlessTests 12、Windows harness M3×6＋M4×3 | 完成（Windows 段待跑） |

## 4. 驗收對照（V-058–V-078）

| ID | 證據 | 狀態 |
|---|---|---|
| V-058 設定變數→通知引用 | Headless `set variable then notify by variable`、Windows `M3 variables…` | 程式化 PASS |
| V-059 上一步輸出 | Headless `previous output through list and item` | 程式化 PASS |
| V-060 目前項目／索引 | Headless `for-each item and index` | 程式化 PASS |
| V-061 JSON 解析 `a.b` | DataTests `JSON parsing with a key chain` | PASS |
| V-062 正規表達式全部／取代 | DataTests `regular expressions`、Headless `regex → count` | PASS |
| V-063 字串合併／分割／修剪 | DataTests `string operations` | PASS |
| V-064 清單／字典取值與越界 | DataTests `list/dictionary access and errors` | PASS |
| V-065 條件比較 | DataTests `condition operators`、`comparison type error` | PASS |
| V-066 型別錯誤 | Headless `type error fails the block…` | 程式化 PASS |
| V-067 選單選項變數 | Headless `menu choice variable inside its branch` | 程式化 PASS |
| V-068 腳本預設關閉 | Headless `script blocks need the global switch…`、編輯器過濾 | 程式化 PASS（UI 目視待做） |
| V-069 每條規則同意 | Headless 同項＋Windows `script without consent is refused` | 程式化 PASS（UI 目視待做） |
| V-070 PowerShell 輸出進變數 | Windows `M4 script execution with consent`（cmd 版）；PowerShell 同機制 | 待 Windows 執行 |
| V-071 cmd 可執行 | 同上（`echo hi`） | 待 Windows 執行 |
| V-072 逾時終止 | 引擎以 `Kill(entireProcessTree)`＋`timeout`；15 秒下限使自動測試過慢 | 待人工 V-072 |
| V-073 日誌完整 | Windows 測試檢查日誌含腳本內容與離開碼 | 待 Windows 執行 |
| V-074 匯入含腳本停用、重新同意 | Headless 匯入清除同意；Windows `import keeps rules disabled` | 程式化 PASS |
| V-075 往返無損 | Headless `ctrule round-trip keeps blocks and disables` | PASS |
| V-076 匯入不啟用、不覆蓋 | 同上（新 id、停用、附加） | PASS |
| V-077 全程本機 | 僅 `File.ReadAllText`／`WriteAllText`；無網路程式碼 | PASS（靜態） |
| V-078 不提權 | `UseShellExecute=false`、不呼叫 runas、不高權啟動 | PASS（靜態；UAC 行為待人工） |

## 5. 已知缺口（交件前要補）

1. **Windows 實跑**：本輪在 Linux 沙盒以 `EnableWindowsTargeting` 建置並跑純邏輯與 headless 引擎測試；WPF 介面、cmd／PowerShell 實際執行、日誌檔、UAC 需在 Windows 上跑 `tests/CustomTrigger.Tests` 與人工驗收。
2. **視覺簽核**：值欄位、變數選單、腳本同意勾選、設定頁新群組未經 Designer 逐窗對照（rc4 視覺不回歸由既有規則保證，但新元件沒有樣張）。
3. **規則卡腳本標籤**：卡片副標以紅字「含腳本」呈現；未做成獨立紅色徽章。
4. **條件編輯器**：`若` 的左／右值仍是純文字欄位，尚未提供插入變數選單（引擎與驗證已支援值運算式）。
5. **續跑變數**：重啟後變數不還原（見 §2.4），需在 README／已知限制寫明。
6. **`+N` 溢出指示**：沿用 v1.1 已知缺口。

## 6. 建置與測試

```powershell
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.DataTests -c Release       # 18 checks, any OS
dotnet run --project tests/CustomTrigger.HeadlessTests -c Release   # 12 checks, any OS
dotnet run --project tests/CustomTrigger.Tests -c Release           # full Windows suite
```

Linux 交叉建置需加 `-p:EnableWindowsTargeting=true`（僅建置，不能執行 WPF）。
