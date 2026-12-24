---
name: sm-bugfix
description: 儲能機關（StorageMechanism）RimWorld 1.7 模組專屬修 Bug 標準流程。當使用者回報遊戲紅字、黃字、小人卡住、物資循環、進料斗異常、DLC／第三方模組相容錯誤或存檔異常時自動使用。
---

# StorageMechanism 修 Bug 標準作業程序（Runbook）

本技能確保任何新對話都能以零盲猜、可驗證的方式修復《儲能機關》的 Bug 並防止舊錯重犯。

## 步驟一：先抓現場證據（不許直接猜）
1. **先讀遊戲日誌**：檢查以下兩個檔案的最後修改時間與錯誤片段：
   - `$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`
   - `$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player-prev.log`
   ```powershell
   $dir = "$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios"
   foreach ($f in 'Player.log','Player-prev.log') {
       $p = Join-Path $dir "Logs\$f"
       if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { $p = Join-Path $dir $f }
       if (Test-Path $p) {
           Write-Output "=== $f ($( (Get-Item $p).LastWriteTime )) ==="
           Select-String -Path $p -Pattern 'StorageMechanism|SM_|Hopper|FetchForBill|Refuel|Reservation|Exception|Error' |
               Select-Object -Last 60 | ForEach-Object { $_.Line }
       }
   }
   ```
2. **比對已知歷史踩坑**：讀取 `_dev/KNOWN_ISSUES_AND_FIXES.md`，確認是否為曾修過機制的邊界遺漏或回歸。
3. **依症狀鎖定檔案**：參考根目錄 `AGENTS.md` 第 3 節的「現象 → 原始碼快速定位表」精準閱讀相關 `.cs` / `.xml`。

## 步驟二：跨邊界根因分析與修復
- **追蹤完整資料流**：檢查「觸發（WorkGiver / Harmony Patch）→ 預留（Reservation / OutgoingClaim）→ 執行（JobDriver / Toil）→ 落地或入庫（ReabsorbLease / HopperGuard）→ 讀寫存檔（ExposeData）」。
- **若需檢視原版或第三方模組實作**：使用上層工具鏈 `..\toolchain\ilspycmd\` 或查閱 `..\toolchain\decomp\`（勿盲猜 RimWorld 1.7 內部簽名）。
- **嚴守專案紅線**：
  - 單檔 `<= 500` 行、`0 warnings`、保留既有 `defName` 與存檔鍵名。
  - 終端落地給小人的物品必呼叫 `pool.GrantReabsorbLease(...)` 並做多堆重複目標合併。
  - DLC／選配模組入口必經 `SMFeatureGate` 與雙層 `MayRequire`（Def + 三語 DefInjected）。
- **三次熔斷規則**：若對同一 Bug 連續修補 2–3 次仍未根治，**停止自行猜測**，依全域 `auto-team` 規則並行呼叫 `ChatGPT Plus (codex -p architect · L3)` ＋ `Copilot (copilot --agent architect · L3)` 進行無偏見交叉會診（只給客觀日誌與現場程式碼）。

## 步驟三：強制驗證閉環（缺一不可）
每次改動後，必須在專案根目錄跑完以下三關全部綠燈才可向使用者回報：
```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict
Copy-Item Assemblies\StorageMechanism.dll _dev\scratch\StorageMechanism.dll -Force
dotnet _dev\scratch\TestD0Ledger.exe
```
- 確認 `build.ps1` 顯示 `BUILD OK ... 0 warnings` 並已部署至 `C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\StorageMechanism`。
- 確認 `check.ps1 -Strict` 顯示 `0 FAIL, 0 WARN`。
- 確認 `TestD0Ledger.exe` 顯示 `TEST_D0_PASS`。
- 若改動涉及 API／端點（`Source/API/`）或外部相容橋接（`Source/Compat/`），加跑 `dotnet _dev\scratch\TestS35ApiAndEndpoint.exe` 與 `TestS36FinalCompat.exe`。

## 步驟四：沉澱記憶與同步
1. 在 `_dev/KNOWN_ISSUES_AND_FIXES.md` 追加一行簡明記錄（日期、現象、根因、修復檔案）。
2. 如使用者要求發布或更新版本：同步更新 `About/About.xml`（`<modVersion>`）、`CHANGELOG.md`、`_dev/tools/workshop.vdf`，提交並 `git push origin main --tags`。
3. 回覆使用者時簡明說明：**根因是什麼 → 改了哪些檔案 → 驗證結果 → 遊戲內是否需重啟或操作**（並提醒若要同步 Steam Mod 本體，於 RimWorld 模組管理點「上傳至 Steam 創意工坊」即可）。
