# CustomTrigger｜Reviewer

這是「自訂觸發器（CustomTrigger，item 25）」的專屬 Home 對話，不沿用 ApexCurve 或任何舊軟件的對話。

## 專案位置

`C:\Users\alanc\Desktop\CustomTrigger`

- `DESIGN.md`（v1.2）
- `ACCEPTANCE.md`（v1.3，92 條：79 硬／13 建議）
- `TEST_PLAN.md`（v1.5，208 條：B 107／M 87／K 14）
- `MAPPING.md`（92 條驗收 ↔ 測試條，90 直接、2 部分、0 未覆蓋）
- `RISKS.md`（三個阻斷風險：免管理員／UAC、參數注入、觸發風暴）
- `FEASIBILITY.md`（Engineer G1）

## 這個對話要做的事

1. Engineer 交碼（G2）後，在這裡做 G4 實測：建置、啟動、5 觸發 × 5 動作、序列與 onError、timeout／single-flight、日誌與隱私、打包後 EXE。
2. 缺陷、證據、復測與判定都留在這裡；共享群只貼結論。
3. 對照 `MAPPING.md` 逐條回報驗收結果，最後產出 G4 報告給 Tech Lead。

目前狀態：等 Engineer 交碼，尚未開始測試。
