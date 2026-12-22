# 儲能機關 The Storage Mechanism

![Preview](About/Preview.png)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-2bb8a8?style=flat-square)](https://rimworldgame.com/)
[![Steam Workshop](https://img.shields.io/badge/Steam%20Workshop-3860955247-1b2838?style=flat-square&logo=steam)](https://steamcommunity.com/sharedfiles/filedetails/?id=3860955247)
[![License: MIT](https://img.shields.io/badge/License-MIT-e0a83a?style=flat-square)](LICENSE)

> **語言快速跳轉 / Language Jump**: [🇹🇼 繁體中文完整指南](#繁體中文完整指南) ｜ [🇺🇸 English Complete Guide](#english-complete-guide)

---

## 示意圖與全套貼圖預覽 / Schematics & Texture Showcase

### 六階單核心原地無損升級路線 / 6-Tier Single-Core Upgrade Progression
![6-Tier Core Progression](docs/images/01_CoreProgression.png)

### D0 兩階段原子帳本與全物流架構 / D0 Atomic Ledger & Full Logistics Architecture
![System Architecture](docs/images/02_SystemArchitecture.png)

### 全套 92 張失能機關風格貼圖 / All 92 DMS-Styled Textures
![All 92 DMS-Styled Textures](docs/images/03_TextureGallery.png)

---

<a id="繁體中文完整指南"></a>
# 🇹🇼 繁體中文完整指南

**《儲能機關》（The Storage Mechanism）** 是一款為 **RimWorld 1.7** 打造的**失能機關（Dead Man's Switch / DMS）風格**虛空儲存、戰備物流、自律維生晶片與機兵整備模組。底層採用 **D0 兩階段原子帳本**（零丟物、零複製），內建繁體中文、簡體中文與英文三語。

## 一、六階單核心原地無損升級（`512 → ∞`）
建造選單僅保留一座 **T1 初代分揀中樞（`SM_ProtoCore`）**，告別雜亂貨櫃；支援**原地不斷電保物升級**與**一鍵從虛空池拉料**：

| 階段 | 核心名稱 | 容量（槽位） | 耗電 / HP | 特色解鎖 |
|---|---|---:|---:|---|
| **Stage I** | 初代分揀中樞 `SM_ProtoCore` | **512** | 150W / 600 | 無線虛空存取、食物永久保鮮、制式吞吐漏斗 |
| **Stage II** | 陣列主控機關 `SM_ArrayCore` | **2,500** | 350W / 1,200 | 立式／嵌牆／10W 地坪終端、漏斗範圍吸收、機兵改裝架、誘餌偽核、夜間黑市 |
| **Stage III** | 高密相位矩陣 `SM_PhaseMatrix` | **12,000** | 750W / 2,200 | EMP 免疫、太陽閃焰 8h 超級電容、陣地供彈樁、反重力船組件、維生／營養晶片、空投裝填器 |
| **Stage IV** | 奇點折疊核心倉 `SM_Singularity` | **60,000** | 1,400W / 3,600 | 跨地圖並網樞紐、免電定時補給箱、工匠／醫官直連晶片 |
| **Stage V** | 視界坍縮核心 `SM_HorizonCore` | **250,000** | 2,500W / 6,000 | 完全免疫虛空過載事件與 EMP |
| **Stage VI** | 永恆虛空核心 `SM_EternityCore` | **∞（無限）** | 4,000W / 10,000 | 真正無限容量、10,000HP 堡壘級無損裝甲、零滿槽警示 |

## 二、完整支援系統清單
- **D0 兩階段原子帳本與資料安全**：`Prepare → Commit / Rollback`，全程保留原始 `Thing` 引用（皮質棧、基因包、改裝裝備絕不降級）；建築被毀自動轉入**局部安全冷凍層**並支援一鍵解凍；讀檔自動執行四級幽靈自癒；內建 500 筆唯讀稽核日誌與開發者診斷面板。
- **全自動殖民地取料（10 大場景）**：透過立式／嵌牆／10W 地坪錨點終端，自動支援建造選材、工作台製作、醫療救治、手術、進食、自動換衣、設備補燃料、修理故障機器拿零件、餵病患／嬰兒、免信標軌道電台交易（按 `V` 鍵速開全庫）。
- **智慧漏斗與全圖自訂收納預設**：支援接觸／1–5 格範圍吸收、品質／耐久／死人衣／生物編碼（含機兵重武白名單）過濾、地面保留 N 個、拒收診斷；全圖入庫篩選支援一鍵「載入預設 / 存為預設」，開新檔預設排除腐爛物、屍體、死人衣與生物編碼武器。
- **反重力船（Odyssey）與戰備防禦**：氣密儲能艙壁（1,800HP）、艦載配給口與迫降黑匣子救生艙（起降全程守恆）；陣地供彈樁（原版／DMS／VFE 砲塔與迫擊砲秒補彈）；28 格海盜誘餌偽核；戰備三態總閘門、EMP 遮蔽塗層、太陽閃焰 8h 超級電容與零銷毀虛空過載保護。
- **三大自律晶片與機兵改裝架**：自律維生晶片（成癮／基因依賴／預防／戰鬥急救）、營養晶片（昏迷／臥床／太空直輸）、工匠／醫官直連晶片與分群方針面板；`SM_MechModBay` 單幀原子機兵與外骨骼改裝架。
- **後期遙測、跨圖物流、黑市與換膚**：每日／每季折線缺料預測、跨地圖並網與免電定時補給箱、100% 真實重量校驗空投艙／穿梭機秒填與旅隊瞬發、夜間黑市電台（追查熱度機制）、8 項里程碑成就、8 套建築換膚、自訂 RGB 呼吸燈與分批安全退庫工具。
- **開發者 API 與一行 XML 端點**：凍結穩定版 `StorageMechanismAPI` v1.0.0；外部模組僅需一行 `<li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />` 即可接入虛空池（附 [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/)）。

## 三、相容模組清單（零硬依賴）
- **唯一必需前置**：[Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **原生軟相容**：Biotech 基因組裝台、Vanilla Vehicles Expanded / Vehicle Framework、VFE Factories（`ItemProcessor` / `PipeSystem`）、CeleTech 自動化中樞、Pick Up And Haul、Dead Man's Switch / Exosuit Framework、VoidVault（一鍵遷移）、Common Sense、Replace Stuff、TradeHelper、Reel's Turret Pipeline、Combat Extended（獨立隔離檔案）。

---
---

<a id="english-complete-guide"></a>
# 🇺🇸 English Complete Guide

**The Storage Mechanism** is a **Dead Man's Switch (DMS) styled** void storage, tactical logistics, autonomic chip, and mech modification mod for **RimWorld 1.7**. Built on a **D0 two-phase atomic ledger** (zero-loss, zero-duplication) and localized in English, Traditional Chinese, and Simplified Chinese.

## 1. 6-Tier Single-Core In-Place Progression (`512 → ∞`)
Only the **Stage I Prototype Sorting Core (`SM_ProtoCore`)** appears in the build menu — no cluttered storage racks. Upgrade in-place with zero downtime, zero item loss, and **1-click material pull from the void pool**:

| Stage | Core Name | Capacity | Power / HP | Key Unlocks |
|---|---|---:|---:|---|
| **Stage I** | Prototype Sorting Core (`SM_ProtoCore`) | **512** | 150W / 600 | Wireless void pool, permanent freshness, Standard Intake Hopper |
| **Stage II** | Array Master Core (`SM_ArrayCore`) | **2,500** | 350W / 1,200 | Standing/Wall/Floor terminals, ranged hopper intake, Mech Mod Bay, Decoy Core, Black Market |
| **Stage III** | High-Density Phase Matrix (`SM_PhaseMatrix`) | **12,000** | 750W / 2,200 | EMP immunity, 8h solar-flare supercapacitor, Ammo Pylon, Gravship bulkheads, Life/Nutrition chips, Pod Loader |
| **Stage IV** | Singularity Fold Core (`SM_Singularity`) | **60,000** | 1,400W / 3,600 | Cross-Map Void Grid hub, power-free Supply Crates, Direct-Link chip |
| **Stage V** | Horizon Collapse Core (`SM_HorizonCore`) | **250,000** | 2,500W / 6,000 | Full immunity to Void Overload incidents & EMP |
| **Stage VI** | Eternal Void Core (`SM_EternityCore`) | **∞ (Infinite)** | 4,000W / 10,000 | True infinite capacity, 10,000 HP fortress armor, zero full-pool warnings |

## 2. Complete Supported Systems
- **D0 Two-Phase Atomic Ledger & Safety**: `Prepare → Commit / Rollback` preserving exact Thing identity (genepacks, cortical stacks, upgraded weapons, quest items never degrade). Destroyed units seal contents into a **Localized Cryo Vault** with 1-click thaw; load-time 4-stage Ghost Self-Healing; 500-entry read-only Audit Log & Dev Diagnostics.
- **Full Colony Auto-Withdrawal (10 Workflows)**: Standing, Wall, and 10W walkable Floor Anchors supply construction & stuff selection, workbench bills, tending, surgery, meals, apparel optimization, refueling, breakdown component repair, patient & baby feeding, and zero-beacon orbital trading. Press `V` anytime to open the vault UI.
- **Smart Hopper & Default Intake Presets**: Contact or 1–5 tile ranged intake; quality, HP, tainted, biocoded (with mech heavy-weapon whitelist), and Keep-Stock filters; rejection diagnostics; **Map-Wide Intake Filter** with 1-click Save/Load Preset (default preset excludes rotten items, corpses, tainted apparel, and biocoded weapons).
- **Gravship (Odyssey) & Defense Resilience**: Airtight Storage Bulkheads (1,800 HP), Shipboard Supply Ports, and crash-proof Blackbox Pods (3,000 HP, launch/landing conservation checks); Auto Ammo Pylons; 28-tile Pirate Decoy Core; 3-State Readiness Gate, EMP Shield Coating, 8h Solar-Flare Supercapacitor, and zero-destruction Void Overload protection.
- **3 Autonomic Chips & Mech Mod Bay**: Autonomic Life Chip (addictions, Biotech dependencies, preventive care, combat hemostasis & stimulants), Nutrition Chip (unconscious/bedrest/vacuum feeding), Direct-Link Chip (locked crafting/tending supply), and per-group Policy Panel; `SM_MechModBay` for single-frame atomic mech/exosuit refitting.
- **Telemetry, Cross-Map Logistics, Black Market & Skins**: Daily/quarterly line charts with depletion forecasting; Stage IV Cross-Map Void Grid & power-free Supply Crates (offline unloaded-map ledger); Tactical Pod Loader (100% real-mass pod/shuttle loading & instant caravan dispatch); Night Black Market Radio (21:00–05:00 with trace heat); 8 milestones, 8 visual skins, custom RGB breathing lights, safe batch-eject tool, and optional wealth concealment.
- **Developer API & One-Line XML Endpoint**: Frozen `StorageMechanismAPI` v1.0.0 + one-line XML `<li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />` + standalone [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/).

## 3. Compatibility (Zero Hard Dependencies)
- **Required**: [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **Native Soft-Compatibility**: Biotech Gene Assembler, Vanilla Vehicles Expanded / Vehicle Framework, VFE Factories (`ItemProcessor` / `PipeSystem`), CeleTech Automation Hub, Pick Up And Haul, Dead Man's Switch / Exosuit Framework, VoidVault (1-click migration), Common Sense, Replace Stuff, TradeHelper, Reel's Turret Pipeline, and strictly isolated Combat Extended support.

## 4. Build & Publish from Source

```powershell
# Compile & deploy to RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# Automated static, XML, trilingual localization & Harmony verification
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict

# One-shot release pipeline
powershell -ExecutionPolicy Bypass -File publish.ps1 -Version v1.0.1 -Notes "Release v1.0.1"
```

## License
MIT License — Copyright (c) 2026 IceBoxisfridge.
