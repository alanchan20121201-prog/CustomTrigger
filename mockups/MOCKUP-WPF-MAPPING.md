# M1.5 視覺樣張 → WPF 實作對照（2026-12-05）

> 對象：Tech Lead／Engineer。樣張是「質感基準」，不是最終 XAML。
> 樣張：`mockups/index.html`（1180×760 內容區、淺色為主、Lucide v0.468.0 ISC）。
> 截圖：`mockups/screenshots/*.png`（2× 縮放，2360×1520）。
> 規格：`VISUAL-DESIGN.md` §11 結構不變；本文件只把樣張翻成 WPF 做法、代價與簡化版。

## 0. 樣張與檔案

| 畫面 | HTML | 截圖 |
|---|---|---|
| ① 主視窗（6 個捷徑） | `mockups/01-main-list.html` | `screenshots/01-main-list.png` |
| ① 主視窗（空狀態） | `mockups/02-main-empty.html` | `screenshots/02-main-empty.png` |
| ② 積木編輯器 | `mockups/03-editor.html` | `screenshots/03-editor.png` |
| ③ ＋ 插入面板 | `mockups/04-add-panel.html` | `screenshots/04-add-panel.png` |
| ④ 執行歷史 | `mockups/05-history.html` | `screenshots/05-history.png` |
| 深色對照 | `mockups/06-editor-dark.html` | `screenshots/06-editor-dark.png` |

開法：雙擊 `mockups/index.html`（Chrome／Edge），或直接開單頁。全部本機、無外部資源；圖示以 SVG sprite 內嵌。

## 1. 樣張視覺微調（2026-12-05 主人核准，已回寫 §11 v1.2）

| 項目 | 原 §11 | 核准後（現行 §11） | 說明 |
|---|---|---|---|
| 頁面底色 | `#F6F7FB` | `#F4F5F8` | 更中性、少一點藍 |
| 邊框 | `#E3E6EE` | `#E6E9EF` ＋ 內部分隔 `#EEF0F5` | 主框線更淡，靠分隔線與留白分層 |
| 卡片圓角 | 12 | 規則卡 14；積木 10；面板 16 | 大卡片更柔，小列維持 10 |
| 卡片陰影 | 只用浮層 | `0 1px 2px rgba(16,24,40,.04)`；hover 加深 | 極輕環境陰影；可退回純邊框 |
| 主畫面版面 | 清單 | 3 欄卡片（1180）；1024／900 為 2 欄 | 見 §11.10.1 |
| 圖示 | 20 | 列內 15–18（依容器） | 40px 列用 15px 圖示、26px 色塊 |

結構（單頁、＋面板、收合、40px 列）不變；以上數字已寫進 `VISUAL-DESIGN.md` §1.3、§2.4、§11.4、§11.10。

## 2. 全域：顏色、字型、間距

### 2.1 顏色

全部做成 `ResourceDictionary`（`Colors.xaml`），控制項只引用語意 brush：

```xml
<Color x:Key="BgColor">#FFF4F5F8</Color>
<Color x:Key="SurfaceColor">#FFFFFFFF</Color>
<Color x:Key="BorderColor">#FFE6E9EF</Color>
<Color x:Key="TextColor">#FF1A1F2B</Color>
<Color x:Key="Text2Color">#FF596174</Color>
<Color x:Key="MutedColor">#FF68707E</Color>
<Color x:Key="PrimaryColor">#FF2563EB</Color>
<Color x:Key="PrimaryTintColor">#FFEEF4FF</Color>
<Color x:Key="SuccessColor">#FF0F7A52</Color>
<Color x:Key="WarningColor">#FFB45309</Color>
<Color x:Key="DangerColor">#FFC03030</Color>
```

分類色：trigger `#2563EB`、action `#12855B`、control `#6D4AD8`、data `#0E7490`、script `#B42318`；tint 見樣張 CSS `:root`。

**代價：低。** 一次建好，全部畫面受益。

### 2.2 字型

```xml
<TextBlock FontFamily="Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI"
           FontSize="14" LineHeight="22"
           LineStackingStrategy="BlockLineHeight"
           TextOptions.TextFormattingMode="Display"
           TextOptions.TextRenderingMode="ClearType"/>
```

