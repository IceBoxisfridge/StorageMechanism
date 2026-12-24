# StorageMechanism（儲能機關）— 專案開發與維護指南

本檔為 RimWorld 1.7 模組 **《儲能機關 The Storage Mechanism》** 的專案級常駐規範，新對話開啟本工作區時自動載入。

## 1. 專案基本資訊
- **遊戲版本**：RimWorld 1.7（唯一硬性依賴：Harmony `2009463077`；其餘 DLC 與選配模組皆為零硬依賴軟相容）
- **目前版本**：`v1.0.4`（定義於 `About/About.xml`，變更紀錄在 `CHANGELOG.md`）
- **本地工作區**：`C:\Users\User\Desktop\StorageMechanism_Mod\StorageMechanism`
  - 編譯器與工具鏈位於上層 `..\toolchain\`（`roslyn` / `ilspycmd` / `decomp`），`build.ps1` 以相對路徑自動定位
- **部署目標（不可移動）**：`C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\StorageMechanism`
- **線上倉庫與工坊**：
  - GitHub：`https://github.com/IceBoxisfridge/StorageMechanism`（分支 `main`）
  - Steam Workshop：`https://steamcommunity.com/sharedfiles/filedetails/?id=3860955247`（`PublishedFileId.txt` = `3860955247`）
- **語言偏好**：所有對外介紹（Steam / GitHub / `About.xml`）與預設回覆一律使用**繁體中文**；遊戲內支援繁中／簡中／英文三語（Keyed 與 DefInjected 須保持三語完全對齊）。

## 2. 核心架構與現況
- **D0 兩階段原子帳本**：`Prepare → Commit / Rollback`，零丟物、零複製、保留原始 `Thing` 引用；建築被毀轉入局部安全冷凍層（`SMCryoVault`），讀檔執行四級幽靈自癒（`SMGhostSelfHealer`）。
- **六階單核心原地無損升級（`512 → ∞`）**：建造選單僅保留 `SM_ProtoCore`（512），原地升級 `SM_ArrayCore`（2,500）→ `SM_PhaseMatrix`（12,000）→ `SM_Singularity`（60,000）→ `SM_HorizonCore`（250,000）→ `SM_EternityCore`（∞ 無限）。舊料架 `SM_FieldRack`、`SM_FoldUnit` 已自建造選單移除（保留 defName 相容舊檔，屬於廢案）。
- **DMS 軍工風格貼圖**：92 張自製貼圖與 `_light.png` 呼吸燈遮罩（生成腳本在 `_dev/tools/GenerateTextures.ps1`）。
- **DLC 與選配模組自動封存**：統一由 `Source/Core/SMFeatureGate.cs` + XML `MayRequire` / `MayRequireAnyOf` 管控，未啟用 Odyssey / Biotech / Royalty / Ideology / Anomaly / DMS / Exosuit / VVE / VFE Factories / CeleTech / PUAH / VoidVault / CE 等時完全封存。
- **目錄結構**：
  - Mod 執行本體：`About/`、`Assemblies/`、`Defs/`、`Languages/`、`Presets/`、`Textures/`
  - 原始碼與範例：`Source/`、`StorageMechanism_ExampleAddon/`
  - 線上圖片引用（**勿移動**，Steam 與 README 直接引用）：`docs/images/`
  - 開發草稿／工具／日誌：統一集中於 `_dev/`（`_dev/scratch/` 已 gitignore）

