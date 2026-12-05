# CustomTrigger 1.0.0

CustomTrigger 是 Windows 本機自動化捷徑：當 USB 磁碟插入、連上 Wi-Fi、到指定時間、指定程式進入前景，或按下全域快捷鍵時，依序執行 1–5 個本機動作。程式不聯網、不上傳、不使用 AI，也不收集 telemetry。

## 快速開始

1. 將完整資料夾放在本機可寫入的位置；不是只拿 `CustomTrigger.exe`，self-contained onedir 需要同層相依檔。
2. 雙擊 `CustomTrigger.exe`。
   - 首次啟動可能多等幾秒，因為防毒軟體會先掃描整個資料夾；若超過 30 秒才開，可檢查是否被防毒攔下。
3. 首次畫面選一張範本卡按「套用」。USB 範本會直接建立並啟用；Wi-Fi 與快捷鍵範本會進入編輯器，確認必要參數後按「儲存並啟用」。
4. 在捷徑卡片按「▶ 立即執行」驗證一次，或製造該觸發事件。
5. 按頂部「⟳ 執行歷史」查看每次來源、結果、已完成步數與每一步耗時。

## 建立與修改捷徑

每條捷徑由一個觸發器在上、1–5 個動作步驟往下堆疊組成。編輯器可：

- 在步驟卡片內直接修改參數，不需要另開參數視窗。
- 用拖曳握把、`↑`／`↓` 按鈕，或聚焦步驟卡片後按 `Alt+↑`／`Alt+↓` 調整順序。
- 按「檢查（無副作用）」只驗證結構、路徑參數與快捷鍵，不執行動作。
- 按「先試跑一次」套用與正式觸發相同的執行器與確認規則，但會產生實際副作用。

鎖屏步驟在儲存時一定移到最後。每一步的失敗策略預設是「停止後續」；只有逐條改成「繼續後續」時，後面步驟才會在失敗後照常執行。

## 五種觸發器

- **USB 磁碟插入**：只認有磁碟代號、可掛載的磁碟。可填磁碟標籤或代號，都留空代表任何可掛載磁碟。預設 3 秒 debounce、30 秒冷卻。MTP、未掛載或無法讀取的裝置只記 skipped 原因。
- **連上 Wi-Fi**：每行填一個 SSID，不分大小寫。程式每 5 秒用本機 WLAN API 查狀態，不聯網。若 Windows 不提供 SSID，會明確降級為只偵測「已連線／未連線」，在介面與日誌寫明。
- **指定時間**：使用本機時間 `HH:MM` 與星期。同一規則同一天最多一次。程式關閉、睡眠或時間已過時不補跑，只在日誌記 `missed`。
- **程式進入前景／出現視窗**：只比執行檔名，例如 `notepad.exe`。純背景程序啟動不算；多視窗同程式受冷卻合併。程式不會觸發自己。
- **全域快捷鍵**：至少兩個修飾鍵加一個主鍵。儲存前實際嘗試註冊；被 Windows 或其他程式佔用時拒絕儲存或顯示衝突。

## 五種動作

- **打開資料夾**：驗證資料夾存在後用檔案總管開啟。
- **執行程式**：完整路徑直接交給 `ProcessStartInfo`，UseShellExecute=false，參數逐項放 `ArgumentList`。不經 cmd、PowerShell 或字串拼接。禁止 `.bat`、`.cmd`、`.ps1`。
- **鎖屏**：預設要確認；確認 10 秒無回應會取消。鎖屏不可回滾，且永遠最後執行。
- **預設輸出靜音**：預設 30 分鐘後恢復，可改分鐘或選直到手動取消。從托盤選「取消靜音」。切換音訊裝置後可能失效。
- **系統匣通知**：顯示標題與內容。Windows 請勿打擾／專注模式可能讓通知不在通知中心出現；動作仍已送出，所以執行歷史會記錄成功，這不是規則失效。

### 執行程式的參數格式

「執行程式」的參數欄位支援下列兩種寫法，兩者都會轉成同一個 `ArgumentList`：

1. **每行一個參數**：不做 shell 解析，也不需要在參數外加引號。

   ```text
   --profile
   修圖
   C:\Temp\my file.txt
   ```