| 角色 | 大小／行高 | 字重 |
|---|---|---|
| 頁標題 H1 | 28／36 | SemiBold |
| 區段 H2 | 22／30（樣張空狀態） | SemiBold |
| 對話框標題 | 16／24 | SemiBold |
| 卡片／積木名稱 | 14–15／20–22 | SemiBold |
| 正文 | 14／22 | Normal |
| 說明 | 13／20 | Normal |
| 註記／英文名 | 12／18 | Normal |

- 英數走 Segoe UI、中文自動落 JhengHei UI；不要整段指定 `Microsoft JhengHei UI` 當第一順位（英文會變寬）。
- **字距**：WPF `TextBlock` 沒有 CSS letter-spacing。樣張的 0.02–0.06em 只在英文小標出現，WPF 直接省略（簡化），不要為此改用 `FormattedText` 自繪。
- **代價：低。** 唯一風險是中文換行與樣張略有差異，驗收看的是相對層級不是像素。

### 2.3 間距與尺寸

| Token | 值 | 用途 |
|---|---|---|
| PagePad | 36 40 | 主畫面內距 |
| CardPad | 18 | 規則卡 |
| RowH | 40 | 積木收合列 |
| RowGap | 6 | 積木間距 |
| ChipH | 20 | chip |
| FieldH | 32 | 參數欄位 |
| Indent | 16／層 | 容器 |
| ToolbarH | 64 | 工具列 |
| StatusH | 32 | 狀態列 |

用 `Thickness` 資源＋`Style`，不要在每個控制項寫死。

## 3. 元件逐一對照

### 3.1 工具列（64px）

- `Grid`：左 brand／中標題／右動作；`Background=Surface`、`BorderThickness="0,0,0,1"`、`BorderBrush=BorderSoft`。
- 按鈕：36 高、`Padding="14,0"`、`CornerRadius=8`、字 14 Medium。
- 主按鈕：`Primary` 底、白字、`DropShadowEffect` 可省；樣張的內高光用 `Border` 疊一層 `#22FFFFFF` 或省略。
- 搜尋框：`TextBox` 36 高、`CornerRadius=8`、背景 `#F7F8FB`、左側 16px 圖示用 `Grid` 疊 `Path`；placeholder 用 `VisualBrush` 或 `TextBox` 模板的 `Tag`＋Trigger（WPF 無原生 placeholder）。
- **代價：低。**
- 簡化：不需要自訂標題列（維持標準 Windows 邊框）；樣張沒有畫 OS 邊框。

### 3.2 規則卡（主畫面）

- `ItemsControl`＋`WrapPanel`（或 `UniformGrid Columns=3`）＋`DataTemplate`；卡片 146 高、`Border CornerRadius=14`、1px `Border`、`Padding=18`。
- `Hover`：`Style.Triggers` `IsMouseOver` 換 `BorderBrush`；hover 陰影用 `DropShadowEffect`（BlurRadius 16、ShadowDepth 2、Opacity .06）可選。
- 圖示色塊：`Border 42×42 CornerRadius=11 Background=tint`＋`Path` 20×20、`Stroke=分類色`、`StrokeThickness=1.75`。
- 狀態 pill：`Border CornerRadius=999 Height=22 Padding="8,0"`＋12px 字＋12px 圖示。
- **代價：低。**
- 簡化：若 hover 陰影造成捲動掉幀，只留邊框變化（VA-4 允許）。

### 3.3 積木收合列（40px）

