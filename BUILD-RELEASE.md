# BUILD-RELEASE｜CustomTrigger 打包與發佈手冊

版本：v1.0.0（對應 DESIGN v1.2）
負責：Releaser（打包、發佈）
狀態：**草案，尚未執行過 publish**（Engineer 還沒交碼）

---

## 0. 前置條件（打包前逐一確認）

| 項目 | 要求 | 怎麼確認 |
|---|---|---|
| 程式專案 | `CustomTrigger.csproj` 或 `.sln` 在專案根 | `Get-ChildItem *.csproj, *.sln` |
| 目標框架 | `net10.0-windows`，`UseWPF=true`，`UseWindowsForms=true`（NotifyIcon） | 讀 csproj |
| 版本號 | `<Version>1.0.0</Version>` | 讀 csproj；要與檔案屬性、「關於」一致 |
| 圖示 | `app.ico` 存在，`<ApplicationIcon>app.ico</ApplicationIcon>` | 讀 csproj |
| SDK | .NET SDK 10.0.401（已確認在本機） | `dotnet --list-sdks` |
| 測試結論 | Reviewer 判定「通過」，附證據 | item 25 的 Review 報告 |
| 走查結論 | UserVoice 照 README 能完成首次設定 | item 25 的走查報告 |
| README / CHANGELOG / LICENSE | 由 Engineer 提供；缺 LICENSE 就處理 | `Get-ChildItem README.md, CHANGELOG.md, LICENSE*` |

**任一項沒通過就不打包。** 尤其是 Reviewer 沒判通過，不管多急都不打。

---

## 1. 打包指令

在專案根（`C:\Users\alanc\Desktop\CustomTrigger`）執行：

```powershell
dotnet publish CustomTrigger.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=false `
  -p:PublishTrimmed=false `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o dist\CustomTrigger
```

### 為什麼這樣選

| 選項 | 取值 | 理由 |
|---|---|---|
| `--self-contained true` | 自帶 runtime | 使用者不用裝 .NET；別人電腦雙擊就能跑 |
| `PublishSingleFile` | **false** | 單檔要自解壓，啟動慢、體積更大，**最容易被防毒攔**；onedir 啟動快、誤報率低 |
| `PublishTrimmed` | **false** | WPF 開 trimming 會把依賴的組件裁掉，執行時才爆錯 |
| `DebugType / DebugSymbols` | none / false | 不發 pdb，避免把原始碼路徑洩漏進 Release 包 |

預期體積：**70–110 MB**（尚未實測，首次 publish 後以實際大小回填本文件）。

### 首次 publish 後要做

