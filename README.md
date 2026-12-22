# 儲能機關 The Storage Mechanism

![Preview](About/Preview.png)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-2bb8a8?style=flat-square)](https://rimworldgame.com/)
[![Steam Workshop](https://img.shields.io/badge/Steam%20Workshop-3860955247-1b2838?style=flat-square&logo=steam)](https://steamcommunity.com/sharedfiles/filedetails/?id=3860955247)
[![License: MIT](https://img.shields.io/badge/License-MIT-e0a83a?style=flat-square)](LICENSE)

> **《儲能機關》（The Storage Mechanism）** 是一款為 **RimWorld 1.7** 打造的**失能機關（Dead Man's Switch / DMS）風格**虛空儲存、戰備物流、自律維生晶片與機兵整備模組。底層基於 **D0 兩階段原子帳本**，堅持「零丟物、零複製、原地無損升級、單核心極簡基地」的設計理念。

---

## 核心特色 / Key Features

### 1. 六階單核心原地無損升級（`512 → ∞`）
建造選單僅保留一座 **T1 初代分揀中樞（`SM_ProtoCore`）**，告別滿地雜亂貨櫃；支援**原地不斷電保物升級**與**一鍵從虛空池拉料**：

| 階段 | 核心名稱 | 容量（槽位） | 耗電 / HP | 特色解鎖 |
|---|---|---:|---:|---|
| **T1** | 初代分揀中樞 `SM_ProtoCore` | **512** | 150W / 600 | 無線虛空存取、永久保鮮、制式吞吐漏斗 |
| **T2** | 陣列主控機關 `SM_ArrayCore` | **2,500** | 350W / 1,200 | 立式／嵌牆／10W 地坪終端、漏斗範圍吸收、機兵改裝架、誘餌偽核、夜間黑市 |
| **T3** | 高密相位矩陣 `SM_PhaseMatrix` | **12,000** | 750W / 2,200 | EMP 免疫、太陽閃焰 8h 超級電容、陣地供彈樁、反重力船艙壁、維生／營養晶片、空投裝填器 |
| **T4** | 奇點折疊核心倉 `SM_Singularity` | **60,000** | 1,400W / 3,600 | 跨地圖並網樞紐、免電跨圖定時補給箱、工匠／醫官直連晶片 |
| **T5** | 視界坍縮核心 `SM_HorizonCore` | **250,000** | 2,500W / 6,000 | 完全免疫虛空過載事件與 EMP |
| **T6** | 永恆虛空核心 `SM_EternityCore` | **∞（無限）** | 4,000W / 10,000 | 真正無限容量、10,000HP 堡壘級無損裝甲、零滿槽警示 |

### 2. D0 兩階段原子帳本與安全防護
- **Prepare → Commit / Rollback**：存取、拆堆、合堆、升級、交易與跨圖調撥全程保留原始 `Thing` 引用（皮質棧、基因包、改裝武器、生物編碼裝備絕不降級重建）。
- **局部安全冷凍層 ＋ 四級幽靈自癒**：建築被毀僅封存該建築物資並支援一鍵解凍回池；讀檔自動修復損壞引用與殘留預留。
- **戰備三態總閘門**：正常 / 戰備防禦 / 緊急靜默一鍵切換；支援財富隱匿、`V` 鍵快開倉庫與 500 筆唯讀稽核日誌。
- **自訂全圖預設收納條件**：全圖入庫篩選支援「載入預設 / 存為預設」，開新檔自動排除腐爛物、屍體、死人衣與生物編碼武器。

### 3. 全鏈路基地、太空與戰備物流
- **全自動取用**：建造選材、工作台製作、醫療救治、手術、進食、自動換衣、修故障設備、餵病患／嬰兒、免信標軌道交易全自動從虛空池取料。
- **反重力船專精**：`SM_GravWall` 氣密艙壁、`SM_GravPort` 艦載配給口與迫降黑匣子救生艙（`SM_BlackboxPod`），起降守恆、絕不向太空真空傾倒物資。
- **防禦與補給**：`SM_AmmoPylon` 陣地自動供彈樁、`SM_DecoyCore` 28 格海盜仇恨誘餌核心、`SM_PodLoader` 100% 真實重量校驗空投／穿梭機秒填與旅隊瞬發。
- **晶片與機兵**：自律維生晶片（成癮／基因依賴／預防／戰鬥急救）、營養晶片（昏迷／太空直輸）、工匠／醫官直連晶片、分群方針面板；`SM_MechModBay` 單幀原子機兵與外骨骼改裝架。
- **遙測、黑市與成就**：每日／每季折線報表與含預留扣除的缺料日預測、夜間黑市電台（追查熱度機制）、8 項跨圖里程碑成就與建築換膚／呼吸燈改色。

### 4. 開發者 API 與一行 XML 接入
- 凍結穩定版 **`StorageMechanism.StorageMechanismAPI` v1.0.0**（Fail-Closed 參數校驗、D0 原子存取與預留、跨圖調撥與 `OnPoolAuditRecorded` 稽核事件）。
- 純 XML 端點組件：任意建築的 `<comps>` 只需加入一行即可接入虛空庫存池：
  ```xml
  <li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />
  ```
- 隨附完整可載入的示範模組包 [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/) 與開發指南。

---

## 全套 92 張失能機關風格貼圖預覽 / Texture Showcase

![All 92 DMS-Styled Textures](docs/StorageMechanism-Textures.png)

---

## 模組相容性 / Compatibility (Zero Hard Dependencies)
- **必需前置**：[Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **原生軟相容（零硬依賴）**：
  - **Biotech 基因組裝台**（直接讀取並安全校驗虛空池基因包）
  - **Vanilla Vehicles Expanded / Vehicle Framework**（停泊載具 D0 原子補燃料）
  - **Vanilla Furniture / Factions Expanded Factories**（自動識別 `ItemProcessor` / `PipeSystem` 避免漏斗誤吸）
  - **CeleTech 自動化中樞**（軟反射無縫供料）
  - **Pick Up And Haul**（搬運目標全面遵守漏斗過濾器、保留量與防回吸租約）
  - **Dead Man's Switch / Exosuit Framework**（機兵重武白名單與外骨骼模組事務安裝）
  - **VoidVault**（內建一鍵零損吞併遷移工具）
  - **Combat Extended**（獨立檔案嚴格隔離，未載入 CE 時零執行）
- **完整三語支援**：繁體中文、簡體中文、English。

---

## 從原始碼編譯與自動化發佈 / Build & Publish

```powershell
# 編譯並部署至 RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# 靜態與 Harmony 嚴格體檢（檔案行數、XML、三語佔位符、CE 隔離、補丁驗證）
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict

# 一鍵發佈管線（編譯 -> 體檢 -> D0 測試 -> Git Push -> GitHub Release -> SteamCMD）
powershell -ExecutionPolicy Bypass -File publish.ps1 -Version v1.0.1 -Notes "Release v1.0.1"
```

## License
MIT License — Copyright (c) 2026 IceBoxisfridge.