- 自訂 `ControlTemplate`（或 `Expander` 的 Header）：`Grid` 高度 40、`Border CornerRadius=10`、左側 3px 分類色條（用 `Border Width=3 HorizontalAlignment=Left Margin="0,9"`，或畫在模板內避免圓角外溢）。
- 內容：`Path 15`＋`TextBlock 14 SemiBold`＋chip `ItemsControl`＋右側 `＋`／`⋯`（24×24）。
- 動作按鈕只在 `IsMouseOver`／`IsKeyboardFocusWithin` 顯示；用 `Style.Triggers` 設 `Visibility`（不要 `Opacity` 0 仍可點）。
- 展開：`ToggleButton` 或 `Expander`；`Expander` 內建語意與 UIA 較好，但模板要重寫（`Expander` 預設箭頭與動畫）。建議 `Expander`＋自訂 `ControlTemplate`，`IsExpanded` 綁 ViewModel。
- 參數區：`Grid` 兩欄、`TextBox`／`ComboBox` 32 高、`CornerRadius=6`（TextBox 需模板）。
- **代價：中。** 最花時間的是 Expander 模板與列內 hover 按鈕的焦點行為。
- 簡化：第一版可用 `ToggleButton`＋`StackPanel` 可視性切換（不做高度動畫，反正 A 段不加動畫）。

### 3.4 容器（重複／若）

- 遞迴 `HierarchicalDataTemplate` 或 `ItemsControl`＋子 `ItemsControl`；縮排 `Margin="18,0,0,0"`、左側 2px 線用 `Border Width=2`（`Background=分類色 24%`）。
- 分支標籤：24 高 `Border CornerRadius=999`＋12 Semibold。
- 折疊：容器的 `Expander` `IsExpanded` 控制子 `ItemsControl.Visibility`；收合顯示「重複 3 次・2 個積木」。
- **代價：中**（遞迴模板與拖曳命中測試；拖曳本身是既有功能，不在樣張範圍）。
- 簡化：巢狀到 5 層固定，不必虛擬化。

### 3.5 ＋ 面板（560×620）

- 視窗最上層 `Grid`：
  ```xml
  <Grid Panel.ZIndex="100" Visibility="{Binding PanelOpen, Converter=...}">
    <Rectangle Fill="#57000000"/> <!-- 34% 黑；樣張另有 1.5px 模糊 -->
    <Border Width="560" MaxHeight="620" CornerRadius="16" Background="Surface"
            HorizontalAlignment="Center" VerticalAlignment="Center">
      <Border.Effect><DropShadowEffect BlurRadius="48" ShadowDepth="12" Opacity="0.22"/></Border.Effect>
      ...
  ```
- **模糊背景**：CSS `backdrop-filter` 在 WPF 沒有等價低成本做法（`BlurEffect` 要放在整個內容上，會連文字一起模糊且吃 GPU）。**簡化：只壓暗、不模糊。** 代價：低；視覺差異可接受。
- 焦點鎖：`KeyboardNavigation.TabNavigation="Cycle"` 在面板容器；開啟時 `FocusManager.SetFocusedElement` 到搜尋框；關閉時 `Focus()` 回來源按鈕。
- 分頁：`RadioButton` `GroupName`＋`ControlTemplate`（灰底膠囊、選中白底＋1px 陰影）；或 `TabControl` 重模板。**代價：中。**
- 清單：`ListBox`＋`ItemTemplate` 40 高、`ScrollViewer`；群組標題用 `CollectionViewSource.GroupDescriptions` 或直接在資料前置 group header（簡單）。
- 鍵盤：`ListBox` 內建 ↑↓、Enter；Esc 由 `Window.PreviewKeyDown` 關閉；Tab 在搜尋與清單間切換用 `KeyboardNavigation`.
- **代價：中。**
- 簡化：群組不要 sticky header（WPF 要額外做），靜態標題即可。

### 3.6 執行歷史

- 清單＋`Expander` 列：列 64 高、展開區 36 步列；步驟圓點用 `Border CornerRadius=999` 20×20＋12px `Path`。
- `Segmented` 篩選同 §3.5 的 RadioButton 模板。
- 時間／耗時用 `TextBlock`＋`FontFamily="Segoe UI"`＋`TextAlignment=Right`；等寬數字 WPF 沒有 `tabular-nums`，靠右對齊即可（或 `Typography.NumeralAlignment` 不支援）。
- **代價：低–中。**

### 3.7 圖示