2. **JSON 字串陣列**：適合需要精確表示空白、引號或反斜線的參數。JSON 內的反斜線與雙引號必須正確轉義。

   ```json
   ["--profile", "修圖", "C:\\Temp\\my file.txt"]
   ```

空白行會忽略；程式路徑本身填在「完整程式路徑」，不要放進參數欄位。兩種格式都只加入 `ProcessStartInfo.ArgumentList`，不經 `cmd`、PowerShell 或字串拼接。

## 三個內建範本

1. **插上 USB 就開工作資料夾**：任何可掛載 USB 插入後開啟「文件」並通知。
2. **連上公司 Wi-Fi 就靜音**：填公司 SSID 後，連線時靜音 30 分鐘並通知。
3. **按下快捷鍵就鎖屏**：預設 `Ctrl+Alt+L`，確認後鎖屏；衝突時要求換鍵。

## 失敗、逾時與執行中再觸發

- 每次執行最多 5 步，依畫面順序執行，預設步間隔 200 ms。
- 每步上限 15 秒；逾時記 `failed(timeout)`，不重試。
- `stop` 會停止後續步驟；`continue` 會繼續，但整體仍標為 `partial`。
- 第 1 步失敗且沒有任何成功步時，整體結果是 `failed`。
- 同一條捷徑同一時間只跑一次。忙碌中再次觸發記 `skipped(busy)`。
- 全域動作序列化；不同捷徑同時命中時依列表順序執行，含鎖屏者最後。
- **v1 沒有回滾**。已打開的資料夾、程式、通知或已鎖定的工作階段不會被自動撤銷。靜音定時恢復是動作參數，不是回滾。

## 執行歷史與日誌

資料位置是 `CustomTrigger.exe` 所在資料夾內的 `data\`；`data` 就在 exe 旁邊，不是 exe 的子資料夾。請搬移整個 onedir 資料夾，不要只拿走 `CustomTrigger.exe`。

```text
data/
  rules.json
  settings.json
  logs/YYYY-MM.jsonl
  backups/
```

規則與設定使用 UTF-8 無 BOM、`.tmp`、Flush(true) 與 atomic replace。損毀的檔案改名為 `.bak-時間`，再使用上一份有效備份或空設定。`rules.json` 含 `schemaVersion: 2`；v1.0 `actions` 會遷移成 `steps`，遷移前留備份。

日誌時間戳預設開啟。關閉時畫面會明確警告只剩同日誌內的順序。預設隱私規則：

- Wi-Fi SSID 只保留前三碼加 `***`。
- 路徑只記最後一層。
- 程式參數只記數量，不記內容。
- 通知正文不寫入日誌。
- 不記 Wi-Fi 密碼、剪貼簿、視窗標題或 USB 序號。

日誌按月分檔為 `logs/YYYY-MM.jsonl`；單檔超過 5 MB 時輪替為 `trigger.1.log`、`trigger.2.log`、`trigger.3.log`，全部仍是 JSON Lines。預設清除 30 天以前檔案。執行歷史預設讀最近 200 筆，可只看失敗或某條捷徑。

## 系統匣與結束

關閉主視窗只會縮到系統匣，觸發器繼續執行。程式已在執行時再次雙擊 `CustomTrigger.exe`，會叫回並還原現有主視窗，不會啟動第二個常駐程序。托盤選單有開啟主視窗、暫停全部／恢復全部、取消靜音與結束。托盤圖示三態：綠色正常執行、灰色斜線暫停、空心表示目前沒有啟用中的捷徑。只有托盤「結束」會停止程式；結束後可從工作管理員確認沒有殘留程序。

## 建置

需求：Windows x64、.NET SDK 10.0.4xx。詳細命令見 `BUILD.md`。

```powershell
dotnet restore CustomTrigger.slnx
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release
```

本次交付不執行最終 publish、不產生最終 EXE 或 ZIP；由 Releaser 依 `BUILD.md` 的 self-contained onedir 草稿處理。

## 授權

CustomTrigger 以 MIT License 授權。完整條款見專案根目錄的 `LICENSE` 檔案。

## 已知限制

見 `KNOWN_LIMITATIONS.md`。正式 Acceptance 由 Reviewer 執行；本文件不宣稱驗收通過。