## 3. 現象 → 原始碼快速定位表（修 Bug 第一站）
| 遊戲內症狀 | 優先排查檔案 |
|---|---|
| 製作取料反覆放回進料斗／工作台卡住 | `Source/Jobs/JobDriver_SMFetchForBill.cs`、`Source/Patches/SMDoBillPatches.cs`、`Source/Chips/SMDirectLinkChip.cs` |
| 進料斗吸取異常／與終端篩選不同步 | `Source/Buildings/Building_SMHopper.cs`、`Source/Buildings/SMHopperFilterCore.cs`、`Source/Patches/SMResourceAndStorePatches.cs`、`Source/Storage/MapComponent_StoragePool.Queries.cs` |
| 小人站著不動（Standing）／補燃料／建造／醫療／餵食 | `Source/Patches/SMColonistWorkPatches.cs`、`Source/Patches/SMFixAndFeedPatches.cs`、`Source/Jobs/JobDriver_SMTerminalBase.cs` |
| 丟物／複製／預留死鎖／冷凍層／自癒 | `Source/Storage/MapComponent_StoragePool.*.cs`、`Source/Storage/SMLedgerEngine*.cs`、`Source/Storage/SMCryoVault.cs`、`Source/Storage/SMGhostSelfHealer.cs` |
| 缺 DLC 或他家模組報紅字／黃字 | `Source/Core/SMFeatureGate.cs`、`Defs/**/*.xml`、`Languages/*/DefInjected/**/*.xml`、`Source/Compat/*.cs` |
| 反重力船（Odyssey）起降／黑匣子／氣密牆 | `Source/Patches/SMGravshipLifecyclePatch.cs`、`Source/Buildings/Building_SMBlackboxPod.cs`、`Source/Buildings/Building_SMGravPort.cs` |
| 自律晶片（維生／營養／直連）與方針面板 | `Source/Chips/*.cs`、`Source/UI/Dialog_SMChipPolicy.cs` |
| 機兵改裝架／外骨骼 | `Source/Buildings/Building_SMMechModBay*.cs`、`Source/Buildings/SMMechModSwapEngine.cs`、`Source/Compat/SMMechModSoftBridge.cs` |
| 全圖收納預設／篩選視窗／介面排版 | `Source/UI/Dialog_SMStorageFilter.cs`、`Source/Storage/SMDefaultIntakePreset.cs`、`Presets/DefaultIntakeFilter.xml` |
| 跨圖並網／補給箱／黑市／空投裝填／里程碑換膚 | `Source/Storage/SMGlobalGrid*.cs`、`Source/Storage/SMBlackMarket*.cs`、`Source/Storage/SMPodLoaderEngine.cs`、`Source/Storage/SMMilestone*.cs` |

## 4. 不可違反的開發紅線
1. **單檔行數上限**：`Source/**/*.cs` 每個檔案必須 **≤ 500 行**（`check.ps1 -Strict` 會強制檢查）。
2. **零警告與 CE 隔離**：編譯須為 **0 errors, 0 warnings**；任何 `CombatExtended` 引用僅能存在於 `Source/Compat/Compat_CombatExtended.cs`。
3. **終端落地物必授防回吸租約**：凡將虛空池物品直接落到地面供小人後續使用的路徑，必須立即呼叫 `pool.GrantReabsorbLease(dropped, ...)`，並在多堆目標交接前去重合併（`CoalesceDuplicateTargets`）。
4. **條件封存須雙層同步**：對 Def 加 `MayRequire` / `MayRequireAnyOf` 時，**三語 `DefInjected` 對應節點也必須加相同屬性**，避免未啟用 DLC 時出現翻譯黃字；且不得更改既有 `defName` 或存檔欄位名稱（保護舊檔）。
5. **Steam 描述硬上限**：Steam 創意工坊後端限制為 **8,000 UTF-8 位元組**（非字元數，中文字佔 3 bytes），編輯 `_dev/docs/STEAM_DESCRIPTION.txt` 前必驗 UTF-8 bytes ≤ 7,900。
6. **歷史踩坑紀錄**：修 Bug 前先速覽 `_dev/KNOWN_ISSUES_AND_FIXES.md`，修完新 Bug 後追加一筆紀錄。

## 5. 標準驗證與發布指令（改完程式碼必跑）
```powershell
# 1. 編譯並部署至 RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# 2. 靜態行數、XML、三語對齊與無頭 Harmony 驗證（必須 0 FAIL, 0 WARN）
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict

# 3. D0 原子帳本守恆單元測試（必須 TEST_D0_PASS）
Copy-Item Assemblies\StorageMechanism.dll _dev\scratch\StorageMechanism.dll -Force
dotnet _dev\scratch\TestD0Ledger.exe
```
- **遊戲現場日誌**：`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`（前次啟動為同目錄下的 `Player-prev.log`，找不到時逐檔回退至上一層目錄）
- **詳細除錯流程**：遇 Bug 時載入專案技能 `.agents/skills/sm-bugfix/SKILL.md`。