- 來源 Lucide v0.468.0（ISC），`mockups/icons/*.svg` 已下載；`LICENSE-THIRD-PARTY.md` 需列版本與 ISC 全文。
- WPF 做法：把 SVG 轉成 `Geometry`（`Path Data`）放 `Icons.xaml`；`Path Stretch="Uniform" Stroke="{Binding 分類色}" StrokeThickness="1.75" Fill="Transparent"`。
- Lucide 圖示含 `circle`／`line`／`polyline`／`rect`，轉換工具（Inkscape「另存 XAML」、`Svg2Xaml`、或一次性腳本）可保留；不要用 PNG，DPI 會糊。
- **代價：低–中**（一次性轉 30–40 個；之後新增圖示照流程）。
- 簡化：第一版只轉實際用到的 20 個，其餘等出現再加。

### 3.8 焦點、DPI、動效

- 焦點：自訂 `FocusVisualStyle`（2px `Primary`、`Margin=-2`、`CornerRadius` 跟元件一致），只在鍵盤時出現（WPF 預設就是鍵盤焦點才顯示）。
- DPI：`UseLayoutRounding="True"`、`SnapsToDevicePixels="True"`；1px 線在 125% 用整數厚度，不要 0.5。
- 動效：hover 120ms `ColorAnimation`；面板開關 180ms `Opacity`＋`ScaleTransform`（0.98→1）；列表高度不做動畫。**代價：低。**
- 減少動畫：讀 `SystemParameters.ClientAreaAnimation`，關閉時時長 0。

## 4. 代價總表與簡化版

| 元素 | 代價 | 簡化版（若時間不夠） |
|---|---|---|
| 顏色／字型／間距 token | 低 | — |
| 工具列＋按鈕模板 | 低 | 先用預設 Button＋Padding，圓角用 Border 包 |
| 規則卡格線 | 低 | 卡片不 hover 陰影 |
| 積木列模板＋hover 動作 | 中 | ToggleButton＋Visibility，不做展開高度動畫 |
| 容器遞迴＋折疊 | 中 | 只支援 5 層、展開用 Visibility |
| ＋面板（遮罩＋焦點鎖） | 中 | 不模糊背景；群組不 sticky |
| 分頁／segmented | 中 | 用 `TabControl` 預設樣式先上，之後換模板 |
| 圖示 Geometry | 低–中 | 先轉 20 個 |
| 歷史展開列 | 低–中 | 展開區用 `Expander` 預設 |
| 深色模式 | 中（B 段） | 只換 brush 字典，不重畫 |

## 5. M1 收尾 vs M1.5 界線（依 2026-12-05 排程）

- **M1 收尾只做功能**：拖曳修正＋預設空白（零規則、空狀態文案、新規則空白畫布）＋必要回歸。**不做樣張任何視覺項目、不改 token、不換圖示、不動範本卡與入口**；避免做半套。
- **M1.5 一次做完**：本文件全部（版面、＋面板、收合、緊湊、樣張視覺、A 段 token／圖示／按鈕、主視窗卡片格、歷史視覺）。
- 因此 VA-1～VA-10 與 M15 的視覺條目全部掛 M1.5；M1 收尾只驗 **M15-A01／A21／A25** 的功能面（「沒有預建規則」「刪除後回空狀態」「空白編輯器一行提示」），不驗顏色、字級、圖示。A20（範本卡移出主畫面）從 M1 收尾移到 M1.5。

## 6. 樣張做不到／不算缺陷（Reviewer 須知）

