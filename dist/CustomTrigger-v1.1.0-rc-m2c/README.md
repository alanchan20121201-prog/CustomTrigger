# CustomTrigger 1.1.0 M2

CustomTrigger 是 Windows 本機積木式自動化工具：選擇一個觸發器，再把動作與控制流積木排成一串。M1 可直接開啟、編輯與執行 v1.0/v1.1 舊規則；程式不聯網、不上傳、不使用 AI，也不收集 telemetry。

## 啟動

1. 搬移整個 onedir 資料夾，不要只拿 `CustomTrigger.exe`。
2. 雙擊 `CustomTrigger.exe`。第一次啟動可能因防毒掃描而較慢。
3. 首次畫面可直接套用 5 個內建範本之一，或建立空白積木捷徑。

資料、規則、設定、日誌與備份都放在 EXE 同層的 `data\`。

## M1 積木

M1 有 §21.2 第 1–12 列共 12 種動作：

- 打開資料夾、打開檔案、執行程式
- 系統匣通知、鎖屏、靜音／取消靜音、電源
- 複製／移動檔案或資料夾、寫入文字檔、剪貼板、播放音效、顯示對話框

7 種控制流：

- 等待、重複、對每個
- 若／否則如果／否則、從選單選擇
- 停止捷徑、跳過本輪

「停止捷徑」立即終止這一整次捷徑執行。停止結果不是失敗。

「跳過本輪」只可放進重複或對每個，語義固定為無條件跳過目前這一輪剩下的積木；迴圈仍跑完後續輪次，也不含一次性或隱藏狀態。條件式跳過需要 M3 變數。

## 積木編輯器

- 左側積木庫可搜尋中英文名稱，並依觸發器、動作、控制流、資料、腳本分類；M3/M4 的分類會灰化並說明原因。
- 拖曳握把可插入 3px 插入線、拖進容器、拖離畫布 80px 刪除；Esc 取消拖曳。
- 最多 100 塊、容器巢狀最多 5 層。
- `F6`/`Shift+F6` 切換區域；方向鍵選取；`Alt+↑/↓` 換位；`Ctrl+↑/↓` 縮排／取消縮排；`Enter` 展開；`Ctrl+D/C/V/X` 複製／貼上／剪下；`Delete` 刪除；`Ctrl+Z/Y` 復原／重做；`Ctrl+F` 搜尋。
- 參數 chip 在原位展開編輯，摘要即時更新；錯誤積木顯示紅框，頂部錯誤列可跳至積木。

M1 條件只接受字面文字、數字與布林值。變數、魔法變數、資料型別與腳本分別留給 M3/M4。

## 電源安全

M1 完整支援電源積木，但強制確認、10 秒未確認即取消，而且只能放在最外層最後。拖進容器會立即拒絕；放在中間時儲存會失敗並提供「移到最後」。測試與文件一律使用登出驗證，不使用實際關機命令。

## 十三種觸發器

- USB 可掛載磁碟插入
- 連上 Wi-Fi
- 指定時間
- 程式進入前景／出現視窗
- 全域快捷鍵
- 程式啟動／程式結束（2 秒程序輪詢；背景程序，與前景視窗觸發器並存）
- 開機（0–600 秒延遲；同一 bootId 只執行一次）
- 閒置開始／結束（`GetLastInputInfo`，1–120 分鐘）
- 工作階段鎖定／解鎖
- 預設音訊裝置連接／移除
- 接上 AC／改用電池
- 資料夾新增／修改／刪除／重新命名（5 秒去抖，最多 3 條）

指定時間另有每天、每週與一次模式；一次性規則執行後會停用並顯示「已過期」，重新啟用時必須重選日期。

## M2 長時執行

- 最多 3 輪同時執行；最多 20 輪等待、20 輪排隊。同一條捷徑 single-flight，重複觸發記為 `skipped(busy)`。
- 等待與執行檢查點寫入 `data\runs\<runId>.json`；程式重啟後，未到期等待續等，已到期立即續跑並記為 late。
- 正在有副作用動作或對話框時若程式被強制結束，重啟後標記 `interrupted`，不自動重做。
- 等待與對話框可取消；托盤與規則卡提供取消入口。
- 單輪上限 24 小時、5000 塊；重複最多 100 次、對每個最多 1000 項。
- 互斥動作（鎖屏、電源、靜音、對話框、選單）使用全域 FIFO 鎖。
- 觸發器去重狀態存於 `data\state\triggers.json`，與 `rules.json` 分離。

M2 不建立服務、喚醒計時器或管理員權限。程式關閉時不偵測；重新啟動不會補跑關閉期間的程式、資料夾或硬體事件。

## 存檔與 v2 遷移

`data\rules.json` 現在使用 `schemaVersion: 3`。首次載入 v1/v2 時：

1. 原檔先複製為 `data\backups\rules.v2.bak-<時間>.json`（v1 則是 `rules.v1.bak-...`）。
2. v2 `steps` 逐塊轉為 v3 `blocks`，保留 id、type、params、onError、confirm、順序、trigger 與中繼資料。
3. 以 UTF-8 無 BOM 原子寫回 v3。

回退時先關閉程式，把指定 `.bak-` 原檔覆蓋回 `data\rules.json`；再次啟動會重新遷移並得到相同資料。v1.0 不認得 v3，因此降級前必須先還原備份。手動加入未知新版 `type` 時，程式只拒絕該規則並提示，不會覆寫規則檔。

## 隱私與本機行為

- Wi-Fi SSID 只保留前三碼；路徑只記最後一層；程式參數只記數量。
- 通知正文、剪貼板內容與對話框內容不進日誌。
- 程式不使用 HTTP、socket、WebSocket 或 telemetry 路徑。
- 單一實例、托盤、全域快捷鍵、開機自啟、日誌輪替與安全結束行為沿用 v1.0。

## 建置與驗證

```powershell
dotnet build CustomTrigger.slnx -c Release
dotnet run --project tests/CustomTrigger.Tests/CustomTrigger.Tests.csproj -c Release
dotnet publish src/CustomTrigger/CustomTrigger.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o dist/CustomTrigger-m1
```

Debug/Test 建置可用 `--test-hooks`、`--test-clock-file <path>`、
`--test-config <path>`、`--expand-blocks` 與 smoke test 參數。Release
建置不編譯事件注入輪詢器，並忽略所有測試專用參數與路徑。

V-001–V-033 與 V-056–V-057 的逐項證據見 `M1-VERIFICATION.md`。

## 授權

MIT，完整條款見 `LICENSE`。