1. 記錄實際體積。
2. 在**乾淨資料夾**（例如 `C:\Temp\ct-test\CustomTrigger\`）整個複製過去，雙擊 `CustomTrigger.exe`，確認能啟動、能建立 `data\`。
3. 用中文路徑測試一次：`C:\Users\alanc\Desktop\測試 資料夾\CustomTrigger\`。
4. 四個結果回填這份文件的「實測記錄」段。

---

## 2. dist 結構

```
dist\CustomTrigger\
├── CustomTrigger.exe          ← 主程式
├── app.ico                    ← 圖示（若 csproj 已嵌入可省）
├── *.dll / *.json             ← 自帶 runtime 與依賴（由 publish 產生）
├── data\                      ← 只在「範本」需要時放；程式首次啟動自行建立也可以
│   ├── rules.json             （範本：空規則集）
│   └── settings.json          （範本：預設設定）
├── README.md                  ← 從專案根複製
├── CHANGELOG.md               ← 從專案根複製
└── LICENSE                    ← 從專案根複製（若無見 §7）
```

**注意**：`data\` 若含使用者的真實規則就不該打包；只能放「空範本」。Release 版一律乾淨出包——打包前確認 `dist\CustomTrigger\data\` 沒有測試留下的規則或日誌。

---

## 3. 版本號一致性檢查

1. `CustomTrigger.csproj` 的 `<Version>`、`<FileVersion>`、`<AssemblyVersion>` 都填 `1.0.0`。
2. 打包後右鍵 `CustomTrigger.exe` → 內容 → 詳細資料，確認「檔案版本」與「產品版本」都是 `1.0.0`。
3. App 介面「關於」顯示的版本也必須是 `1.0.0`（ACCEPTANCE 裡有一條）。
4. git tag 用 `v1.0.0`（**帶 v 前綴**，Release 標題也一致）。

三個地方只要有一處對不上，就退回 Engineer 修，不要自己改。

---

## 4. README.md 必寫內容

README 是給「第一次拿到這個資料夾的人」看的，必須包含：

1. **這是什麼**：一句話說明（自訂觸發器：當 USB 插入／連上 Wi-Fi／到時間／打開程式／按快捷鍵，就自動做動作），免安裝、不聯網、不上傳。
2. **怎麼開**：解壓縮後**整個資料夾一起搬**，雙擊 `CustomTrigger.exe`。**只拿 exe 出來會開不起來**（onedir 需要同層的 dll）。
3. **五種觸發器**：USB 插入（只認可掛載磁碟）、Wi-Fi（沒位置權限時只偵測連線狀態）、時間（睡眠期間不補跑）、程式啟動（認進入前景／出現視窗）、全域快捷鍵（註冊衝突會顯示）。
4. **五種動作**：開資料夾、執行程式、鎖屏（預設要確認）、靜音（預設 30 分鐘自動恢復）、彈通知。
5. **3 個內建範本**：名字與用途各一句，讓第一次用的人按一下就成功。
6. **資料放哪**：`data\`（與 exe 同層），規則、設定、日誌；整個資料夾帶走就是完整備份。
7. **不聯網**：程式不連任何網路，可自行用防火牆或網路監控驗證。
8. **SmartScreen / 防毒提示怎麼處理**：
   - 這是新發布、沒有付費簽章的程式，Windows 第一次開會顯示「Windows 已保護你的電腦」→ 點「其他資訊」→「仍要執行」。
   - 部分防毒可能誤報（本程式會執行程式、鎖屏、靜音，行為與惡意程式相似）→ 先核對下面的 SHA-256 再決定是否加入信任。
   - 核對方法：`Get-FileHash .\CustomTrigger-v1.0.0-win-x64.zip -Algorithm SHA256`，與 `SHA256SUMS.txt` 比對。
9. **怎麼回報問題**：GitHub Issues 連結（Repository 公開，可以直接開 issue），請附版本號、Windows 版本、重現步驟。
10. **授權**：見 `LICENSE`。

---

## 5. CHANGELOG.md 起手

```markdown
# Changelog