| # | 樣張效果 | WPF 實作 | 驗收判定 |
|---|---|---|---|
| 1 | 面板後方 `backdrop-filter: blur(1.5px)` | 只壓暗（34% 黑），不模糊 | 沒有模糊**不算缺陷**；有模糊是加分，不是必須 |
| 2 | 規則卡 hover 陰影加深 | `DropShadowEffect`；100 塊或低階機可關 | 關閉 hover 陰影、只留邊框**不算缺陷**；靜態卡片陰影仍在 |
| 3 | 英文小標 `letter-spacing` | WPF 無 tracking，省略 | 字距差 ≤1px **不算缺陷** |
| 4 | segmented 切換只有選中態 | 可加 120ms 顏色過場，不做滑動指示塊 | 沒有滑動動畫**不算缺陷** |
| 5 | 樣張用 Segoe UI＋JhengHei UI | 同一組字型，WPF metrics 略有不同 | 換行位置不同、字寬差幾 px **不算缺陷**；看層級與 12/13/14/16/28 對不對 |
| 6 | 樣張隱藏捲軸 | 用系統／自訂 8px 捲軸，佔位 | 出現捲軸、內容寬少 8px **不算缺陷** |
| 7 | 樣張無 OS 標題列 | 標準 Windows 視窗框 | 外框高度不同**不算缺陷**；量測以內容區為準 |
| 8 | 深色樣張 | 只做對照，實作在 B 段 | M1.5 沒有深色**不算缺陷** |
| 9 | 卡片格 3 欄 | 內容寬 <1000 自動 2 欄 | 1024／900 變 2 欄**不算缺陷**（A30 要求） |
| 10 | 插圖是 SVG 線稿 | 同一份 SVG 轉 `Path` 或直接 `Image` | 邊緣 1px 差異**不算缺陷** |
| 11 | 樣張資料是假資料 | App 用真實規則／歷史 | 名稱、時間、狀態不同**不算缺陷** |
| 12 | 樣張全為 100% 截圖 | 150% 用 DIP 同尺寸 | 150% 下像素變粗但佈局不變**不算缺陷**；裁切、重疊才算 |

## 7. 實作順序與分段驗收（給 Engineer）

前提：M1 收尾（拖曳＋預設空白）已驗過才開工。每段結束交「該段畫面截圖＋量測數據」，未過不進下一段；全部只動 UI 層，不改引擎、schema、安全模型。

| 段 | 內容 | 估時 | 可獨立驗收的畫面 | 通過條件 |
|---|---|---|---|---|
| 0. Spike | 工具列＋3 張規則卡＋1 個收合積木＋面板骨架（假資料） | 0.5 天 | 主視窗與面板各一張，100%／150% 各一組 | 收合列 40±1px；1px 邊線在 100%／150% 都清楚不糊；面板 560×620 置中；Esc／✕／點遮罩都能關且焦點回來源 |
| 1. Token | Colors／Typography／Spacing／Radii／Shadow 字典，套到主視窗與編輯器 | 0.5 天 | 套用前後同畫面 | VA-1：XAML 抽查無硬編色碼；字級 12／13／14／16／28 與行高正確；不改任何幾何與行為 |
| 2. 主畫面 | 工具列、3 欄規則卡、狀態 pill、空狀態、預設空白 | 0.5–1 天 | 主視窗（6 卡）＋空狀態（乾淨 data） | M15-A01／A21／A25／A30；1180 三欄、1024／900 兩欄；卡片 146±1、圓角 14、陰影一層；VA-2／VA-4／VA-5 |
| 3. 編輯器 | 單頁畫布、觸發器列、40px 收合列、容器＋縮排、展開參數、加入列、狀態列 | 1–1.5 天 | 編輯器（含重複 2 子塊＋1 展開塊） | M15-A02／A03／A04／A14～A19／A23／A24；10 塊＋觸發器＋加入列在 1180×760 不捲動；Enter 展開收合；1024 無橫向捲動；VA-3／VA-6／VA-7 |
| 4. ＋面板 | 遮罩、搜尋、分頁、插入位置、鍵盤、範本分頁、焦點返回 | 1 天 | 面板（空白／有選取／空結果各一） | M15-A05～A13／A22／A26／A28；不拖曳可插 3 塊；Esc 不插入；焦點回原來源；VA-7／VA-9 |
| 5. 歷史 | 64px 列、篩選、展開步驟、狀態 pill | 0.5 天 | 執行歷史（含展開與失敗列） | M15-A29；列 64±1；篩選即時；1024／900 不破版；VA-10 |
| 6. 回歸／收尾 | 100 塊、150%、UIA 名稱、全量 M15 | 0.5 天 | 全畫面 | 全部 M15 通過；100 塊捲動不掉幀（hover 陰影可關）；UIA 名稱正確；無功能回歸 |

