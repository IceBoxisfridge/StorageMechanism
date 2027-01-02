# 儲能機關 The Storage Mechanism

![Preview](About/Preview.png)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-2bb8a8?style=flat-square)](https://rimworldgame.com/)
[![Steam Workshop](https://img.shields.io/badge/Steam%20Workshop-3860955247-1b2838?style=flat-square&logo=steam)](https://steamcommunity.com/sharedfiles/filedetails/?id=3860955247)
[![License: MIT](https://img.shields.io/badge/License-MIT-e0a83a?style=flat-square)](LICENSE)

> **語言快速跳轉 / Language Jump**: [🇹🇼 繁體中文完整指南](#繁體中文完整指南) ｜ [🇺🇸 English Complete Guide](#english-complete-guide)

---

## v2.1.5（2027-01-02）多層 O(1) 熱路徑效能引擎、通用自動找物與 5 項原版工作直連、5 項模組軟橋接、機兵整備改裝架重構與交易式 7 階品質取物介面

- **多層 O(1) 熱路徑快取＋編譯 IL 反射加速引擎**：新增 Tier 0 `GetFast`（實測 200×+ 加速）、Tier 1 營運規則零閉包快照（15×+）、Tier 2 單品項可用堆疊彙總快取與桶複用（250×+）、Tier 3 同刻終端尋路／建造預檢快取、`Building_SMStorageUnit` 擴充快取、`IsGoodStoreCell` O(1) 短路，以及 `SMFastReflect` 編譯 IL 委託（全面替換相容橋接熱路徑反射）。
- **通用自動找物放大器＋5 項原版工作直連（參考 Magic Storage 與超維儲存架構，嚴守 D0 原子帳本）**：補丁 `ItemAvailability.ThingsAvailableAnywhere`、`PlayerItemAccessibilityUtility.PossiblyAccessible` 與 `GenClosest.ClosestThing_Global_Reachable`（經 O(1) `ListerThings` 反向驗證映射）；直連**釀酒桶裝麥汁**、**Biotech 廢料霧化機**、**機械族載體（Warqueen 等）**、**運輸艙／任務穿梭機與深淵傳送門自動裝貨**，以及**空手自由殖民者安全拾取倉內武器**。
- **新增 5 項零硬依賴模組相容**：原版＋**MinifyEverything** 倉內迷你建築安裝（經 `Blueprint_Install.TryReplaceWithSolidThing`）、**Universal Blueprints** 藍圖預覽材料數、**Vanilla Cooking Expanded** `CompMealUpgrade` 升級餐點計數、**[A6K] Shared Tools** 工具架與 **Livestock Automation** 飼料槽按需補貨。
- **機兵整備改裝架重構與受傷機械族自動進架維修**：嚴格限定僅顯示可裝備武器與外骨骼／機兵改裝件（徹底排除衣服、仿生器官、子核心等雜物，停靠時預設僅顯示相容項目）；修復無 `CompMechRepairable` 之 DMS／自訂機兵外傷自動進架維修、不再被遠端機械師預留卡死，並加入無進展防卡位自動離架。
- **核心庫存升級：原版全 7 階品質分級＋交易清單式多欄取物表**：直接採用原版 `QualityUtility.AllQualityCategories` 品質名稱並支援「以上／單階」切換；新增可點擊升降冪的交易式多欄表頭（品名／品質／耐久／單價／庫存）、滑鼠滾輪調量、右側「取」秒取鈕、TradeHelper 式「待取清單 (N)」總覽與底部重量（kg）／估值（$）統計。

## v2.1.4（2027-01-02）建造選材／Replace Stuff、通訊台白銀與 GTG／CeleTech、真空核心與多趟原子加油／Vehicle Framework、Equip Manager 軟橋接與批次購物車／晶片修正（特別感謝：晕3D的屑喵喵）

- **建造選材識別全倉庫存（原版＋Mod 建築＋Replace Stuff）**：即使材料全數存於倉庫，原版建造選單與 `Replace Stuff` 替換材質選單皆能直接選用（不污染全域 `ListerThings`）；同步修正 `ResourceCounter` 缺鍵漏計與強制建造在途需求判定。
- **通訊台白銀交易修復與 GTG／CeleTech 相容**：修復軌道／地面交易重複扣減本次預留白銀、部分預留未清與賣出例外孤兒救援；新增 **GTG Trader Core** 回收商船（HomeArea／FullMap 範圍）白銀與貨物曝光、**CeleTech 貿易穿梭機**直存，並調整 `ResolveTrade` 優先序避免與 VGE1 衝突。
- **真空核心取料、跨堆／多趟原子加油與載具加油**：修復核心於 Odyssey 真空／無非真空鄰格時誤阻擋終端取料；重構 `SMRefuelPatches`／`JobDriver_SMDeliverRefuel` 支援跨堆彙總與超過單次負重之多趟原子加油、統一強制禁用判斷與 VGE `CompBoxRefuel` 守衛；新增 **Vehicle Framework** 手動／自動加油軟橋接。
- **`[DR] Dream's Equip Manager` 裝備管理軟橋接**：支援在裝備管理面板直接瀏覽與指派倉內護甲／服裝／武器，走 D0 原子預留＋防回吸租約＋失敗回滾，與 Magic Storage 共存互不干擾。
- **批次購物車與晶片細節優化**：出庫拆堆回滾、大批取物合併刷新資源統計、晶片實際服藥後才冷卻、手動領取合成餐不受 85% 自動飽食門檻限制且餐廳終端檢查站位允許區。
- **特別感謝 / Special Thanks**：感謝玩家 **晕3D的屑喵喵** 提供 213 模組合集與詳盡回報，促成建造選材、通訊台白銀、手動加油與多款第三方模組相容一次到位。

## v2.1.1（2027-01-02）交易式行內取物與購物車、圖示網格檢視、核心升階就近取料、晶片雙向協調與 D0 深度體檢修復（特別感謝：Яндекс.Мразь）

- **庫存取物介面升級**：新增行內步進器（`<< / - / [數字框] / + / >>`）、跨分類批次購物車（含自動記憶「取出時禁止」）、來源 Mod 與品質快篩，以及清單 ⇄ 圖示網格切換；新檔預設入庫改為全允許僅排除 10 項特殊篩選。
- **核心升階材料就近取料與晶片協調修復**：修正核心原地升階優先撿取地圖遠處地面材料而忽略身旁終端／艦載配給口之缺陷；新增 `SMChipWorkCoordinator` 協調自律／營養晶片與日常服藥／取餐／送飯流程，修正過量預測誤讀 `ChemicalOverdose` → `DrugOverdose`，並修復 DMS Synthriada 付款暫存容器與固定站位終端 `AccessCell` 允許區檢查。
- **特別感謝 / Special Thanks / Особая благодарность**：再次感謝 Steam 工坊玩家 **Яндекс.Мразь** 細心回報核心升階遠距取料問題（Thanks again to **Яндекс.Мразь** for reporting the upgrade material distance issue / Ещё раз спасибо **Яндекс.Мразь** за сообщение об ошибке выбора материалов при улучшении хранилища）。

## v2.1.0（2026-12-31）原版 1.7 核心層無痛適配完全體、終端按需取料、16 款第三方相容（含 DMS Synthriada 基因塔）、黑市 3–7 天隨機開啟與儲存規則即時自動套用

- **原版 1.7 核心層無痛適配完全體**：直接掛鉤《環世界》核心取料與互動 API，使原版與大量復用核心方法的第三方模組免授權自動適配：
  - 迫擊炮／人工炮塔 40 格供彈與燃料（`JobDriver_ManTurret`）、全域醫療找藥（`HealthAIUtility.FindBestMedicine`，涵蓋《異邪》收容平台治療與續藥）、《文化》造型站染色與 `PaintUtility` 油漆原語；
  - 通用互動物件一點備料（`InteractionUtility.OrderInteraction` 雙重載＋完整逆序回存）、任務物資可見性（`PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas`）；
  - 《生物科技》超凡膠囊造基因與成品 `Xenogerm` 異種基因植入選擇窗、臥床囚犯送飯／血袋照護、化學依賴／成癮／娛樂飲食，以及殖民者隨身藥物攜帶配額、個人庫存配額與出門自帶乾糧直連；
  - 修正「允許區」與後端儲能核心座標耦合問題，並附 [第三方模組免授權適配開發指南](docs/MOD_COMPAT_GUIDE.md)。
- **終端按需取料 ＋ 16 款第三方模組零硬依賴相容**：核心新增「終端按需取料」開關（免設供應架即可按需送出材料），按需架完整識別 Pick Up And Haul 背包搬運在途狀態；零硬依賴適配 **失能機關－合成三聯體（DMS Synthriada）** 基因塔（`DMS_GeneFarm` 基因掠奪／剝離／複製／誘變／重構）與背包燃料、VEF 加工／副燃料、Fortified、VQE Generator（含原子加油）、DMS AssemblyMaster／Legion AXF12、Dubs Bad Hygiene／Paint Shop、Naname Floors 與 Alpha Genes，全部通過離線 1.7 實機驗收。
- **黑市 3–7 天隨機開啟與左上角提示**：取消夜間限定，改為每 3–7 天隨機開啟 24 小時，結束後再冷卻 3–7 天；每次開啟時於螢幕左上角彈出綠色提示訊息（顯示貨單數與開放時長）。
- **儲存規則比照原版即時自動套用**：移除「套用篩選／取消」按鈕，點開儲存規則後凡勾選物品、調整耐久／品質滑桿、套用快速預設或變更全圖漏斗優先度，皆即時自動套用並同步全圖所有吞吐漏斗。

## v2.1.0 (2026-12-31) Full RimWorld 1.7 Core-Layer Adaptation, Terminal On-Demand, 16 Third-Party Bridges (incl. DMS Synthriada), 3–7d Random Black Market & Instant Auto-Apply Storage Filter

- **Full RimWorld 1.7 Core-Layer Adaptation**: Hooks core vanilla APIs so both vanilla workflows and third-party mods reusing them work seamlessly without per-mod patches: 40-cell mortar/turret ammo & fuel, global `FindBestMedicine`, Styling Station & `PaintUtility` dyeing, atomic `OrderInteraction` staging, quest item accessibility, Biotech Archites & `Xenogerm` implantation, prisoner/hemogen care, chemical/joy ingestibles, plus colonist drug carry quotas, inventory stock, and packed travel food. Fixed Allowed-Area decoupling and added [`docs/MOD_COMPAT_GUIDE.md`](docs/MOD_COMPAT_GUIDE.md).
- **Terminal On-Demand & 16 Zero-Hard-Dependency Mod Bridges**: Added toggleable map-wide Terminal On-Demand supply, Pick Up And Haul backpack inbound awareness, and soft-reflection bridges for **DMS Synthriada** (`DMS_GeneFarm` gene theft/strip/copy/mutate/rebuild + `CompTickBackpack`), VEF, Fortified, VQE Generator (atomic fueling), DMS AssemblyMaster / Legion AXF12, Dubs Bad Hygiene / Paint Shop, Naname Floors, and Alpha Genes — all verified live in RimWorld 1.7.
- **3–7 Day Random Black Market + Top-Left Toast**: Removed night-only restriction; channel now opens randomly every 3–7 days for 24 hours, then cools down 3–7 days, firing a top-left positive event toast on every opening.
- **Vanilla-Like Instant Auto-Apply Storage Filter**: Removed the Apply/Cancel buttons; checkbox edits, HP/quality sliders, quick presets, and map hopper priority now apply and sync map-wide immediately as you edit.

## v2.0.5（2026-12-30）完整俄語本地化、虛空供應架與《異邪》儀式支援（特別感謝：Яндекс.Мразь）

- **完整俄語本地化（Русский）**：新增全部 26 份俄語翻譯檔（含主介面 1,053 組 Keyed 字串、17 份核心 DefInjected 與 8 份 Anomaly / Biotech / Mech / Odyssey 選配條件翻譯），並通過 RimWorld 1.7 無 DLC 與全 DLC 實機俄語載入零錯誤驗證。
- **v2.0.0–v2.0.4 累積更新**：新增「虛空供應架（常備補貨／僅按需補貨）」（含在途搬運防重複補貨、多小人與不同允許區並行排程修正）、《異邪》儀式祭品與碎片互動取料支援（含讀檔預留恢復），以及依已啟用 DLC 條件載入翻譯（`LoadFolders.xml` + `Optional/`）消除未裝 DLC 翻譯警告。
- **特別感謝 / Special Thanks / Особая благодарность**：感謝 Steam 工坊玩家 **Яндекс.Мразь** 留言提出俄語本地化建議（Special thanks to **Яндекс.Мразь** for requesting Russian localization / Особая благодарность **Яндекс.Мразь** за запрос русской локализации）。

## v1.9.1（2026-12-28）Achtung! 進檔彈窗機制與附日期三頁教學、散熱再平衡、DMS 組裝台相容與深度修復

- **Achtung! 同款觸發機制 ＆ 附日期三頁教學彈窗**：改以 `Game.FinalizeInit` ＋ `Root.Update` 於進入存檔完成載入後自動彈出（不再於主選單打擾），搭配 DMS 三頁卡片式介面（更新重點／快速教學／操作速查）、版本日期徽章（`v1.9.1 | 2026-12-28`）與雙層免打擾開關。
- **智造散熱再平衡 ＆ DMS 自封裝組裝台相容**：調降智造演算主伺服器發熱並強化核心極寒降溫，同階同房即可打平室溫；自動製作終端免改第三方模組直接相容 DMS 自封裝機兵組裝台。
- **營養晶片主動供餐 ＆ 主餐庫存鎖定**：營養維生晶片支援 50% 飽食度主動微輸（晶片方針可調 20%–85%）；營養合成頁新增主餐常備鎖定與顯眼左上角產出提示鈕，同步修復 6 項 P0 深度審查隱患、精簡程式至 153 檔並全面重寫 27 件物品文案與非 AI 藍圖封面。

## v1.9.1 (2026-12-28) Achtung!-Style Trigger, Dated 3-Tab Guide, Thermal Rebalance, DMS Compat & Audit Fixes

- **Achtung!-Style Trigger & Dated 3-Tab Guide**: Pops up once per release right after entering a colony via `Game.FinalizeInit` + `Root.Update` (never on the Main Menu), presenting the 3-tab DMS card UI with explicit release dates (`v1.9.1 | 2026-12-28`), immediate seen persistence, and a permanent opt-out checkbox.
- **Thermal Rebalance & DMS Constructor Support**: Reduced Mainframe Server heat and boosted Core cryo cooling to balance naturally in the same room; Auto-Fabrication Terminals now operate DMS Sealed-Automatroid Constructors cleanly without modifying third-party mods.
- **Proactive Nutrition Chips, Meal Locking & Audit Hardening**: Added 50% proactive feeding (20%–85% configurable), main-meal stock locking, top-left production notice toggle, 6 P0 deep-audit fixes, codebase slimming (163 → 153 `.cs`), rewritten 3-language item descriptions, and a non-AI DMS blueprint cover.

## 1.7.0 全日常閉環、極寒低溫機房、軌道靜默博弈與 CE 實裝

- **日常最後一公里全打通**：地面商隊／訪客／徵稅官交易接入虛空池；新增獄卒送飯、馴獸訓練領料、前中期原版藥物策略、工作台成品直接回庫、V 鍵打包建築一鍵安裝，以及營養膏機、生長槽、血袋與生物塑形艙直連。
- **極寒低溫機房與軌道查緝博弈**：運作中的核心會吸收室溫降溫至極寒（T1 `-4°C` 至 T6 `-35°C`，可開關）；高黑市熱度將觸發軌道電磁查緝預警，及時切入「應急靜默」即可規避並降溫。
- **清場、反重力船與生態升級**：新增「虛空框選回收」拖曳指令與 `SM_GravPort` 起飛前一鍵收艙；已研究高階核心支援分基地直建；實裝 Combat Extended 砲塔供彈橋接；模組設定提供「硬核／標準／極簡」三檔平衡預設。

## 1.7.0 Full Colony Loops, Cryo Cooling, Orbital Scan & CE Bridge

- **Complete Colony Workflows**: Ground caravan/visitor/tribute trading, warden prisoner meals, animal taming/training feed, vanilla drug policies, direct workbench product deposit, 1-click minified building reinstall, plus Nutrient Paste Dispenser, Growth Vat, Hemogen, and Biosculpter Pod integration.
- **Cryogenic Core Cooling & Silent Evasion**: Active cores absorb room heat for sub-zero vaults (`-4°C` at T1 down to `-35°C` at T6, toggleable); high Black Market heat triggers Orbital EM Trace Scans that can be evaded via Emergency Silent mode.
- **Tools, Gravship & Ecosystem**: Drag-box Void Area Sweep designator, GravPort one-click pre-launch cabin sweep, direct sub-base building of researched high-tier cores, isolated Combat Extended turret ammo bridge, and Hardcore/Standard/Casual settings presets.

## 1.6.0 機關總控台、V 鍵升級與核心體驗優化

- **統一「機關總控台」**：按 `V` 開庫存後點右上角「機關總控台」，或選取核心／終端一鍵開啟。單一側欄視窗整合總覽遙測、生產工地、錢袋黑市、戰備晶片、跨圖遠征與換膚稽核，大幅精簡核心與終端底部 Gizmo 按鈕。
- **V 鍵庫存進化**：每行右側可直接置頂與鎖定／解鎖，右鍵行內開啟快捷選單，支援按可用量、名稱、品質、價值、耐久排序（置頂物資跨檔記憶）。
- **開荒期無縫銜接**：階段 I 初代核心自帶基礎取物終端能力（無需等到階段 II 也能自動取料）；電磁遮蔽塗層提前至階段 II 解鎖；漏斗支援進階配置複製貼上。
- **交易／效能／預覽補強**：修復白銀保底與部分預留導致軌道交易及工作台整堆被擋的問題；優化大倉庫漏斗槽位掃描效能；新增黑市購後餘額預覽、戰後缺裝定位清單（不強拆）與跨圖調度唯讀試算。

## 1.6.0 Control Console & UX Overhaul

- **Unified Control Console**: Open from the inventory header (`V`) or any core/terminal. Consolidates Overview/Telemetry, Factory, Wallet & Black Market, Defense & Chips, Cross-Map Grid & Field, and Skins/Audit into one clean sidebar window, slimming core & terminal Gizmos.
- **Inventory (`V`) Upgrade**: Inline pin-to-top and lock buttons on every row, right-click quick actions, and multi-mode sorting (Available / Name / Quality / Value / HP).
- **Early-Game & Hopper Polish**: Stage I cores now act as built-in touch terminals right away; EM shield coating unlocks at Stage II; hoppers support Copy/Paste of advanced settings and filters.
- **Fixes & Previews**: Fixed orbital trade and workbench whole-stack lockout with Silver reserves/partial claims; optimized hopper capacity checks via per-def buckets; added Black Market balance preview, post-combat missing gear locator, and read-only cross-map transfer dry-run.

## 更新與教學

每版首次進入殖民地會自動顯示。切換更新和教學分頁，按 X 或 Esc 關閉。可從庫存左下角重看，也能在模組設定關閉自動顯示。安裝後可執行 `.\SM.cmd SyncCheck` 比對兩份模組。

## 指揮中心與本機更新

V 開啟庫存，再選指揮中心。選取有開關的設備時用 Shift+V。從錢袋設定白銀保留額，再決定個別物品是否鎖定。生產、戰備、背包、遠征等自動功能按需開啟。更新前保留存檔副本。詳情見 [歷版重點](CHANGELOG.md)。

開發從 [AGENTS.md](AGENTS.md) 和 `.\SM.cmd Status` 開始。查 [工具位置和隔離升級流程](_dev/TOOLS.md)。

## 1.1.0 物流中心

按 V 開庫存，再點「物流中心」。也可選取儲能核心直接開啟。更新後建議另存殖民地再試用，既有定時補給箱會沿用原排程。

- **殖民地總覽**列出各地可用物資、昨日與今日出庫，以及 3 天和 7 天的加權趨勢。出庫包含調度和補給。
- **補給與戰備**沿用階段 IV 跨圖戰術補給箱。醫院可設「本地常備」30 份藥品，廚房設 50 份料理。按綠色品名可指定數量領出。箱中物品須先領出供地面使用。
- **一鍵戰備**會啟用戰備防禦並補充設為「戰備專用」且允許自動補給的箱子。勾選敵情自動戰備才會自動切換。手動戰備請按「正常模式」解除。
- **裝備套組**可自訂主武器、衣甲和藥品，選人後下令到終端領裝。一般武器和衣甲可能換下，請先確認。中途取消工作時，請到終端旁檢查已取出的物品。
- **跨圖調度**需在供需兩地分別加入同種物資並啟用。例：主基地鋼材 100 開送，分基地鋼材 50 開收。自動調度只取主基地超過 100 的可用量，將分基地補至最多 50。此保留量只適用於自動調度。

## Command center

Open the inventory with V (Shift+V when selecting a powered device), then choose Command center. Set a silver reserve in Wallet & vault. Enable workbench, combat, pack and field features individually. Keep a pre-upgrade save for rollback.

## 1.1.0 Logistics

Open the vault with V and select Logistics, or use a storage core. Keep a pre-update save. Existing crates keep their original schedule.

- View loaded vaults, outgoing items including transfers, and depletion estimates from 3- and 7-day trends.
- Set Stage IV crates to local stock or defense reserve. Click a stocked item to withdraw an amount for use on the ground.
- Mobilize to fill enabled defense crates. Automatic alerts are optional. Manually activated defense stays on until changed.
- Create a loadout with a primary weapon, apparel and medicine. Select a colonist and issue orders via a reachable terminal. Existing gear can be replaced.
- Enable transfers and configure the same resource on both linked maps. Set Out on the source and In on the destination. Targets protect the sender's reserve and cap incoming shipments for automatic transfers.

## 示意圖與全套貼圖預覽 / Schematics & Texture Showcase

### 六階單核心原地無損升級路線 / 6-Tier Single-Core Upgrade Progression
![6-Tier Core Progression](docs/images/01_CoreProgression.png)

### D0 兩階段原子帳本與全物流架構 / D0 Atomic Ledger & Full Logistics Architecture
![System Architecture](docs/images/02_SystemArchitecture.png)

### 全套現役失能機關風格貼圖與 v1.9 新系統示意圖 / Active DMS Asset Catalogue & v1.9 Showcases
![All Active DMS-Styled Textures](docs/images/03_TextureGallery.png)
![Auto-Fabrication Pipeline](docs/images/04_AutoCrafting_Pipeline.png)
![Cryo Thermal & Icebox Paste](docs/images/05_Thermal_And_IceboxPaste.png)
![v1.8-v1.9 New Assets & QoL](docs/images/06_v190_NewAssets_Gallery.png)

---

<a id="繁體中文完整指南"></a>
# 🇹🇼 繁體中文完整指南

**《儲能機關》（The Storage Mechanism）** 是一款為 **RimWorld 1.7** 打造的**失能機關（Dead Man's Switch / DMS）風格**虛空儲存、戰備物流、自律維生晶片與機兵整備模組。底層採用 **D0 兩階段原子帳本**（零丟物、零複製），所有 DLC 與選配模組功能均具備**自動隔離封存機制**（未啟用即完全封存，零紅字零干擾），內建繁體中文、簡體中文、英文與俄語四語。

## 一、六階單核心原地無損升級（`512 → ∞`）
- 單核心 **六階原地不斷電保物升級** 與 **一鍵從虛空池拉料**（已研究高階核心亦支援分基地直建），運作中自帶極寒機房降溫（`-4°C` 至 `-35°C`，可開關）：

| 階段 | 核心名稱 | 容量（槽位） | 耗電 / HP | 特色解鎖 |
|---|---|---:|---:|---|
| **Stage I** | 初代分揀中樞 `SM_ProtoCore` | **512** | 150W / 600 | 無線虛空存取（內建基礎取物終端）、食物永久保鮮、制式吞吐漏斗 |
| **Stage II** | 陣列主控機關 `SM_ArrayCore` | **2,500** | 350W / 1,200 | 立式／嵌牆／10W 地坪遠端終端、漏斗範圍吸收、EMP 遮蔽塗層、機兵改裝架*、誘餌偽核、黑市電台 |
| **Stage III** | 高密相位矩陣 `SM_PhaseMatrix` | **12,000** | 750W / 2,200 | EMP 免疫、太陽閃焰 8h 超級電容、陣地供彈樁、反重力船組件*、維生／營養晶片、空投裝填器 |
| **Stage IV** | 奇點折疊核心倉 `SM_Singularity` | **60,000** | 1,400W / 3,600 | 跨地圖並網樞紐、免電定時補給箱、工匠／醫官直連晶片 |
| **Stage V** | 視界坍縮核心 `SM_HorizonCore` | **250,000** | 2,500W / 6,000 | 完全免疫虛空過載事件與 EMP |
| **Stage VI** | 永恆虛空核心 `SM_EternityCore` | **∞（無限）** | 4,000W / 10,000 | 真正無限容量、10,000HP 堡壘級無損裝甲、零滿槽警示 |

> `*` 標註項目具自動封存隔離：未啟用對應 DLC／模組時自動隱藏，不產生任何錯誤或無效建築。

## 二、完整支援系統清單
- **D0 兩階段原子帳本與資料安全**：`Prepare → Commit / Rollback`，全程保留原始 `Thing` 引用（皮質棧、基因包、改裝裝備絕不降級）；建築被毀自動轉入**局部安全冷凍層**並支援一鍵解凍；讀檔自動執行四級幽靈自癒；內建 500 筆唯讀稽核日誌與開發者診斷面板。
- **全自動殖民地取料與全新庫存介面**：透過立式／嵌牆／10W 地坪錨點終端，自動支援建造選材、工作台製作、醫療救治、手術、進食、自動換衣、設備補燃料、修理故障機器拿零件、餵病患／嬰兒（需 Biotech）、免信標軌道與地面交易；庫存介面內建交易式 `<< / - / 數字框 / + / >>` 步進器、跨分類批量購物車（含「取出時禁止」）、來源 Mod 與品質門檻快篩膠囊列，以及一屏瀏覽 40+ 種物品的「清單 ⇄ 圖示網格」切換（按 `V` 開庫存，與電源鍵共用時按 `Shift+V`）。
- **智慧漏斗與即時自動套用儲存規則**：支援接觸／1–5 格範圍吸收、品質／耐久／死人衣／生物編碼（含機兵重武白名單）過濾、地面保留 N 個、拒收診斷；全圖入庫篩選比照原版即時自動套用並同步所有吞吐漏斗（支援一鍵「載入預設 / 存為預設」，開新檔預設「全允許，僅排除 10 項特殊篩選：腐爛／屍體／死人衣／生物編碼武器等」，原版生肉與第三方模組物品自動收錄不漏收）。
- **反重力船（Odyssey，未啟用自動封存）與戰備防禦**：船體 `Substructure` 專屬氣密儲能艙壁（900HP／384槽）、可旋轉存取一體艦載配給口（專屬防覆蓋站立格，手遞入庫不落地）與迫降黑匣子救生艙（起降全程守恆）；陣地供彈樁（砲塔／迫擊砲秒補彈）；28 格海盜誘餌偽核；戰備三態總閘門、EMP 遮蔽塗層、太陽閃焰 8h 超級電容與零銷毀虛空過載保護。
- **三大自律晶片與機兵改裝架**：自律維生晶片（成癮／基因依賴／預防／戰鬥急救）、營養晶片（昏迷／臥床／太空直輸）、工匠／醫官直連晶片與分群方針面板；`SM_MechModBay` 單幀原子機兵與外骨骼改裝架（無 Biotech / DMS / Exosuit 時自動封存）。
- **後期遙測、跨圖物流、黑市與換膚**：每日／每季折線缺料預測、跨地圖並網與免電定時補給箱、100% 真實重量校驗空投艙／穿梭機秒填與旅隊瞬發、加密黑市電台（每 3–7 天隨機開啟 24 小時並於左上角提示，結束後冷卻 3–7 天，含追查熱度機制）、8 項里程碑成就、8 套建築換膚、自訂 RGB 呼吸燈、分批安全退庫工具與可選財富隱匿。
- **開發者 API、一行 XML 端點與免授權適配指南**：凍結穩定版 `StorageMechanismAPI` v1.0.0；外部模組僅需一行 `<li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />` 即可接入虛空池（附 [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/) 與 [`docs/MOD_COMPAT_GUIDE.md`](docs/MOD_COMPAT_GUIDE.md)）。

## 三、相容模組清單（零硬依賴・未啟用自動封存）
- **唯一必需前置**：[Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **原生軟相容**：全官方 DLC（Odyssey、Anomaly、Biotech 含基因組裝台與異種基因植入、Royalty、Ideology）、Dead Man's Switch（含 Synthriada 基因塔與背包、AssemblyMaster、Legion AXF12）／Fortified／Exosuit Framework、Vanilla Expanded（VVE / VFE / PipeSystem / VQE Generator）、CeleTech、Pick Up And Haul、Dubs Bad Hygiene / Paint Shop、Naname Floors、Alpha Genes、Mines 2.0、Rimefeller、VoidVault（一鍵遷移）、Common Sense、Replace Stuff、TradeHelper、Reel's Turret Pipeline、Combat Extended（獨立隔離）。

---
---

<a id="english-complete-guide"></a>
# 🇺🇸 English Complete Guide

**The Storage Mechanism** is a **Dead Man's Switch (DMS) styled** void storage, tactical logistics, autonomic chip, and mech modification mod for **RimWorld 1.7**. Built on a **D0 two-phase atomic ledger** (zero-loss, zero-duplication) with **automatic DLC & optional-mod sealing** (inactive DLC/mod features are cleanly sealed with zero errors), localized in English, Traditional Chinese, Simplified Chinese, and Russian.

## 1. 6-Tier Single-Core In-Place Progression (`512 → ∞`)
- Single-core **in-place zero-downtime upgrades** with **1-click pool material pull** (researched high-tier cores can also be built directly at outposts), plus toggleable cryogenic room cooling (`-4°C` to `-35°C`):

| Stage | Core Name | Capacity | Power / HP | Key Unlocks |
|---|---|---:|---:|---|
| **Stage I** | Prototype Sorting Core (`SM_ProtoCore`) | **512** | 150W / 600 | Wireless void pool (built-in touch terminal), permanent freshness, Standard Intake Hopper |
| **Stage II** | Array Master Core (`SM_ArrayCore`) | **2,500** | 350W / 1,200 | Remote Standing/Wall/Floor terminals, ranged hopper, EM shield coating, Mech Mod Bay*, Decoy Core, Black Market |
| **Stage III** | High-Density Phase Matrix (`SM_PhaseMatrix`) | **12,000** | 750W / 2,200 | EMP immunity, 8h solar-flare supercapacitor, Ammo Pylon, Gravship bulkheads*, Life/Nutrition chips, Pod Loader |
| **Stage IV** | Singularity Fold Core (`SM_Singularity`) | **60,000** | 1,400W / 3,600 | Cross-Map Void Grid hub, power-free Supply Crates, Direct-Link chip |
| **Stage V** | Horizon Collapse Core (`SM_HorizonCore`) | **250,000** | 2,500W / 6,000 | Full immunity to Void Overload incidents & EMP |
| **Stage VI** | Eternal Void Core (`SM_EternityCore`) | **∞ (Infinite)** | 4,000W / 10,000 | True infinite capacity, 10,000 HP fortress armor, zero full-pool warnings |

> `*` Auto-sealed when the corresponding DLC or mod is not active.

## 2. Complete Supported Systems
- **D0 Two-Phase Atomic Ledger & Safety**: `Prepare → Commit / Rollback` preserving exact Thing identity (genepacks, cortical stacks, upgraded weapons, quest items never degrade). Destroyed units seal contents into a **Localized Cryo Vault** with 1-click thaw; load-time 4-stage Ghost Self-Healing; 500-entry read-only Audit Log & Dev Diagnostics.
- **Full Colony Auto-Withdrawal & Redesigned Vault UI**: Standing, Wall, and 10W walkable Floor Anchors supply construction & stuff selection, workbench bills, tending, surgery, meals, apparel optimization, refueling, breakdown component repair, patient & baby feeding (Biotech), and zero-beacon orbital/ground trading. Inventory features vanilla Trade-style `<< / - / [num] / + / >>` inline steppers, cross-category Batch Withdrawal Cart (with Forbid-on-Withdraw), persisted Source-Mod & Quality quick filters, and a 40+-item **List ⇄ Icon Grid** toggle (`V` to open, `Shift+V` when sharing key with power toggle).
- **Smart Hopper & Instant Auto-Apply Intake Filter**: Contact or 1–5 tile ranged intake; quality, HP, tainted, biocoded (with mech heavy-weapon whitelist), and Keep-Stock filters; rejection diagnostics; **Map-Wide Intake Filter** applies and syncs to all hoppers immediately like the vanilla Storage tab (with 1-click Save/Load Preset; default preset is **Allow-All minus 10 special exclusions** for rotten items, corpses, tainted apparel, and biocoded weapons, so vanilla meats and modded items are accepted out of the box).
- **Gravship (Odyssey, auto-sealed if absent) & Defense Resilience**: Substructure-only Airtight Storage Bulkheads (900 HP / 384 slots), rotatable all-in-one Shipboard Supply Ports (protected interior standing cell for both auto-withdrawal and zero-clutter hand-off intake), and crash-proof Blackbox Pods (3,000 HP, launch/landing conservation checks); Auto Ammo Pylons; 28-tile Pirate Decoy Core; 3-State Readiness Gate, EMP Shield Coating, 8h Solar-Flare Supercapacitor, and zero-destruction Void Overload protection.
- **3 Autonomic Chips & Mech Mod Bay**: Autonomic Life Chip (addictions, Biotech dependencies, preventive care, combat hemostasis & stimulants), Nutrition Chip (unconscious/bedrest/vacuum feeding), Direct-Link Chip (locked crafting/tending supply), and per-group Policy Panel; `SM_MechModBay` for single-frame atomic mech/exosuit refitting (auto-sealed if Biotech/DMS/Exosuit are absent).
- **Telemetry, Cross-Map Logistics, Black Market & Skins**: Daily/quarterly line charts with depletion forecasting; Stage IV Cross-Map Void Grid & power-free Supply Crates (offline unloaded-map ledger); Tactical Pod Loader (100% real-mass pod/shuttle loading & instant caravan dispatch); Encrypted Black Market Radio (opens randomly every 3–7 days for 24h with a top-left toast, then cools down 3–7 days, with trace heat); 8 milestones, 8 visual skins, custom RGB breathing lights, safe batch-eject tool, and optional wealth concealment.
- **Developer API, One-Line XML Endpoint & Compat Guide**: Frozen `StorageMechanismAPI` v1.0.0 + one-line XML `<li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />` + [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/) + [`docs/MOD_COMPAT_GUIDE.md`](docs/MOD_COMPAT_GUIDE.md).

## 3. Compatibility (Zero Hard Dependencies · Auto-Sealed)
- **Required**: [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **Native Soft-Compatibility**: All DLCs (Odyssey, Anomaly, Biotech incl. Gene Assembler & Xenogerm implantation, Royalty, Ideology), Dead Man's Switch (incl. Synthriada Gene Farm & Backpack, AssemblyMaster, Legion AXF12) / Fortified / Exosuit Framework, Vanilla Expanded (VVE / VFE / PipeSystem / VQE Generator), CeleTech, Pick Up And Haul, Dubs Bad Hygiene / Paint Shop, Naname Floors, Alpha Genes, Mines 2.0, Rimefeller, VoidVault (1-click migration), Common Sense, Replace Stuff, TradeHelper, Reel's Turret Pipeline, and strictly isolated Combat Extended support.

## 4. Build & Publish from Source

```powershell
# Compile & deploy to RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# Automated static, XML, trilingual localization & Harmony verification
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict

# One-shot release pipeline
powershell -ExecutionPolicy Bypass -File publish.ps1 -Version v1.0.2 -Notes "Release v1.0.2"
```

## License
MIT License — Copyright (c) 2026 IceBoxisfridge.

---

### 💬 意見與點子徵集 / Feedback & Ideas
- **繁體中文**：如果有任何想法歡迎在下方留言！模組仍在持續開發中，如果你的點子很棒，我會採納實裝。
- **简体中文**：如果有任何想法欢迎在下方留言！模组仍在持续开发中，如果你的点子很好，我会采用。
- **English**: Got ideas or feedback? Leave a comment below! This mod is still under active development — if your idea is great, I'll adopt it!
- **日本語**：アイデアやご要望があれば下のコメント欄へどうぞ！現在も開発中のため、素晴らしいアイデアは採用します。
- **한국어**：아이디어나 의견이 있으면 아래에 댓글을 남겨주세요! 모드는 계속 개발 중이며, 좋은 아이디어는 채택하겠습니다.
- **Русский**: Есть идеи или предложения? Пишите в комментариях ниже! Мод всё ещё в разработке — лучшие идеи обязательно добавлю.