本檔案記錄 CustomTrigger 的版本變更。格式參考 [Keep a Changelog](https://keepachangelog.com/zh-TW/1.1.0/)。

## [1.0.0] - 2026-12-05

### 新增
- 五種觸發器：USB 插入、Wi-Fi 連線、指定時間、程式啟動、全域快捷鍵
- 五種動作：開資料夾、執行程式、鎖屏、靜音、彈通知，可組成 1–5 步序列
- 3 個內建範本，首次使用 3 次點擊即可建立規則
- 執行歷史：每次觸發的每一步結果與耗時
- 規則、設定、日誌全存本機 `data\`，程式不聯網

### 已知限制
- USB 只認可掛載磁碟；MTP 手機不保證
- Wi-Fi 無位置權限時只偵測連線狀態，讀不到 SSID
- 時間觸發在睡眠期間不補跑
- 程式啟動只認「進入前景／出現視窗」
- 不做回滾；失敗預設停住

[1.0.0]: https://github.com/alanchan20121201-prog/CustomTrigger/releases/tag/v1.0.0
```

Engineer 若提供 CHANGELOG 草稿，以他的為準，只補「Download / 驗證方式」段落。

---

## 6. SHA-256 校驗碼

打包成 zip 後，在 `dist\` 目錄執行：

```powershell
# 產生 SHA256SUMS.txt（含檔名，格式與 sha256sum 相容）
$zip  = "CustomTrigger-v1.0.0-win-x64.zip"
$exe  = "CustomTrigger\CustomTrigger.exe"
$lines = @()
$dll  = "CustomTrigger\CustomTrigger.dll"
$lines += ((Get-FileHash ".\$zip" -Algorithm SHA256).Hash.ToLower() + "  " + $zip)
$lines += ((Get-FileHash ".\$exe" -Algorithm SHA256).Hash.ToLower() + "  `"$exe`"")
$lines += ((Get-FileHash ".\$dll" -Algorithm SHA256).Hash.ToLower() + "  `"$dll`"")
Set-Content -Path SHA256SUMS.txt -Value $lines -Encoding ASCII
Get-Content SHA256SUMS.txt
```

驗證方（使用者）在 Windows 上：

```powershell
Get-FileHash .\CustomTrigger-v1.0.0-win-x64.zip -Algorithm SHA256
# 將輸出的 Hash 與 SHA256SUMS.txt 的第一行比對（不分大小寫）
```

Linux/macOS/Git Bash：`sha256sum -c SHA256SUMS.txt`。

**規則**：SHA256SUMS 一定要在 zip **建好之後**才產生；之後若重打 zip，必須重新產生。

---

## 7. Release 資產清單

| 資產 | 內容 | 來源 |
|---|---|---|
| `CustomTrigger-v1.0.0-win-x64.zip` | 整個 `dist\CustomTrigger\` 資料夾壓縮 | 打包產物 |
| `README.md` | 單獨提供，讓不下载 zip 的人也能先看 | 專案根 |
| `CHANGELOG.md` | 版本變更 | 專案根 |
| `LICENSE` | MIT License 全文，隨 Release 一併提供 | 專案根 |
| `SHA256SUMS.txt` | zip 與 exe 的雜湊 | 打包後產生 |

### Release 正文（body）骨架

```markdown
## CustomTrigger v1.0.0（免安裝可攜版）

一句話：當 USB 插入／連上 Wi-Fi／到時間／打開程式／按快捷鍵，就自動做你設定的動作。

### 下載
- `CustomTrigger-v1.0.0-win-x64.zip` — 解壓後**整個資料夾一起搬**，雙擊 `CustomTrigger.exe`
- 需要 Windows 10 21H2 以上 / Windows 11（x64），**不用安裝 .NET**

### 完整性驗證
下載後以 `SHA256SUMS.txt` 核對 zip 的 SHA-256。

### 首次開啟提示
本版未做程式碼簽章，第一次開啟可能出現 SmartScreen 提示：點「其他資訊」→「仍要執行」。部分防毒可能誤報（本程式會執行程式、鎖屏、靜音），請先核對 SHA-256。

### 已知限制
（貼 CHANGELOG 的「已知限制」段）

### 授權
本專案以 MIT License 授權，完整條款見隨附的 `LICENSE` 檔案。

### 原始碼
https://github.com/alanchan20121201-prog/CustomTrigger
```

---

## 8. 防毒 / SmartScreen 誤報風險

| # | 風險 | 減緩做法（零成本） |
|---|---|---|
| 1 | **SmartScreen**：新 EXE、無簽章、下載數少，首次開啟跳「Windows 已保護你的電腦」 | README 與 Release 正文寫清楚怎麼按「仍要執行」；附 SHA-256 讓使用者核對；不承諾會消失（要累積下載信譽） |
| 2 | **防毒誤報**：程式會「執行程式、鎖屏、靜音、全域熱鍵」，行為與惡意程式高度重疊 | 用 onedir 不用 onefile；附 SHA-256 與公開原始碼；Release 說明寫清楚行為；被檢舉就把 zip 與雜湊送 Microsoft Defender 誤報回報 |
| 3 | **打包器特徵**：self-contained 解壓到臨時目錄的 DLL 可能被判可疑 | 不開 `PublishSingleFile`（避免自解壓）；不開 `IncludeNativeLibrariesForSelfExtract`；包裝前後都用 Defender 掃一次 `dist\CustomTrigger\` |
| 4 | **資料夾不完整被誤解為壞檔** | README 第一段就寫「整個資料夾一起搬，只拿 exe 會開不起來」 |

---

## 9. 發佈步驟（等 Reviewer 通過後執行）

```powershell
# 1. 建 repo（主人已定：公開）
gh repo create alanchan20121201-prog/CustomTrigger --public --description "Windows 本地規則引擎：自訂觸發器與動作，免安裝、不聯網"

# 2. push 原始碼（.gitignore 要排除 bin/ obj/ dist/ data/）
git init
git add .
git commit -m "CustomTrigger v1.0.0"
git branch -M main
git remote add origin https://github.com/alanchan20121201-prog/CustomTrigger.git
git push -u origin main

# 3. 建 Release，附資產
gh release create v1.0.0 `
  "dist\CustomTrigger-v1.0.0-win-x64.zip" `
  "dist\SHA256SUMS.txt" `
  --title "CustomTrigger v1.0.0" `
  --notes-file release-notes.md
```

**發佈前檢查**：`.gitignore` 不含建置產物與 `data\`；`dist\` 與 `bin\`、`obj\` 不進 repo；README／CHANGELOG 版本與 tag 一致；zip 是乾淨的（沒有測試資料）。

## rc4 reproducible clean build

rc4 pins SDK **10.0.401** through `global.json` with roll-forward disabled.
The application disables source-link, debug-symbol, debug-directory, and
revision metadata emission and maps the checkout root to `/source`. This
removes the checkout branch directory (`v1.1-dev`) from build metadata.

The Reviewer's earlier 1024-byte DLL delta was caused by publishing once from
the stale `obj/bin` state and once after a clean build. The stale WPF/generated
outputs produced the larger DLL. A fresh `bin`/`obj` tree is mandatory:
two independent clean publishes of the same commit are byte-identical.

From the repository root, this is the complete rc4 publish command. It refuses
to overwrite any existing rc4 directory and publishes only
`dist\CustomTrigger-m15-rc4`:

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc4'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc4-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For the release reproducibility proof, run the same clean commands twice into
two new sibling directories, then compare `CustomTrigger.exe`,
`CustomTrigger.dll`, and the sorted `PACKAGE-MANIFEST.sha256`. Never reuse a
previous publish directory.

## rc5 reproducible clean build

rc5 retains the pinned **10.0.401** SDK, deterministic build controls, and
fresh `bin`/`obj` requirement defined for rc4. It publishes only the new
directory `dist\CustomTrigger-m15-rc5`; rc4 and every protected package remain
untouched.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc5'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc5-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

Run that complete clean sequence independently into temporary comparison
directories, then once into `dist\CustomTrigger-m15-rc5`. Compare
`CustomTrigger.exe`, `CustomTrigger.dll`, and the sorted package manifest.

## rc6 reproducible clean build

rc6 retains the pinned **10.0.401** SDK and the deterministic, no-symbol build
controls. It changes V-001 marker targeting and V-006 keyboard routing without
replacing rc5 visuals, stable AutomationIds, or the UIA failure dump. Publish
only into the new directory `dist\CustomTrigger-m15-rc6`; every earlier
directory remains protected.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc6'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc6-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc6 evidence, run the clean sequence independently into two temporary
sibling output directories and compare `CustomTrigger.exe`, `CustomTrigger.dll`,
and the sorted publish manifest. Then clean once more and publish the single
authorized rc6 directory. The final package manifest and `SHA256SUMS.txt` are
generated only after its eight offscreen captures exist.

## rc7 reproducible clean build

rc7 retains the pinned **10.0.401** SDK and deterministic, no-symbol publish
controls. It separates remembered insertion intent from drag-only marker
visibility and corrects verifier expansion and stable-ID selection. Publish only
into the new directory `dist\CustomTrigger-m15-rc7`; every earlier directory,
including rc6, remains protected and must not be overwritten.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc7'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc7-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc7 evidence, run the same clean sequence independently into two temporary
comparison directories and require byte-identical `CustomTrigger.exe`,
`CustomTrigger.dll`, and sorted publish manifests. Then clean once more and
publish the single authorized rc7 directory. Generate all eight offscreen
captures before writing its package manifest and `SHA256SUMS.txt`; run the
AutomationId-only drag verifier with `-StaticCheck` before the final publish.

## rc8 reproducible clean build

rc8 keeps the pinned **10.0.401** SDK and deterministic no-symbol publish
settings. It scopes the application mutex and activation event to the active
data directory, keeps expansion updates incremental, and makes the drag
verifier wait for finite laid-out stable-ID peers. Publish only into
`dist\CustomTrigger-m15-rc8`; rc7 and every earlier package remain immutable.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc8'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc8-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc8 evidence, publish independently into two temporary sibling directories
and require identical sorted manifests and file aggregates. Then clean and
publish the single authorized rc8 directory. Generate the eight offscreen
captures with `--capture`, run the packaged-capture audit and
`scripts\verify-rc8-package.ps1 -BuildCommit <commit>`, and write the package
manifest and `SHA256SUMS.txt` only after captures exist.

## rc9 reproducible clean build

rc9 keeps the pinned **10.0.401** SDK and deterministic no-symbol publish
settings. It enforces exact 40/64-DIP row frames, 16-DIP child-frame
indentation, 32-DIP hit targets around unchanged chip/icon visuals, bounded
multiline path fields, current-path status depth, fifth-level reveal and
insertion, deterministic post-move focus, and screen-safe wrapped tooltips.
Publish only into `dist\CustomTrigger-m15-rc9`; rc8 and every earlier package
remain immutable.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc9'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc9-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc9 evidence, publish independently into two temporary sibling directories
and require identical sorted manifests and file aggregates. Then clean and
publish the single authorized rc9 directory. Generate the eight offscreen
captures with `--capture`, run the packaged-capture audit and
`scripts\verify-rc9-package.ps1 -BuildCommit <commit>`, and write the package
manifest and `SHA256SUMS.txt` only after captures exist.

## rc13 reproducible clean build

rc13 keeps the pinned **10.0.401** SDK and deterministic no-symbol Release
settings. Selected `ScrollableCard` chrome now renders in a zero-layout overlay
outside the clipped content grid, so the 2-DIP rounded Primary frame is complete
without covering the independent category stripe. Publish only into
`dist\CustomTrigger-m15-rc13`; rc12 and every earlier package remain immutable.
The package requires the eight standard captures plus
`09-selected-frame.png`.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc13'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc13-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc13 evidence, publish independently into two temporary directories outside
`dist` and require identical sorted manifests and file aggregates, clean and
publish the single authorized rc13 directory, then generate all nine offscreen
captures with `--capture --capture-commit <candidate>`. Run the packaged capture
audit and `scripts\verify-rc13-package.ps1 -BuildCommit <candidate>`; write the
package manifest and `SHA256SUMS.txt` only after captures exist.

## rc12 reproducible clean build

rc12 keeps the pinned **10.0.401** SDK and the deterministic no-symbol Release
settings from rc10/rc11. `AdaptiveChipPanel` now identifies its title element
by identity rather than visual-child index, so the overflow indicator cannot
occupy or reserve the title slot. The 40/64 row-height rule and the existing
A32 widths and wrap decisions are unchanged. Publish only into
`dist\CustomTrigger-m15-rc12`; rc11 and every earlier package remain immutable.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc12'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc12-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc12 evidence, publish independently into two temporary directories outside
`dist` and require identical sorted manifests and file aggregates, clean and
publish the single authorized rc12 directory, then generate the eight offscreen
captures with `--capture --capture-commit <candidate>`. Run the packaged capture
audit and `scripts\verify-rc12-package.ps1 -BuildCommit <candidate>`; write the
package manifest and `SHA256SUMS.txt` only after captures exist.

## rc11 reproducible clean build

rc11 keeps the pinned **10.0.401** SDK and the deterministic no-symbol Release
settings established for rc10. The main rule grid is now the production UIA
List peer and owns direct `ScrollableCard` ListItem children, avoiding the
generic `ItemsControl` DataItem wrapper. Rule-list key routing and delayed
focus restoration cover SetFocus, arrows, Home, End, and Enter. Publish only
into `dist\CustomTrigger-m15-rc11`; rc10 and every earlier package remain
immutable.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc11'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc11-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc11 evidence, publish independently into two temporary directories outside
`dist`, require identical sorted manifests and file aggregates, then clean and
publish the single authorized rc11 directory. Generate the eight offscreen
captures with `--capture --capture-commit <commit>`, run the packaged-capture
audit, the native UIA probe, and
`scripts\verify-rc11-package.ps1 -BuildCommit <commit>`, and write the package
manifest and `SHA256SUMS.txt` only after captures exist.

## rc10 reproducible clean build

rc10 keeps the pinned **10.0.401** SDK and deterministic no-symbol publish
settings. It makes realized block and rule cards list-item AutomationPeers
with explicit focus, Invoke, ScrollItem, finite geometry, and keyboard
navigation. A32 now measures the complete chip line: any number of chips that
fit in 638 DIP keep the 40-DIP row, a measured total above 638 wraps to 64, and
the second line retains a `+N` overflow chip when needed. Publish only into
`dist\CustomTrigger-m15-rc10`; rc9 and every earlier package remain immutable.

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-m15-rc10'
if (Test-Path -LiteralPath $out) {
    throw "Refusing to overwrite $out"
}
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File (Join-Path $repo 'scripts\clean-rc10-build.ps1') `
    -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
    -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
    -p:PublishRepositoryUrl=false `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:InformationalVersion=1.1.0 `
    -p:PathMap="$repo=/source" `
    -o $out
```

For rc10 evidence, publish independently into two temporary directories outside
`dist`, require identical sorted manifests and file aggregates, then clean and
publish the single authorized rc10 directory. Generate the eight offscreen
captures with `--capture`, run the packaged-capture audit and
`scripts\verify-rc10-package.ps1 -BuildCommit <commit>`, and write the package
manifest and `SHA256SUMS.txt` only after captures exist.

---

## 10. 實測記錄（2026-12-05，G3 打包已執行）

前提：commit **f1afdaf**，`dotnet publish` 參數同 §1，輸出 `dist\CustomTrigger\`。

| 項目 | 結果 |
|---|---|
| publish | 成功（還原 → 編譯 → 輸出 `dist\CustomTrigger\`），dotnet SDK 10.0.401 |
| 產物 | 271 個檔／**155.6 MB** 資料夾（超過原估 70–110 MB）；ZIP **65.0 MB**（Deflate） |
| 為何變大 | self-contained WPF 含 `System.Windows.Forms.Design`、`PresentationFramework.Fluent` 等；已刪掉 12 個非所需語系資料夾，只留 `zh-Hant`（約省 16 MB） |
| exe 版本 | 檔案版本 1.0.0／產品版本 1.0.0／產品名稱 CustomTrigger ✔ |
| 乾淨資料夾啟動 | ✔ 複製到 `%TEMP%\ct-smoke` 雙擊，視窗標題 `CustomTrigger`，首次啟動自動建立 `data\{rules.json, settings.json, logs\, backups\}` |
| 關窗行為 | ✔ 按關閉後程序仍在（縮到系統匣，符合設計）；需從匣「結束」才停 |
| 中文＋空白路徑 | ✔ `%TEMP%\ct-中文 測試\` 能啟動、能建立 `data\`、settings.json 正常寫入 |
| Defender 掃描 | ✔ 對 `dist\` 做 `Start-MpScan` 完成，`Get-MpThreatDetection` 對 CustomTrigger 路徑 **0 筆** |
| SHA-256 | zip `5ca3bcba762225c543bf270c5b53e86adf1c45b49985927098f83be41be863e6`；exe `e5c64a1aaf514a1b14a7144e1cc3daef5e184d06cfcafbb8c42c60c4cdbf0aab` |
| 煙霧測試範圍 | 只開視窗／關窗到匣，未建立任何規則，未觸發鎖屏、靜音、執行程式 |

### 待辦／已知事項

1. **體積超估**：README 若寫了體積請改成「約 155 MB（解壓後）／65 MB（ZIP）」，或由 Engineer 評估是否安全地裁掉 `PresentationFramework.Fluent`、`System.Windows.Forms.Design` 等（WPF 開 trimming 不行，只能逐檔移除，風險要 Reviewer 判）。
2. `dist\` 已在 `.gitignore`（第 5 行），不會進 repo。
3. 已依主人決定採用 MIT License；打包與 Release 時一併附上根目錄的 `LICENSE`。
4. 未建 repo、未 push、未發 Release（等 G5）。

---

## rc-m2 candidate package (v1.1.0 M2)

The M2 candidate uses a new, immutable package directory:
`dist\CustomTrigger-v1.1.0-rc-m2`. It keeps Release version metadata at
`1.1.0`, self-contained `win-x64`, onedir, no trimming, no symbols, and the
pinned .NET SDK `10.0.401`.

Run from the `v1.1-dev` worktree:

```powershell
$repo = (Resolve-Path '.').Path
$out = Join-Path $repo 'dist\CustomTrigger-v1.1.0-rc-m2'
if (Test-Path -LiteralPath $out) { throw "Refusing to overwrite $out" }
powershell.exe -NoProfile -ExecutionPolicy Bypass `
  -File (Join-Path $repo 'scripts\clean-rc-m2-build.ps1') -RepositoryRoot $repo
dotnet publish (Join-Path $repo 'src\CustomTrigger\CustomTrigger.csproj') `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=false -p:PublishTrimmed=false `
  -p:DebugType=None -p:DebugSymbols=false `
  -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
  -p:DeterministicSourcePaths=true -p:EnableSourceLink=false `
  -p:PublishRepositoryUrl=false `
  -p:IncludeSourceRevisionInInformationalVersion=false `
  -p:InformationalVersion=1.1.0 `
  -p:PathMap="$repo=/source" `
  -o $out
```

After publishing, generate the eight standard offscreen captures:

```powershell
& (Join-Path $out 'CustomTrigger.exe') --capture `
  (Join-Path $out 'captures') --capture-commit <candidate-commit>
```

Run `scripts\verify-rc-m2-package.ps1 -BuildCommit <candidate-commit>`.
Write `PACKAGE-MANIFEST.sha256` and `SHA256SUMS.txt` only after all eight
PNG/TXT capture pairs exist. Independent reproducibility is checked by
`scripts\verify-rc-m2-repro.ps1`.

## rc-m2b corrected candidate (v1.1.0 M2)

The corrected candidate is published independently as
`dist\CustomTrigger-v1.1.0-rc-m2b`; it never overwrites rc-m2. Its scripts are
`clean-rc-m2b-build.ps1`, `verify-rc-m2b-static.ps1`,
`verify-rc-m2b-package.ps1`, and `verify-rc-m2b-repro.ps1`.

Release verification must run under the Release configuration so
`--test-clock-file`, `--test-config`, `--test-hooks`, `--expand-blocks`, event
injection, and every smoke switch are compiled out or ignored. The package
verifier writes `capture-metadata.json` from the eight standard offscreen
capture pairs before generating package checksums.

## rc-m2c Reviewer corrections (v1.1.0 M2)

The second correction is published independently as
`dist\CustomTrigger-v1.1.0-rc-m2c`; it never overwrites rc-m2 or rc-m2b. Its
scripts are `clean-rc-m2c-build.ps1`, `verify-rc-m2c-static.ps1`,
`verify-rc-m2c-package.ps1`, and `verify-rc-m2c-repro.ps1`. Publish with the
same deterministic Release settings documented above, then generate the eight
offscreen captures before running the package verifier and reproducibility
check.

## rc-m2d architecture correction (v1.1.0 M2)

The replacement candidate is published only as
`dist\CustomTrigger-v1.1.0-rc-m2d`. Its scripts are
`clean-rc-m2d-build.ps1`, `verify-rc-m2d-static.ps1`,
`verify-rc-m2d-package.ps1`, and `verify-rc-m2d-repro.ps1`. The idle timer,
application trace, `OpenInputDesktop` lock mapping, V-051, D-M2-06, and V-052
evidence are documented in `evidence\RC-M2D-VERIFICATION.md`.

Publish with the deterministic Release settings above, generate exactly eight
offscreen captures with `--capture`, then run the package verifier and
independent reproducibility check. Do not tag or publish a Release for this
candidate.