**依賴**：0 → 1 → 2 → 3 → 4 → 5 → 6。2 與 3 都依賴 1；4 依賴 3 的畫布與插入點；5 可在 4 之後獨立做。總計 **4–5 工程日**（含 spike；不含 M1 收尾與 B 段深色）。

**每段要附的量測**：列高、圓角、卡片寬、1px 線在 100%／150% 的截圖；面板焦點去向；M15 對應條目的 pass/fail。


## 8. 自適應與全視窗排版（2026-12-06 追加）

### 8.1 自適應積木

- 標題列用 `Height="Auto"`＋`MinHeight=40`＋`MaxHeight=64`；名稱 `TextTrimming=CharacterEllipsis`、`TextWrapping=NoWrap`；chips 放 `WrapPanel`，第二行縮排 48。
- 右側 ＋／⋯ 保留固定 48px（`Width=48`），只切換 `Visibility`／`Opacity`，避免 hover 造成重排；握把用 `Adorner`／絕對定位，不佔版面。
- 拖曳開始時把每列 `Height` 固定為當下 `ActualHeight`，放開後恢復 `Auto`；不做高度動畫。
- 參數欄：`TextBox MinHeight=32 MaxHeight=96 TextWrapping=Wrap VerticalScrollBarVisibility=Auto`；下拉／開關固定 32。
- 參數區外層 `ScrollViewer MaxHeight=360`；積木 `MaxHeight=424`。錯誤訊息 `TextWrapping=Wrap`。
- 100 塊／100 條規則：`VirtualizingPanel.IsVirtualizing="False"`，全部 realize；容器用 `ScrollViewer`，UIA 才拿得到 BoundingRectangle。
- **代價：中**（模板改 Auto 高度、拖曳凍結、文字換行）；估 1.5–2 天含回歸。

### 8.2 全視窗排版

- 字型 fallback：`Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei, Microsoft YaHei UI, Microsoft YaHei`；H1 可用 `Segoe UI Variable Display`。
- 用 §2.2 的 token 做成 `Typography.xaml` 的 `Style`（`TextBlock` 的 FontSize／LineHeight／FontWeight／Foreground），不要每個畫面手寫。
- 行高 `LineHeight`＋`LineStackingStrategy=BlockLineHeight`；段落 `TextWrapping=Wrap`＋`MaxWidth=420/520`。
- 截斷 `TextTrimming=CharacterEllipsis`＋`ToolTip`；參數欄用 `Wrap` 不用 trimming。
- 數字：時間／耗時用固定 `Width`＋`TextAlignment=Right`；WPF 無 tabular-nums，不引入字型。
- 對比：`#68707E`（muted）、`#0F7A52`（success）為 AA 值；不得再調淡。
- **代價：低–中**（主要是套 Style 與逐畫面走查）；估 0.5–1 天。

### 8.3 對 §7 的影響

若 M1.5 補做，插在「3 編輯器」與「4 ＋面板」之間：3b 自適應＋字型 token（2–3 天），再驗 A32–A46；總工期變 **7–9 工程日**（含 spike、V-006 與回歸）。若排不進，建議 M1.5.1 補，不拖到 M2。


### 8.4 微互動（WPF）

- 卡片 hover：`RenderTransform` `TranslateTransform Y=-1`，`DoubleAnimation 120ms`；`IsMouseOver` Trigger；減少動畫時不啟用。
- 按鈕 press：`TranslateTransform Y=1`、80ms；`IsPressed` Trigger；放開反向 120ms。
- 面板／Toast：`Opacity`＋`ScaleTransform`／`TranslateTransform`，180/120ms；`Popup` 或最上層 Grid。
- 捲軸：自訂 `ScrollBar` 模板寬 8、`Thumb` r 4、最小長 32；`ScrollViewer` 不改內容寬。
- Toast：`Border` 底部置中、`Margin=0,0,0,56`（狀態列 32＋24）、`MaxWidth=480`、2.6s `DispatcherTimer`；一次一個，不搶焦點。
- 這些全是 UI 層，不改引擎；預估已含在 §8.1–8.2 的 2–3 天。
