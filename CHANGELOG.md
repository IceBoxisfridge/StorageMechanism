# 儲能機關版本紀錄

依版本由新至舊排列。此處包含本機更新包，公開發布狀態另查工坊。1.2 到 1.4 的設計併入 1.5.0，未各自發版。

## v2.1.5 多層常數時間熱路徑效能引擎、編譯 IL 反射委託與 5 項延伸模組相容橋接（2027-01-02）

- **多層 O(1) 熱路徑快取引擎（MapComponent_StoragePool.HotCache／Queries／Terminals／SMOperations）**：
  - **Tier 0 `GetFast`**：改以單槽熱參考與 `map.uniqueID` 字典取代每刻反覆線性掃描全部 `MapComponent`（於 `Game.ClearCaches` 自動清空），實測 46 元件地圖查詢加速 **214×–281×**。
  - **Tier 1 營運鎖定／保底零閉包快照**：以按刻／修訂號同步之 `HashSet` 與快取取代每次 `List.Find`／`Contains` 閉包配置（暫停介面改動觸發 `MarkDirty` 即刻失效、無時鐘測試自動直讀），實測加速 **13×–16×**；同步將 `SMOperations.Get`/`Member` 改為零閉包迴圈並移除 `Tech` LINQ。
  - **Tier 2 單品項可用堆疊彙總快取與桶複用**：`GetUsableDefSummary` 依 `(Revision, ReservationRevision, tick)` 快取 `TotalAvail`／最大可用堆疊，500 堆疊重複查詢實測加速 **208×–275×**；搭配 `AvailableToWithdrawPrechecked` 消除重複檢查、`EnsureIndex` 複用 `List<Thing>` 桶與快取活躍核心統計、`Building_SMStorageUnit` 快取 `SMUnitExtension` 消除線性擴充掃描、`Patch_HopperStoreCellGuard` 無漏斗／艦載口 O(1) 提早退出與 `SMShelfClosestMiss` 關閉按需時 O(1) 短路。
  - **Tier 3 單刻終端路徑與建造預檢快取**：於同刻同修訂快取 `FindNearestTerminal` 與 `GenConstruct.CanGetResources_NewTemp` 結果，避免大型基地數百藍圖重複觸發尋路與全圖掃描。
- **編譯 IL 反射加速層（SMFastReflect）**：改以 `HarmonyLib.MethodInvoker` 與 `AccessTools.FieldRefAccess` 啟動期一次編譯相容橋接的屬性／欄位／方法委託，套用於 `Compat_GtgAndCeleTechTrade`、`Compat_VehicleRefuel`、`Compat_ExtraMods` 與 `SMRefuelPatches.FindAllFuel`（消除熱路徑 `MethodInfo.Invoke`／`FieldInfo.GetValue` 陣列配置）。
- **新增 5 項零硬依賴相容橋接（Compat_ExtraMods 與 Blueprint_Install）**：
  - **原版迷你建築安裝＋MinifyEverything**：建造預檢、派工與 `JobDriver_SMDeliverConstruction` 支援從倉內領取打包建築並經 `Blueprint_Install.TryReplaceWithSolidThing` 完成安裝，阻擋／失敗時保留防回吸租約並安全落地回滾（已通過跨家審碼 P1 修正）。
  - **Universal Blueprints**：預覽與濾鏡視窗（`PrefabPlaceFilterWindow.CountAvailableMaterial`、`DesignatorPlacePrefab.RefreshPreviewMaterialInventory`）計入倉內可用材料。
  - **Vanilla Cooking Expanded**：精準識別含 `CompMealUpgrade.OriginalDef` 的倉內升級餐點，計入原菜色「做到 X 份」工作台統計（依循 `CountValidThing` 與新鮮度條件）。
  - **[A6K] Shared Tools 與 Livestock Automation**：啟用終端按需取料時，分別為缺配額工具架與缺飼料食槽發出精準按需補貨提示。
- **通用自動找物放大器與 5 項原版工作直連（SMUniversalDiscoveryPatches／SMExtraWorkGiverPatches，參考 Magic Storage 與超維儲存 SDS 架構）**：
  - **底層通用發現放大**：補丁 `ItemAvailability.ThingsAvailableAnywhere`（以 Tier 2 O(1) 彙總讓所有先查地圖存量的原版與第三方模組工作自動過關）、`PlayerItemAccessibilityUtility.PossiblyAccessible`（任務／事件／配方可見性）與 `GenClosest.ClosestThing_Global_Reachable`（經 O(1) `ListerThings.listsByDef` 反向驗證映射，讓呼叫全域搜尋的第三方模組也能觸發按需補貨）。
  - **5 項原版設施／運輸／武器工作直連（復用既有 D0 原子 JobDef，零新增存檔欄位）**：釀酒桶裝麥汁（`WorkGiver_FillFermentingBarrel`）、廢料霧化機裝廢料包（`WorkGiver_HaulToAtomizer`）、機械族載體補鋼鐵等原料（`WorkGiver_HaulResourcesToCarrier`，如 Warqueen）、運輸艙／任務穿梭機與深淵傳送門自動補貨（`LoadTransportersJobUtility`／`EnterPortalUtility`，支援多人並行裝載並扣除在途搬運量），以及空手自由殖民者安全拾取倉內武器（`JobGiver_PickUpOpportunisticWeapon`，排除護盾腰帶遠程衝突與單次消耗火箭筒）。
- **機兵整備改裝架重構與自動進架維修強化（SMMechModBayCore／SMMechBayAutoRepair／Dialog_SMMechModSelector）**：
  - 嚴格過濾改裝清單為「可裝備武器＋外骨骼／機兵改裝模組與專用裝甲」，徹底排除普通殖民者衣物、人類仿生器官／義肢與不可裝備的機械子核心等雜物；停靠機兵時預設僅顯示相容品項並於加入佇列前即刻預檢。
  - 修復受傷機械族未能自動進架維修的盲點：直接掃描並修復無 `CompMechRepairable` 的 DMS／Fortified／自訂機兵外傷與缺失部位、允許覆蓋遠端走來的原版機械師預留、改用 `StartJob` 避開 Shift 排隊干擾、防範換裝自訂武器觸發刷武器循環，並補上連續無進展自動離架＋冷卻防卡位（Codex 審碼 P0 修正）。
- **核心庫存介面升級：全 7 階品質分級（最差→傳奇）＋交易清單式多欄取物表（Dialog_SMInventory.TradeTable／Cart／Grid）**：
  - 品質列擴充為完整 8 鍵（`全部｜最差｜較差｜一般｜良好｜優秀｜極佳｜傳奇`）並新增「以上／單階」切換鈕（`Shift` 點擊亦可直切單階，方便一鍵篩出最差／較差裝備處理）。
  - 參考 TradeHelper 與交易清單優化介面：新增可點擊切換升降冪的交易欄位表頭（品項名稱／品質／耐久／單價／庫存）、每列對齊顯示品質／耐久／單價＋步進器滾輪調量＋一鍵「取」秒取鈕、新增「待取清單 (N)」跨分類總覽視圖，以及底部即時待取總重量（kg）與總估值（$）統計。
- 存檔欄位與既有定義不變。新增並註冊第 21 組回歸與基準測試 `TestSM215Perf`（含 4 款本機實裝 Workshop DLL 簽章探測與各層實測加速倍率），全部 21 組測試與 `check.ps1 -Strict`（0 FAIL, 0 WARN）全數通過。

## v2.1.4 統合 v2.1.2 至 v2.1.4 發布：建造選材與 Replace Stuff、通訊台白銀與 GTG／CeleTech、真空核心與多趟原子加油／Vehicle Framework、裝備管理軟橋接、購物車加速與晶片修正（2027-01-02）

- **建造選材識別全倉庫存（原版＋Mod 建築＋Replace Stuff）**：修復所有材料都在倉庫時，原版建造選單與 Replace Stuff 替換材質選單找不到倉內材質的問題（SMBuildMaterialMenu，不污染全域 ListerThings、不預留、去重且維持原版排序）；修正 ResourceCounter 缺鍵漏計與強制建造需求在途扣除。
- **通訊台白銀交易與第三方商船完整打通**：修正軌道／地面交易重複扣除本次預留白銀、部分核發預留未清與 GiveSoldThingToTrader 拋例外孤兒救援（SMOrbitalTradePatch／SMGroundTradePatch），新增 ResolveTrade Priority.Last 避免跳過 VGE1 統計；新增 **GTG Trader Core** 回收商船在 HomeArea／FullMap 掃描模式下的倉內白銀與貨物曝光，以及 **CeleTech 貿易穿梭機** 空投直存（Compat_GtgAndCeleTechTrade）。
- **真空核心取料、跨堆／多趟原子加油與載具加油**：修正核心在 Odyssey 太空／真空或無非真空鄰格時誤阻擋全部終端取料（Building_SMTerminal）；重構 SMRefuelPatches 與 JobDriver_SMDeliverRefuel，支援跨堆彙總與超過單次負重的多趟原子加油、統一強制加油禁用判斷、加入 __runOriginal 守衛尊重 VGE CompBoxRefuel 限制；新增 **Vehicle Framework** 手動／自動加油軟橋接（Compat_VehicleRefuel，沿用 SM_DeliverRefuel）。
- **[DR] Dream's Equip Manager 軟橋接（Compat_EquipManager）**：讓裝備管理視窗完整顯示倉內裝備與服裝，提領全程走 D0 原子預留＋防回吸租約＋失敗全額回滾，與 Magic Storage 互不干擾。
- **批次取物購物車與晶片用藥修正（併自本機 v2.1.2）**：出庫拆堆失敗回滾、大批量取物單次索引與合併刷新資源統計；晶片改於實際服藥後冷卻並避開已排隊藥物；手動領取合成餐不受 85% 自動飽食門檻限制、餐廳終端檢查站位允許區。
- **特別感謝**：感謝玩家 **晕3D的屑喵喵** 提供 213 模組合集與詳細截圖回報建造選材、手動加油、通訊台白銀與裝備管理問題。
- 存檔欄位與既有定義不變。無頭回歸擴充至 20 組（含 TestSM212*、TestSM213Menu 與 TestSM214Compat）全數通過；實機存檔驗證清單見 _dev/NEXT.md。
## v2.1.1 全新交易式行內微調與購物車批次取物、來源 Mod 與品質快篩、清單/網格檢視切換、預設入庫改為全允許減 10 項排除，並修復多模型體檢之 2 項 D0 例外安全與 13 項邊界缺陷（2026-12-31）

- **庫存取物介面大升級（`Dialog_SMInventory`／`.Cart.cs`／`.Grid.cs`）**：
  - **行內數量步進器取代原單一取出鍵**：清單每列改採原版交易／遠征風格 **`<<` / `-` / `[數字框]` / `+` / `>>`**（`±1`／`Shift ±10`／`Ctrl ±100`、`<<`／`>>` 按組步進或 `Shift` 歸零／全選，數字框支援直接鍵盤輸入），不再保留舊的單一「取出」按鈕以免混淆。
  - **跨分類批量購物車底欄**：支援邊切換分類與搜尋邊累計待取品項，一鍵「全部取出」原子出庫，附「全選目前清單」（`Shift` 每種 1 組）、「清空」與自動記憶的「取出時禁止 (Forbid)」核取方塊（防止搬運小人立刻搬回漏斗）。
  - **快篩膠囊列（不佔空間、重開記憶上次狀態）**：新增「來源 Mod」動態篩選下拉（原版／DLC／DMS／Alpha Genes 等）、「品質門檻」五段膠囊（全部／良+／優+／極+／傳奇），以及一鍵「清單 ⇄ 圖示網格」切換。
  - **圖示網格模式（一屏瀏覽 40+ 種物品）**：品質色框＋數量角標＋購物車青色角標＋耐久條；左鍵快取 1 組、右鍵快取 1 件、Shift+左/右鍵增減購物車、Ctrl+左鍵僅檢視、Alt+右鍵開選單。
- **預設入庫篩選改為「全允許，僅排除 10 項特殊篩選」（`SMDefaultIntakePreset`）**：新檔預設入庫規則優先載入玩家自訂預設，否則預設全允許並僅排除 10 項特殊篩選（腐爛、各類屍體、死人衣、生物編碼武器），根治原版生肉與第三方模組物品預設被吞吐漏斗拒收之問題。
- **多模型全面體檢 P0／P1／P2 缺陷修復**：
  - **P0-1／P0-2（D0 原子帳本例外安全）**：`SMLedgerEngine.CommitDeposit` 追蹤每次局部合併與落槽，任一步驟拋出例外時自動逆序回滾；`SMThingLedgerItemOps.SplitOff` 若 `PostSplitOff` 拋出例外則還原原堆 `stackCount`，杜絕異常下複製或憑空增減。
  - **P1 系統與邊界修復（13 項）**：降級／禁用／迷霧之供應架不再阻塞終端按需取料（`SMSupplyShelf`／`SMTerminalDemand`）；軌道交易部分失敗改按實際交付量扣減 `remaining`（`SMOrbitalTradePatch`）；幽靈自癒僅在外部容器確實以引用持有該物件時才去重，否則修復 `holdingOwner`（`SMGhostSelfHealer`）；地面交易找零落地的每個實際堆疊皆獲防回吸租約與商隊禁用標記（`SMGroundTradePatch`）；反重力艦載口卸貨前重驗緊急靜默（`JobDriver_SMGravPortDeposit`）；DMS AXF12 改用可達地面候選檢查（`SMDemandCompatHooks`）；餵血袋非強制遵守 `NormalMaxDanger`（`SMCoreFacilitiesAndCarePatches`）；外骨骼自動維修掃描全部模組取最低耐久比（`SMMechBayAutoRepair`）；`TryWithdrawToContainer` 拒收儲能單元真實 `InnerContainer` 與內部暫存容器（`MapComponent_StoragePool`）；工作台保留額上限改採跨堆重新分配避免誤判無料（`SMDoBillPatches`）；`TryDumpSnapshot` 與庫存顯示補齊 `IsStackUsable` 檢查；跨圖補給箱有缺口卻 0 交付時改為 6 小時重試而非燒掉整段冷卻（`Building_SMSupplyCrate`）。
  - **P2 與文件勘誤**：多圖任務可見性提早結束、反重力船快照納入 `CraftTerminalIds`、手術菜單分品項游標與實際需求數量預留、黑市視窗切圖自動關閉並標示地圖名稱、營養膏政策遷移改以內建政策 ID＋名稱雙重驗證、修正 `docs/MOD_COMPAT_GUIDE.md` 方案 A XML 欄位與四語系營養晶片「單槽隨機 1/12 盲盒 Buff」描述。
- **核心升階材料就近取料修正（`SMUpgradeCore`／`SMUpgradeJobs`）**：感謝俄語玩家 **Яндекс.Мразь** 回報；預檢與派工共用規劃，逐項比較小人到虛空終端與地面材料堆的距離（同距優先地面），避免終端就在旁邊時仍長途橫越地圖撿地面鋼材，且池可用時限距查詢不誤觸額外按需補貨；同步補齊同圖／迷霧檢查、強制右鍵 `playerForced` 一致性與升階回滾失敗上報。
- **晶片雙向協調、過量防護、DMS 付款回歸與終端站位允許區修復（`SMChipWorkCoordinator`／`MapComponent_StoragePool.Terminals`／`Compat_DMSSynthriada`）**：
  - 新增晶片與日常工作協調層：自律晶片例行選藥避開進行中／排隊中同藥攝取，`SM_TakeDrugFromPool` 領藥同步冷卻與 Joy 需求／過量重驗（保留致命基因依賴優先放行），並修正過量預測誤讀 `"ChemicalOverdose"` → `HediffDefOf.DrugOverdose`。
  - 營養晶片例行微輸避開進行中進食／餵食工作，終端取餐、營養生產機出餐與獄卒送一般餐前重驗飢餓值（保留緊急救援與血包獨立判定）；一般成癮於無藥物政策時改為 fail-closed。
  - `Compat_DMSSynthriada` 基因付款改用獨立暫存 `IThingHolder` 搭配失敗回滾與持久化救援，解決遭新版 D0 容器驗證拒絕之相容回歸；`MapComponent_StoragePool.Terminals` 補齊固定站位終端（`SM_Terminal`／`SM_GravPort`／`SM_FloorAnchor`）的 `AccessCell` 允許區檢查；`SMDoBillPatches` 對齊 Fortified 自動工作台直連判定。

## v2.1.0 原版 1.7 核心層無痛適配完全體：補齊隨身藥物攜帶配額、個人庫存配額、出門自帶乾糧與異種基因植入選擇窗，並附第三方模組免授權無痛適配開發指南（2026-12-31）

- **個人背包配額與出門自帶乾糧直連（`SMCoreInventoryAndXenogermPatches`）**：復用既有 `SM_TakeAnimalFoodFromPool`（零新增 `JobDef`、零存檔欄位變動），並在領取當下重驗負重、政策與即時缺口：
  - `JobGiver_MoveDrugsToInventory`：殖民者在藥物策略中設定「隨身攜帶 N 份」時，直接由最近終端領進背包（涵蓋原版與所有模組藥物）；
  - `JobGiver_TakeForInventoryStock`：完整支援殖民者隨身庫存配額（醫藥、血袋、模組庫存品項），沿用原版節流並對多品項配額採短冷卻補齊；
  - `JobGiver_PackFood`：嚴守原版 0.4／0.8 營養門檻、全圖人均 1.5 食物儲備、飲食政策、負面心情過濾與負重上限，自動由終端領取隨身乾糧。
- **Biotech 異種基因植入全閉環（`Recipe_ImplantXenogerm`／`Dialog_SelectXenogerm`／`SMDoBillPatches`）**：成品 `Xenogerm` 存於虛空核心時，健康「手術」分頁與異種基因選擇窗皆可感應，排單後自動交由既有 `SM_FetchDoBillIngredients`／直連晶片取出並完成植入（開工前重驗鎖定與通電狀態）。
- **允許區與後端儲能單位解耦（`MapComponent_StoragePool.IsStackUsable`／`SMSupplyShelf.FillShelfSlot`）**：修正 RimWorld 1.7 `ForbidUtility.IsForbidden(Thing, Pawn)` 會檢查未生成堆疊所屬儲能核心座標允許區，導致活動區僅涵蓋供應架或終端的小人無法透過網路領料之深層缺陷；並將 `FillShelfSlot` 的 `SelectRequest` 去重快取於單次 `(def, cell)`。
- **失能機關－合成三聯體（DMS Synthriada）基因塔與背包適配（`Compat_DMSSynthriada`）**：針對直接掃描 `ListerThings` 並現場銷毀耗材（中性胺／矽基化合物／魔鬼素）的生物計算陣列塔（`DMS_GeneFarm`，涵蓋基因掠奪／剝離／複製／誘變／重構），新增零硬依賴 D0 兩階段原子扣款與 UI 預覽合併顯示；並為 `CompTickBackpack.FindFuel` 補齊矽基化合物按需補貨。
- **黑市 3–7 天隨機開啟週期與開啟提示（`SMBlackMarketCore`／`SMBlackMarketState`／`SMBlackMarketService`／`Dialog_SMBlackMarket`）**：取消原夜間限定，改為每 3–7 天隨機自動開啟 24 小時，結束後再進入 3–7 天隨機冷卻；每次開啟時於螢幕左上角彈出綠色提示訊息（含本次貨單數與開放時長），並顯示剩餘冷卻天數／小時數。
- **儲存規則比照原版即時自動套用（`Dialog_SMStorageFilter`）**：移除「套用篩選／取消」按鈕，改為與原版儲存分頁相同——點開儲存規則後，凡勾選物品、調整耐久／品質滑桿、套用一鍵預設或變更漏斗優先度皆即時自動套用並同步全圖所有吞吐漏斗。
- **第三方模組免授權適配文件與全 16 座第三方橋接實機驗收**：新增 `docs/MOD_COMPAT_GUIDE.md`，並於離線 RimWorld 1.7.5041 實機驗收 VEF、Fortified、Dubs Paint Shop、VQE Generator（含原子加油）、DMS AssemblyMaster、DMS Legion AXF12、DMS Synthriada（基因塔／背包）、Dubs Bad Hygiene、Naname Floors、Alpha Genes 及 Pick Up And Haul＋Common Sense 共存。

## v2.0.9 全面擴充《環世界》1.7 原版核心層無痛適配：覆蓋迫擊炮與人工炮塔、全域醫療找藥、造型站染色、油漆原語、通用互動物件備料、任務可見性、超凡基因膠囊、臥床囚犯／血袋照護與化學依賴／成癮／娛樂飲食（2026-12-31）

- **按需引擎空間半徑與多目標隔離（`SMShelfDemand`／`SMTerminalDemand`）**：`NoteFixedDemand` 支援選填 `(root, radius)` 半徑限制與按 `targetId` 獨立合併／解除，使多座炮塔或具固定搜尋半徑的核心查詢僅於有效半徑內計數、補貨及判定在途搬運（同步覆蓋 Pick Up And Haul）。
- **原版核心層無痛按需掛鉤（`SMVanillaCoreDemandHooks`）**：凡復用以下原版核心 API 的第三方模組皆可免授權自動適配：
  - `PaintUtility.FindNearbyDyes`（原版與所有呼叫此原語的塗裝模組）；
  - `JobDriver_ManTurret.FindAmmoForTurret`／`FindFuelForTurret`（精準遵守 40 格半徑、`allowedShellsSettings` 與 `fuelFilter`，一次涵蓋原版迫擊炮、Fortified 與各類 `Building_TurretGun` 炮塔模組）；
  - `HealthAIUtility.FindBestMedicine`（涵蓋《異邪》收容平台治療 `WorkGiver_TendEntity`、治療中途續藥 `FindMoreMedicineToil`、徵召醫療與第三方醫療模組，並在標準 `WorkGiver_Tend` 執行期間抑制重複落地）；
  - `JobGiver_DyeHair` 與 `JobGiver_OptimizeApparel.TryCreateRecolorJob`（《文化》造型站染髮與染衣，略過 `dryRun` 預覽）。
- **任務可見性與通用互動物件點擊備料（`SMVanillaCoreInteractionAndAccess`）**：補齊 `PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas` 雙重載（不重複計入 `ResourceCounter` 且排除迷霧物資）；新增 `InteractionUtility.OrderInteraction` 雙重載點擊原子備料與完整逆序回存機制，凡使用原版 `OrderInteraction` 的原版與第三方 `CompInteractable` 皆可一點即通。
- **原版日常與 DLC 核心直連補齊（`SMCoreFacilitiesAndCarePatches`／`SMCoreDrugAndJoyPatches`）**：復用既有 `JobDef`（零存檔欄位變動）補齊 `Dialog_CreateXenogerm.ColonyHasEnoughArchites` 與 `WorkGiver_CreateXenogerm` 超凡膠囊直連、`WorkGiver_Warden_Feed`（含 `JobInfo`）、`WorkGiver_Warden_DeliverHemogen`／`Workgiver_AdministerHemogen`（提領與交接重驗強制旗標與囚犯安全），以及 `JobGiver_SatifyChemicalDependency`、`JobGiver_SatisfyChemicalNeed` 與 `JoyGiver_Ingest`／`JoyGiver_TakeDrug`（嚴守政策、耐受度、禁酒特性與提領重驗）。

## v2.0.8 擴充終端與按需架取料範圍：支援裝填彈藥、原版與模組塗裝、VEF 加工／副燃料、Fortified／DMS 與肥料等直掃清單工作，並修正被禁用或超出半徑的地面材料誤阻擋出庫（2026-12-31）

- **原版共享直掃／掃區入口支援**：新增 `ReloadableUtility.FindEnoughAmmo`（涵蓋原版 `JobGiver_Reload` 煙霧／跳躍／泡沫背包與 Exosuit 維修架裝彈）及原版 `WorkGiver_PaintBuilding`／`WorkGiver_PaintFloor`（僅在因缺 `Dye` 失敗時補貨）的按需提示，支援 `minCount` 門檻避免庫存不足時白白落地。
- **第三方模組零硬依賴軟反射橋接（`SMDemandCompatHooks`）**：針對實測掃描 305 模組中直接讀取 `ListerThings`、使用多品項 `ThingFilter.BestThingRequest`（`ThingRequestGroup`）或 `ClosestThing_Global_Reachable` 的工作新增只讀需求提示（不改回傳值、不對未生成物品跑第三方驗證器、統一走 D0 帳本與防回吸租約）：
  - VEF `PipeSystem.WorkGiver_BringToProcessor.FindCategoryIngredient`（尊重 `disallowMixing`、`disallowedThingDefs`、`onlySmeltable`）與 `VEF.Buildings.WorkGiver_RefuelSecondary`；
  - VQE Generator `WorkGiver_RefuelWithOverdrive`（含 `atomicFueling` 總量門檻）；
  - Fortified `PaintWork.TryFindDye`（`singleStack` 單堆足額交付）與 `WorkGiver_DeliverPileBeamMaterials`；
  - DMS AssemblyMaster `AirAmmoPoolUtility`、DMS Legion `WorkGiver_FillAXF12Ammo`、Dubs Bad Hygiene `WorkGiver_PlaceFertilizer`（先檢有可施肥格才補貨）、Dubs Paint Shop／Naname Floors 塗裝，以及 Alpha Genes `JobGiver_GetMetalicResource`。
- **終端與按需架邊界修正**：修正一般搜尋因地圖上存在被禁用、迷霧、允許區外、超出半徑或他人預留（且非本模組剛出庫租約）的同類材料而誤阻擋終端補貨；修正多小人同品項固定請求阻塞、無庫存請求佔滿 32 槽淘汰、最後一座按需架失效或存檔清除時殘留舊請求，以及目標建築拆除／禁用前重驗。未更動存檔欄位。

## v2.0.7 在虛空核心開啟終端按需取料，小人搜尋指定材料時可由終端補貨，免設供應架（2026-12-31）

- 核心新增全圖「終端按需取料」開關，預設關閉。開啟後，原版指定材料搜尋或區域優先搜尋失敗時，若地圖上沒有該材料，終端可送出最多一堆。固定用量則重查並補足缺額。
- 已指定供應架的材料由貨架處理。其他材料會在安全可達的終端旁落地，稍後再搜尋即可搬取。預覽也可能觸發出庫。食物、白銀、裝備、異邪碎片和特殊個體沿用既有流程。
- 支援使用上述搜尋的第三方工作。只列舉地圖物品或使用自訂清單的工作，仍可搭配常備架。僅儲存地圖開關，讀檔後工作會重新提出需求。

## v2.0.6 按需架會等 Pick Up And Haul 搬來材料再補足缺額，減少重複補貨（2026-12-30）

- 原版固定用量搜尋只找到部分材料時，按需架會檢查 Pick Up And Haul 的搬運預留、已登記的背包貨物與卸貨目的地。確認仍在途時，等到下一輪再重查缺口。
- 個人背包中的一般物品不視為補貨，常備模式維持原行為。不需要安裝 Pick Up And Haul，未變更存檔欄位。

## v2.0.5 新增完整俄語本地化翻譯，涵蓋主介面、建築、科技、晶片、營養合成與各 DLC 選配定義（2026-12-30）

- 新增完整俄語（`Russian`）本地化檔案共 26 份：含 `Languages/Russian/Keyed/SM_Keys.xml`（全部 1,069 行介面、指令、教學與提示文字）、核心 17 份 `DefInjected`（建築、科技、晶片、食譜、事件、工作、按鍵等），以及 `Optional/` 下 8 份條件翻譯檔（`Anomaly`、`Biotech`、`Mech`、`Odyssey`）。
- 同步擴充 `check.ps1` 與 `SM.ps1` 支援四語（繁中／簡中／英／俄）鍵值、佔位符、條件閘門與更新彈窗摘要檢查。不更動任何遊戲邏輯與存檔格式。
- **更新特別感謝**：感謝 Steam 工坊玩家 **Яндекс.Мразь** 留言提出俄語本地化需求。

## v2.0.4 修正多名小人與不同允許區共用按需供應架時，一名小人等待在途搬運會阻塞其他小人補貨的問題（2026-12-30）

- `SMShelfDemand.SelectRequest` 遇某名小人的固定用量請求已有在途搬運前往其可達按需架時，改為僅延後該筆請求並繼續檢查其餘小人的請求，不再直接中斷整輪選取。等待中的小人自身一般搜尋提示仍會被抑制以避免重複出庫；其他未在途（例如位於不同允許區）的小人仍可正常觸發固定用量或一般搜尋補貨。
- 於單次 `TickSupplyShelves` 週期內記錄已延後請求（入口與 `finally` 均清空，不存檔），避免同座多格空按需架在同一個遊戲刻重複執行 `FindFixedIngredientCount` 與 `WaitForInbound`。不更動既有存檔格式。

## v2.0.3 按需架會等同種材料搬到架上再核對缺額，減少搬運途中重複補貨（2026-12-30）

- 固定用量搜尋未計入正在搬往按需架的材料時，貨架會暫緩出庫。每輪重新確認，搬運取消後按當下缺口補貨。連續 600 遊戲刻未觀察到移動，或總等待達 6000 刻時，恢復依實際可用量判斷。
- 其他工作預留的材料仍視為不可用。一般搜尋、常備補貨及既有存檔格式維持原有行為。

## v2.0.2 修正讀檔後儀式碎片可能被搶走，以及按需架有少量材料時未補足固定用量的問題（2026-12-30）

- 小人前往終端領取祭品時存檔，讀回後會為仍有效的工作恢復預留，避免別人先拿走最後一枚碎片。
- 使用「僅按需補貨」時，原版固定用量搜尋若只找到部分材料，貨架有空位時會嘗試補足缺額。常備模式維持每種一堆。

## v2.0.1 依已啟用的擴充內容載入翻譯，修正缺少祭品、機兵與重力船定義的翻譯警告（2026-12-30）

- 以原版 LoadFolders 依擴充內容及機兵模組載入繁簡英文字。只開《異邪》時，未安裝的機兵、育嬰和重力船相關翻譯不再報找不到定義。
- 新材料要先在核心的入庫篩選器允許，再設定原版貨架的儲存篩選與優先級。保留既有入庫條件，避免更新後意外吸入不想收納的物品。
- 隔離環境使用新地圖測試灌輸死亡回絕，已驗證途中取消、存讀檔和一枚碎片的消耗。自訂合金驗證了按需補貨、拆堆計數和停用行為。

## v2.0.0 異邪儀式和停用互動可取用核心材料，新增可選的虛空供應架（2026-12-29）

- 《異邪》祭品檢查合併地面和可領庫存，主持人缺料時到終端領取。停用黃金立方體須先確認，停用方尖碑只補足地面缺額。原版仍負責消耗。
- 在普通貨架將儲存優先級設為最高，設定允許的材料，再開啟「虛空供應架」。每種資源用完後補一堆，從核心真實扣貨。已出庫物品在停用或斷電時仍留在地圖。
- 「僅按需補貨」會記錄兩種原版指定材料搜尋的缺額，待下次輪到該架時供應。查詢預覽也可能觸發需求。只讀地圖清單的模組請採常備模式。舊存檔預設關閉兩個開關。
- 延續 v1.9.3 的修正。此版僅完成離線驗證，讀檔、儀式、第三方取貨及效能待實測。

## v1.9.3 修正獄卒送飯、營養膏供料、換裝、工作台直存、查緝降熱、撤離與跨圖調度，改善庫存及旅隊操作（2026-12-29）

- 修正獄卒送飯、營養膏供料、換裝、工作台直存、查緝降熱、撤離與跨圖調度，改善庫存及旅隊操作

- 修復餐廳取餐時互動格尋路報錯、獄卒重複拿餐，以及只有熟食時膏機顯示可出餐。換裝檢查恢復每人 120 ticks 冷卻。
- 一般工作台可逐件直存成品，放地上、指定儲存區與庫存拒收仍交原版處理。地面與軌道出售共用出庫流程。
- 規避查緝後實際扣除最多 25 熱度。撤離受阻會重試並讓其他工作繼續。調度預覽依實際容量和供應來源顯示。
- 解鎖同類涵蓋其他分堆。修正旅隊裝載與出發按鈕重疊、退庫不完整提示、快取和落點。沿用既有存檔欄位。

## v1.9.2 連續取物時固定庫存列的位置，數量即時更新，取空後保留灰色空列，可一鍵重新排序（2026-12-29）

- 點取物按鈕後，清單維持原本的列順序和捲動位置，取出或預留時只更新數量。取空的列會變灰，連點不會取到下一項。同一列補貨後可再次取用，新項目加在清單末端。
- 按清單底部「重新排序」清除空列並依目前條件重新排列。搜尋、分類、快速篩選、分堆、置頂及重新開啟庫存也會更新排序。支援側欄、右鍵自訂、Ctrl 單取和 Shift 全取。沿用原有取物交易與存檔格式。

## v1.9.1 Achtung! 進檔彈窗機制與附日期三頁教學、智造散熱再平衡、DMS 自封裝組裝台相容與深度審查修復（2026-12-28）

- **Achtung! 同款觸發機制 ＋ DMS 三頁附日期教學視窗（`SMReleaseNotice.cs`、`Dialog_SMWhatsNew.cs`）**：
  - 觸發時機完全比照 Achtung!（`Brrainz.ModFeatures`）：移除主選單彈窗，改以 Harmony 掛載 `Game.FinalizeInit`（載入存檔／新局完成時排程）＋ `Root.Update`（進入殖民地且介面就緒後彈出並暫停遊戲）。
  - 保留廣受好評的 DMS 三頁卡片式介面（更新重點／快速教學／操作速查、核心橫幅、建築小圖示與遊戲內一鍵「開啟控制台」），頂部徽章與每條更新均附明確日期（`v1.9.1 | 2026-12-28` 及近期歷程），自動開啟當下即持久化 `lastReleaseSeen` 並附底部「此版本不再自動彈出」／「往後版本一律不再自動彈出」雙開關。
  - `StorageMechanismMod.cs` 新增 `ReleaseDate` 常數並同步強化 `SM.ps1` 升版流程，未來每次升版自動附帶日期。
- **智造散熱與極寒製冷再平衡 ＋ DMS 自封裝組裝台相容（`SMCraftServerLogic.cs`、`SMCryoCooling.cs`、`SMCraftTerminalLogic.cs`、`Building_SMCraftTerminal.Craft.cs`）**：
  - 調降 `SM_CraftServer` 散熱負載（`-45%`）並強化儲能核心極寒製冷（`+2.2×`），同階主伺服器與核心置於同一房間即可自然打平室溫。
  - 在不更動任何第三方模組前提下，透過白名單與 `Fortified.WorkGiver_DoAutonomousBill` 軟相容補丁讓 `SM_CraftTerminal` 直接驅動 DMS 自封裝機兵組裝台（`DMS_AutoConstructorSmall` / `DMS_AutoConstructorLarge`）。
- **營養維生晶片主動微輸、主餐庫存鎖定與飲食政策修復（`Hediff_SMNutritionChip.cs`、`Dialog_SMNutritionPanel.cs`、`Dialog_SMChipPolicy.cs`、`SMNutritionRuntimeHelpers.cs`）**：
  - `Hediff_SMNutritionChip` 新增日常主動供餐（預設飽食度 `≤ 50%`，可於晶片方針面板調整 `20%–85%`），優先取用鎖定主餐並補齊檢視診斷資訊。
  - 「營養合成」頁新增主餐常備份數鎖定（`鎖定: X`）與右上角顯眼「左上角產出提示：開／關」切換鈕，並加入一次性全遊戲飲食政策遷移確保舊檔小人預設允許食用 `SM_IceboxNutrientPaste`。
- **跨模組載人塔／機械體機台相容、餐廳領餐 AI 與自動進架維修改裝架（`SMMechAndTowerPatches.cs`、`SMMechBayAutoRepair.cs`、`SMDoBillPatches.cs`、`SMNutritionSynthesizerPatches.cs`）**：
  - **載人掃描／神經連接塔虛空感應**：補丁 `WorkGiver_HaulToSubcoreScanner`（Biotech／各模組次核心掃描塔）與軟相容 `AlteredCarbon.WorkGiver_HaulToNeuralConnector`（Altered Carbon 2 神經連接塔），可直接從虛空池領取中性胺等固定材料。
  - **機械體製造台與自主工作台相容**：放寬 `SMDoBillPatches` 對 `Building_WorkTableAutonomous`（Biotech／DMS／Synthriada 機械體孕育槽含混料與中性胺配方）之限制，並修正 `Fortified.Building_WorkTableAutonomous` 取料後交接 `FFF_DoAutonomousBill` 的工作流。
  - **餐廳主動領餐優化**：移除 `JobGiver_GetFood` 補丁過嚴的飢餓比例門檻，讓 `Building_SMNutrientSynthesizer` 優先使用虛空池已鎖定主餐並強烈偏好餐廳內設備與終端，使殖民者主動前往餐廳取餐就座。
  - **萬用機兵相容與自動進架維修**：擴充 `SM_MechModBay` 相容所有原版／DMS／Alpha Mechs／`Fortified.HumanlikeMech`／外骨骼駕駛員與外骨骼無人機；新增 `FloatMenuMakerMap.GetOptions` 萬用右鍵進架（徵召中自動解徵）、「召喚機兵進架」與「自動進架維修」開關，受損機兵會自動駛入快速維修並在滿血後自動離架（並為改裝異常補上 3 次熔斷）。
- **深度審查 6 項 P0 ＋ 12 項 P1 修復、程式碼瘦身與全物品文案／封面更新**：
  - 修復肉乾循環、幼童藥物過量縮放、`BestFoodSourceOnMap` 缺 `ref foodDef`、直連工作台成品自動回存時序、`Recipe_BloodTransfusion.GetIngredientCount` 與合成餐落地救援等 6 項 P0 關鍵缺陷。
  - 整併 10 組零散 C# 檔（`163 → 153` 檔）、統一重複商業規則、清除 17 個孤立 Keyed 鍵與歸檔 219 張廢案舊圖（保留全部 D0 安全冗餘）。
  - 全面重寫三語 27 件物品／建築與 3 款晶片描述文案（零開發術語），並換上 100% 非 AI 的 DMS 工業藍圖高解析封面（`About/Preview.png`、`assets/cover_hd.jpg`）。

## v1.9.0 新增階段 III 自動製作終端，放置於工作台座椅格即可自動掃描庫存與帳單並完成加工回存（2026-12-27）

- **階段 III 自動製作終端（`SM_CraftTerminal`、`SMCraftTerminalLogic.cs`、`Building_SMCraftTerminal.cs`、`Building_SMCraftTerminal.Craft.cs`）**：
  - 放置於任意工作台前交互格（原座椅位置，支援藍圖階段預排與青色連線預覽），自動朝向並綁定工作台；通電開啟時自動掃描本圖虛空庫存與工作台待辦帳單，經 D0 原子扣料加工並將成品回存虛空池（尊重「放地上」帳單與白銀／鎖定／應急靜默）。
  - 平衡代價：造價 75 塑鋼 + 120 鋼 + 6 工業零件 + 3 高級零件；待機 80W、加工峰值 650W 且持續排熱（`+8/s`）；等效技能 Lv.10～16 與加工效率 75%～120% 隨本地圖核心階段成長，品質硬上限為「極佳（Excellent）」保留人類大師價值。
  - `Patch_DoBillSkipAutoCraftedBench`（掛載 `WorkGiver_DoBill.JobOnThing`）在終端運作時自動讓殖民者避讓不搶台（右鍵強制指令或關閉終端開關即可手動接管）；全路徑強化例外回滾與 `tempOut` 成品受託救援，確保 D0 零遺失零複製。
- **專屬貼圖與驗證**：於 `GenerateTextures.ps1` 新增四向雙機械臂＋青色虛空環貼圖（`SM_CraftTerminal_*.png` 與 UI 圖示）及 GPT 繪製的 2×2 智造主伺服器貼圖（`SM_CraftServer.png`）；新增 `TestSM190` 並擴充至 13 組無頭回歸測試。
- **階段 III～VI 智造演算主伺服器（`SM_CraftServer`、`SMCraftServerLogic.cs`、`Building_SMCraftServer.cs`）**：
  - 2×2 四格太空算力主機，支援**自訂伺服器名稱**與自虛空池 D0 原子扣料原地升階（Lv.1 → Lv.4）；同圖多台取最高級為主控節點，選中時以青色連線顯示全圖連接中的自動製作終端。
  - 為全圖自動製作終端提供速度（`+20%`～`+110%`）與技能（`+2`～`+8`）增益，並突破品質上限：Lv.1 解鎖「大師（4%）」，Lv.2～Lv.4 逐步解鎖「傳說（1.5% / 4.5% / 10%）」。
  - 功耗（基礎 600W～3600W + 並發終端算力負載）與排熱（>4 台並發觸發 `1.25×` 集群廢熱）隨製作終端數量攀升，室溫 `>45°C` 熱節流降頻、`≥75°C` 過熱停機保護（降至 `≤60°C` 恢復），與極寒核心機房自然聯動。
- **icebox 特製營養膏與 12 種盲盒 Buff（`SM_IceboxNutrientPaste`、`SM_IceboxBuff_*`、`IngestionOutcomeDoer_SMIceboxRandomBuff`）**：
  - 凡鄰近運作中儲能核心／終端／漏斗的原版營養膏合成機，或全新 1×1「營養物質生產機」，均可產出專屬「**icebox特製營養膏**」（精緻餐點等級 `MealFine`，保質期 2 天）。
  - 食用後獲得「**吃了icebox特製營養膏（+6 心情，持續 1 天）**」（與精緻／奢華／原版營養膏記憶雙向互斥），並隨機抽出 **12 種冰盒盲盒臨時生理增益**之一（精準射擊、極寒超頻、流體工效、零度鎮痛、活性抗體、冷萃直覺、超導思維、冷鏈外科、零下巧匠、冰鎮唇舌、霜刃採掘、虛空恆溫，持續 0.75 天、重吃替換不疊加，支援第三方 Mod 擴充）。
- **階段 II 1×1 營養物質生產機 × 營養晶片硬派綁定 × 獨立核心 UI 分頁 × Mod 擴充接口（`SM_NutrientSynthesizer`、`SMNutritionRecipeDef`、`Dialog_SMNutritionPanel`、`StorageMechanismAPI.Nutrition.cs`）**：
  - 全新 1×1 緊湊型「**營養物質生產機**」（待機 120W／封裝 420W）：直接從虛空池 D0 原子扣生食即時供餐（小人可自動領餐或右鍵強制領吃），並支援後台定量封裝生存食品、壓縮乾糧等軍用口糧與自動維持目標庫存。
  - **營養維生晶片硬派綁定（方案 B）**：`Hediff_SMNutritionChip` 改為必須地圖上存在通電運作中的 `SM_NutrientSynthesizer` 才能觸發灌食，運作時依目前主餐方案與原料過濾器即時按需合成並完整觸發心情與 12 種隨機盲盒 Buff。
  - 統一工作台左側新增獨立 **「營養合成」** 分頁，可一鍵切換快捷方案、指定主餐、勾選虛空池生食過濾（含人肉／蟲肉／植物／肉類／蛋奶與單品黑名單），以及對封存軍糧一鍵 `+10/+25/+50/自訂` 下單或設定維持庫存。
  - 開放雙層第三方 Mod 接口：純 XML 自訂 `StorageMechanism.SMNutritionRecipeDef` 與 C# `StorageMechanismAPI.RegisterNutritionRecipe` / `RegisterIceboxBuff` / `TrySynthesizeFood`，同步於 `StorageMechanism_ExampleAddon` 附上範例。
- **礦洞模組（Mines 2.0）與邊緣石油（Rimefeller）零硬依賴相容橋接（`Compat_MinesAndRimefeller.cs`）**：
  - **Mines 2.0（`cain.mineshaft`）**：`SM_CraftTerminal` 支援貼鄰無固定座椅格之工作台（含 `MinesAutomated.Building_Mine`）並白名單放行 `MinesAutomated.RecipeWorker_Mine`，可直接全自動開採礦洞帳單並把礦產回存虛空池（享智造主伺服器加速）。
  - **邊緣石油（`dubwise.rimefeller`）**：`SM_CraftTerminal` 放於 `ResourceConsole` 座椅格可 24/7 自動值班託管；貼鄰 `OilWell`/`DeepOilWell` 可自動從虛空池補鋼並自動鑽探；貼鄰 `Autoclave` 自動裝填未固化塑鋼／合成纖維並回收成品至虛空池；貼鄰 `ChemfuelSiphon` 自動從虛空池供化燃；且 `Building_SMHopper` 自動吸取 `RefineryLoadingBay` 與 `ChemfuelHopper` 精煉產物（同時讓殖民者自動避讓被終端託管的石油機器）。
- **極致順手 QoL 大升級（顯眼儲存條件卡／智慧多關鍵字搜尋／一鍵拉黑與換裝／一鍵框選回收）**：
  - **儲存條件卡無處不在**：統一工作台庫存頂欄新增青色高亮獨立按鈕 **「儲存條件」**，儲能核心與吞吐漏斗底部皆新增獨立 **「儲存條件」** Gizmo；視窗內新增 **全允許／全禁止／僅原料與物資／禁屍體與汙衣** 四大快捷鍵，以及 **「套用並同步全圖所有漏斗」** 一鍵同步按鈕。
  - **庫存智慧搜尋與快速動作**：搜尋框升級為多詞空白組合搜尋，支援按**品質**、**材質**、**分類**，並新增 `-排除詞`、`耐久<50`/`hp<50`、`已鎖定`/`locked`、`即將腐敗`/`rotting` 進階語法；右側快捷檢視新增 **「禁止此物入庫（拉黑）」** 與 **「讓目前選中小人立即裝備／穿戴」** 一鍵換裝。
  - **一鍵框選清場**：統一工作台頂部 HUD 與儲能核心 Gizmo 均新增青色 **「框選回收」** 快捷鈕，點一下直接切換滑鼠進入虛空框選吸物模式。
- **深度審查穩定性修復包（P0/P1 全清零）**：
  - **防軍糧無限吞生食（P0-1）**：`Building_SMNutrientSynthesizer` 自動維持封存軍糧前先校驗虛空池是否允許入庫且有餘裕，拒收或滿載時自動暫停並顯示明確狀態（手動訂單仍照常運作）。
  - **取消自動製作不回滾重接（P0-2）**：點擊「取消加工並退料」時同步暫停該工作台帳單避免 60 ticks 後立刻重接，且依實際回存虛空池／落地數量精確回報退料去向。
  - **遠征軍糧營養等價與試算（P0-3 & P1-8）**：遠征備貨預設改按實際營養值等比換算並對齊批次（解決生存食品與壓縮乾糧 18 倍營養落差），營養面板新增「遠征試算」快捷換算與庫存可撐人·天估算；切回日常／高士氣方案時自動清除舊軍糧維持目標並提示。
  - **製作終端詳情雙顯（P1-4）**：加工中途遇斷電、缺燃料、帳單暫停或殖民者借台時，檢視欄同時顯示當前進度百分比與具體暫停原因。
  - **精準鎖定與待售防護（P1-5 & P1-7）**：拆分「鎖定此物品／鎖定全部同類／已鎖 X/Y·全解」明確標示，修正部分堆疊鎖定時「僅看鎖定」篩選遺漏；白銀與不可黑市收購物品禁用待售開關並附說明提示。
  - **多地圖背景自動換裝（P1-9）**：移除 `SMDefense.DressOne` 與 `SMKitIssue.Issue` 對 `Find.CurrentMap` 的過度限制，背景分基地／太空船遇襲可正常自動換裝。
  - **消除啟動日誌材質警告**：將 `Building_SMCraftTerminal` 與 `Building_SMNutrientSynthesizer` 進度條靜態 `Material` 移至 `[StaticConstructorOnStartup]` 類別 `SMBarMaterials`。

## v1.8.1 比照 Achtung 風格的主選單登入彈窗，修復 I／U 熱鍵開關並新增青色虛空框選回收圖示（2026-12-27）

- **Achtung! 風格主選單登入彈窗（`SMReleaseNotice.cs`、`Dialog_SMWhatsNew.cs`）**：新增 `Patch_MainMenuReleaseNotice`（掛載 `MainMenuDrawer.MainMenuOnGUI`），更新後進入主標題畫面即會自動彈出「更新與教學」（保留 `GameComponentUpdate` 供 Quickstart 跳過主選單時兜底）；視窗底部新增「此版本不再自動彈出」勾選框，改於 `PostClose()` 依勾選狀態寫入 `lastReleaseSeen`，取消勾選則下次啟動會再次提示。
- **預設熱鍵 `I / U` 雙向穩定開關與多處 UI 修復**：`SMInventoryInput` 改以 `IsBlockingModal` 與同幀防抖取代脆弱的視窗棧頂判定，並於 `Dialog_SMControlHub`／獨立 `Dialog_SMInventory` 內同步處理熱鍵關窗與焦點釋放；`SMHotkeyMigration` 改於主執行緒一次性遷移舊預設 `V / None` 與 `I / Alpha5` 至 `I / U`；修正檢視面板代表堆疊取空變空白與打包安裝按鈕綠色狀態洩漏。
- **專屬青色「虛空框選回收」圖示與框選回饋（`SM_VoidSweep.png`、`Designator_SMVoidSweep.cs`）**：新增四角青色框選角標＋虛空漩渦圖示徹底區分漏斗建築，拖曳時可回收格亮起青色邊框並在吸入時顯示輕閃光回饋；通過全套 12 組無頭測試與 `check.ps1 -Strict`。

## v1.8.0 一鍵統一工作台與直覺庫存改版，新增快捷檢視抽屜、視覺儀表列、底部主欄入口與智能防撞熱鍵 I／U（2026-12-26）

- **一鍵統一工作台（消除雙窗疊羅漢）**：快捷鍵與終端「虛空庫存」按鈕統一開啟單一整合視窗 `Dialog_SMControlHub`（預設直達「虛空庫存」分頁，側欄支援收合並記憶視窗大小與捲動偏好）；頂欄內建彩色容量進度條（`∞` 無限徽章）、可用白銀／保留額膠囊、戰備三態一鍵切換膠囊、自動暫停開關與更新紀錄小鈕，並在軌道查緝掃描或低溫封存有物資時自動顯示高亮處置橫幅。
- **直覺庫存與右側快捷檢視抽屜（`SMInventoryVisuals.cs`、`Dialog_SMInventory.Inspector.cs`）**：
  - 物品列升級品質階梯染色、破損裝備微型耐久度條、`[頂]/[鎖]/[留]/[售]/[裝]` 狀態徽章、不可提取原因直指提示，以及底部常駐捷徑圖例列與快捷篩選（僅看置頂／僅看鎖定／僅看打包建築）。
  - 單擊物品列於右側展開快捷檢視抽屜，直接提供「取 1 個／取 1 組／自訂數量／全部取出」、打包建築高亮綠色「取出並立即安裝」按鈕、一鍵置頂／鎖定，以及就地調整保留額與自動售賣開關。
  - 支援 `Ctrl+F` 聚焦搜尋、按下 Enter 或點擊列／分頁自動釋放輸入框焦點（不阻擋熱鍵關窗），並於模組設定提供自動暫停與開窗自動聚焦開關。
- **智能防撞熱鍵與底部主選單欄入口**：預設快捷鍵更新為 **主鍵 `I` + 副鍵 `U`**（主執行緒自動遷移舊預設 `V / None` 與 `I / Alpha5`，保留玩家自訂鍵位），`SMInventoryInput` 升級為通用 Gizmo 動態避讓與可靠開關防抖（修正非模態視窗／HUD 疊層阻擋熱鍵關窗及同幀重開）；新增可於模組設定開關的底部主欄按鈕 `SM_MainTab`（`MainButtonWorker_SMVault`，本地圖有核心／終端時自動出現，附滿載／低溫／掃描提示點）。
- **內嵌子頁清理與驗證**：清理 `Dialog_SMCommand` 於總覽／戰備／科技分頁的冗餘頂部選物列，站內導航改於同視窗切換不彈新窗；新增 `TestSM180` 並通過全套 12 組無頭回歸測試與 `check.ps1 -Strict`。

## v1.7.0 地面商隊與囚犯牧場藥物全閉環，新增低溫極寒機房、軌道查緝靜默博弈、框選回收、CE供彈與三檔平衡預設（2026-12-26）

- **日常玩法全閉環（地面交易／監獄／牧場／藥物／成品／DLC 設施）**：
  - 新增 `SMGroundTradePatch.cs`：地面商隊、訪客與帝國徵稅官交易全面接入 D0 虛空池（尊重白銀保底、鎖定與應急靜默，購入物資可自動直存）。
  - 新增 `SMDailyWorkPatches.cs` 與 `JobDriver_SMDailyJobs.cs`：支援獄卒給囚犯送飯（`WorkGiver_Warden_DeliverFood`）、馴獸與訓練領飼料（`WorkGiver_InteractAnimal`）、前中期原版藥物策略（`JobGiver_TakeDrugsForDrugPolicy`）。
  - 新增 `SMFacilityAndProductPatches.cs`：工作台成品直接回存虛空池（設定開關或階段 IV 直連晶片自動生效，尊重「放地上」帳單）；V 鍵庫存右鍵打包建築（`MinifiedThing`）可一鍵取出並立刻進入安裝藍圖模式；支援原版營養膏合成機鄰近終端直供、Biotech 生長槽營養與血族血袋取用、Ideology 生物塑形艙營養填料。
- **核心低溫極寒機房（`SMCryoCooling.cs`）**：運作中的儲能核心會吸收室溫維持相控低溫（陸地核心 T1 `-4°C` 至 T6 `-35°C`，艦載配給口 `-6°C`，設定可開關），兼具冷凍庫／散熱機房玩法與世界觀自洽。
- **黑市熱度 ↔ 應急靜默策略聯動（`SMOrbitalScan.cs`）**：新增 `SM_OrbitalScan` 事件，黑市熱度 ≥ 45 時發出 2.5 小時軌道電磁查緝預警，及時切入「應急靜默」即可規避並大降熱度，否則扣繳可用白銀罰金並增溫。
- **戰場與反重力船爽點工具**：建築選單新增「虛空框選回收（`Designator_SMVoidSweep`）」拖曳回收戰場散落物；`SM_GravPort` 新增「起飛前一鍵收艙」與「遠征補給」快捷鈕；研究解鎖後的 T2–T6 高階核心支援於分基地直接建造（同時保留原地無損升階）。
- **生態與設定升級**：正式實裝完全隔離的 `Compat_CombatExtended.cs`（透過 `SMAmmoCompatRegistry` 支援 CE 砲塔彈匣與彈藥庫 D0 自動補彈）；模組設定頂部新增「硬核工業／標準推薦／爽遊極簡」三檔一鍵平衡預設。
- **相容性與驗證**：保留全部既有 `defName` 與存檔鍵，新增設定與掃描欄位舊檔自動安全預設；新增 `TestSM170` 並通過全套 11 組無頭回歸測試與 `check.ps1 -Strict`。

## v1.6.1 修正嵌牆終端貼牆方向與偏移，反重力船艙壁與配給口鎖定船體地基並升級為專屬站立格存取一體（2026-12-26）

- **修正嵌牆配給終端（`SM_WallTerminal`）貼牆顯示**：對調四向基礎貼圖與 `_light` 呼吸燈遮罩（修正原先與 `Placeworker_AttachedToWall` 反轉 180° 的問題），加入 `drawOffsetNorth/South/East/West` 緊貼牆面，並於 `CompSMBreathingLight.PostDraw` 套用 `DrawOffsetForRot` 對齊發光層；同步修正 `_dev/tools/GenerateTextures.ps1`。
- **反重力船艙壁與配給口平衡（方案 A + B）**：`SM_GravWallBase` 改為強制要求船體甲板 `Substructure`、前置研究追加 `BasicGravtech`、造價納入 `GravlitePanel`（重力輕板）；血量調整為 900 HP、`SM_GravWall` 384 槽 / 40W、`SM_GravPort` 256 槽 / 80W；艦載核心不內建 8 小時太陽閃焰超級電容，與陸地 2×2 核心明確分工。
- **艦載配給口（`SM_GravPort`）專屬站立格與存取一體**：改為可旋轉定向＋專屬艙內交互格（`hasInteractionCell`），透過 `PlaceWorker_PreventInteractionSpotOverlap`、`PlaceWorker_SMGravPortInterior` 與 `StoreUtility.IsGoodStoreCell` 防止建築與儲物區覆蓋站立格；新增可切換「艙內自動收納」與 `WorkGiver_SMGravPortDeposit` / `JobDriver_SMDepositToGravPort`，船員與搬運機站於站立格即可直接手遞入庫不落地，並定時清場散落物。
- **相容性與驗證**：新增 `smGravIntakeEnabled` 欄位（舊檔預設 `true`），舊檔既建於陸地之建築不會消失；`TestSM160` 補齊艦載平衡與入庫工作驗證並通過全部 10 組回歸測試。

## v1.6.0 整合機關總控台與精簡按鈕，修復白銀保底交易衝突、漏斗效能與前期終端體驗（2026-12-26）

- **統一機關總控台 & Gizmo 大瘦身**：新增單一側欄視窗 `Dialog_SMControlHub` 整合總覽與遙測、生產與工地、資產與黑市、戰備與維生、跨圖與遠征、外觀與系統六大模組；核心與終端底部按鈕精簡為 2–4 個高頻入口。
- **V 鍵庫存進階升級**：每行新增就地「置頂」與「鎖定／解鎖」按鈕、行內右鍵快捷選單（指定數量取出／鎖定／置頂／跳轉總控台規則），以及按可用量、名稱、品質、市場價值、耐久度排序（置頂項固定置頂，跨存檔記憶）。
- **漏斗進階配置複製貼上**：新增 `SMHopperClipboard`，一鍵複製／貼上漏斗吸收半徑、品質／耐久範圍、地面保留數與本漏斗物資篩選；配置視窗明示「全圖規則 ∩ 本漏斗過濾」。
- **修復白銀保底與部分預留整堆門禁衝突**：軌道交易新增 `Tradeable.CountHeldBy` 與 `Tradeable.ResolveTrade` 精確可用量補丁，工作台新增 `CheckPartialCaps` 校驗，設定白銀保底後剩餘可用額可正常用於軌道交易與工作台製作，絕不觸碰保留金也不會溢扣。
- **大倉庫漏斗效能優化**：`ComputeAcceptableCount` 先走 `O(單位數)` 空槽短路，僅在近滿槽時查 `stacksByDef[def]` 單桶，消除中後期全容器線性掃描卡頓。
- **開荒期與中期體驗補強**：階段 I 初代核心起即內建基礎觸及取物終端能力（解決無終端前無法自動取料的斷層）；電磁遮蔽塗層提前至階段 II 解鎖；終端 `DropCell` 優先避開太空真空格。
- **三大唯讀輔助預覽**：黑市購買按鈕懸停顯示花費與購後可用白銀（標註保底受保護）；戰後缺裝清單列出原裝備狀態與持有人並提供一鍵定位（僅定位不強拆）；跨圖調度新增唯讀「跨圖試算」視窗列出各基地缺口與受限原因。
- **相容性與驗證**：保留全部既有 `defName` 與存檔鍵，新增設定欄位 `smFavoriteDefs`（舊檔預設空清單）。新增 `TestSM160` 並通過全套 10 組無頭回歸測試與 `check.ps1 -Strict`。

## v1.5.1 新版首次進入殖民地顯示更新與教學，新增兩份模組同步檢查（2026-12-26）

- 每版首次進入殖民地，等待其他對話框關閉後暫停遊戲。分頁顯示「更新重點」與「快速教學」，按 X 或 Esc 關閉，庫存左下及模組設定可重看。
- 自動提示可關閉，閱讀狀態跟隨本機模組設定。保留 1.5.0 前的舊存檔作為降版備份。
- Version 同步三語更新文字和歷程。Install.cmd 完成前會比對桌面和遊戲的執行檔案，若有差異會回復本次變更。可用 SM.cmd SyncCheck 重新檢查。

## v1.5.0 指揮中心、錢袋保底、戰備遠征與跨對話維護（2026-12-26）

- V 開庫存，選「指揮中心」。可看每日建議、設備與覆蓋範圍，調整四類自動工作檢查順序，追蹤最近 500 筆流向。選到有電源鍵的設備可用 Shift+V。
- 錢袋直接統計庫內白銀。調整保底前可預覽可用額的變化。保留額按堆分配，扣除已預約份額，個別裝備和整類物品可鎖定。超額待售依底價列單，在有效的夜間黑市逐筆確認。
- 生產目標使用工作台帳單。可開啟工地備料，或選定種類後明確允許低品質或低耐久裝備熔煉。啟用前檢查地面物品，避免熔掉珍品。
- 戰備支援配裝、原裝備追蹤、武器評分、急救送藥與戰後回收。保留玩家工作優先權，待裝備可用才嘗試復原。
- 晶片背包按研究階段開放 5、15、30 格，可設定補貨。商隊攜帶未安裝的直連晶片可充當信標。投射和重構各自耗電並有冷卻，重構回收上限 60%。
- 撤離只移送物資，隊員與起飛需手動處理。暫停可續傳，取消不追回已送物資。
- 新增兩層 AGENTS.md、SM.cmd、主題索引、版本同步、隔離建包及可重建的回歸測試。保留 1.0.4 的兩種中文字型修正。
- 更新前另存舊檔。新增 smOperations150、實物背包及專用回收帳單，降版請用升級前的存檔。測試範圍和實機待辦見 _dev/NEXT.md。

## v1.1.0 物流中心（2026-12-25）

- 按 V → 物流中心，或從儲能核心開啟。各地圖統計分為昨日與今日出庫、每日淨變化和耗盡預測。
- 階段 IV 戰術補給箱可選擇定時並網、本地常備、戰備專用。點有庫存的品名可按量領取。
- 新增一鍵戰備及可選的敵情偵測。手動模式優先，緊急靜默不會被自動解除。
- 自訂裝備套組，讓指定殖民者透過終端安排裝備、穿戴、領藥工作。
- 新增雙方選擇開啟的跨圖調度。僅運送超出目標的可用庫存，戰備期間停止自動外送。
- 舊存檔採用原本的補給方式。新增 smLogistics110 與 smSupplyMode 欄位。更新前請保留原存檔。
- 在開發目錄執行 build.ps1 -NoDeploy、check.ps1 -Strict 後，使用 _dev/tools/VerifySM105.ps1 執行含 TestSM110 的回歸測試。

## v1.0.5 本機修正版 (2026-12-25)

- 庫存按物品名稱和品質分列，新增逐堆顯示。右鍵可輸入整數，取出時鎖定選取範圍，部分成功會顯示實際件數。
- 快捷鍵和原版電源鍵相同時，選取有開關的設備會保留原版操作。按 Shift 加庫存鍵仍可開啟庫存。
- 依 RimWorld 1.7 的 VacuumUtility 判定各格氣壓，修正加壓艙取料及強制製作的落點選擇。
- 更新低庫存補單、打包成品計數、供電與火勢變更後的庫存刷新，以及無安全落點時的分批回收。
- 軌道交易先完成原版購入通知，再按實際容量入庫，剩餘部分走原版空投。
- 補上兩個主執行緒資產載入標記。無既有存檔欄位、物件識別碼、研究成本或容量調整。
- 先執行 build.ps1 -NoDeploy 和 check.ps1 -Strict，再執行 _dev/tools/VerifySM105.ps1 進行回歸測試。機兵及太空功能的無頭測試採用模擬開關。

## v1.0.4 右鍵強制工作、裝填與雙載修正，補中文缺字 (2026-12-24)
- **Fix Right-Click Force-Build & Force-Work Orders**:
  - Patched RimWorld 1.7's `GenConstruct.CanGetResources_NewTemp` (`SMConstructAndRightClickPatches.cs`) so blueprints and frames whose materials are stored in the Void Pool show right-click "Prioritize building / delivering" options (and allow autonomous construction).
  - Removed the false `WorkTags.Hauling` block in `Patch_ConstructDeliverFromVault` so pure builders can deliver materials from terminals.
  - Added `Toils_Goto.MoveOffTargetBlueprint` and player-forced continuation (`SM_DeliverConstruction` → remaining trips → `JobDefOf.FinishFrame`) so a single right-click force-build delivers from terminals and completes the building.
  - Aligned forced right-click handling (`Danger.Deadly`, `JobFailReason.Clear()`, forbidden menu reporting, and standby refuel parity) across Construction, Workbenches (`DoBill` + `directWorkbenchSupply`), Refueling, Breakdown Repair, Tending, Patient/Baby Feeding, Core Upgrades, and Mech Mod Bay.
- **Duplicate-Load Protection & Version Sync**: Added `Harmony.HasAnyPatches` double-load guard in `Bootstrap` and synced `StorageMechanismMod.Version` with `About.xml`.
- **Full-Codebase Reliability Pass (34 C# files)**:
  - **Pod Loader Double-Decrement Fix**: Removed duplicate transfer-list decrement in `SMPodLoaderEngine` (vanilla container notifications already decrement once), added rollback restoration and mass-cache refresh.
  - **DMS Mech Storage Reflection Fix**: Added the actual `WhiteGiver` namespace type lookup in `SMMechModSoftBridge` with legacy fallback.
  - **Crafting, Direct-Link & JobDriver Hardening**: Enforced `ingredientSearchRadius` & reachability checks, exact per-drop refund accounting (never scoops pre-existing ground items), full queue restore on Direct-Link rollback, dead-driver claim cleanup, lease-expiry overflow protection, and abort reabsorb leases across construction, tending, feeding, refueling, apparel, and upgrades.
  - **Hopper & Preset Hardening**: Preserved per-hopper custom filters during map-wide sync, fixed KeepStock forbidden-item & overflow edge cases, expanded ranged-hopper exclusion for workbenches/terminal drop cells/3rd-party storage, and preserved explicit empty allowlists & Anomaly book filters.
  - **Ledger, Black Market, Caravan, Orbital Trade & UI**: Fixed ghost self-healer ownership detection, caravan rollback ownership checks, black-market refund reentrancy, nested orbital trade suppression, T6 `∞` display in Global Grid & Telemetry dialogs, `build.ps1` `robocopy ERROR 5` + SHA-256 deploy check, and RimWorld 1.7 `Logs\Player.log` detection in `check.ps1`.

## v1.0.3 製作取料防回吸、漏斗同步篩選 (2026-12-23)
- **Fix Crafting Fetch-to-Hopper Loop**: Granted a 60-second anti-reabsorb lease (`GrantReabsorbLease`) to all ingredients dispensed by `JobDriver_SMFetchForBill`, preserved `haulMode`, and coalesced duplicate merged stack entries in `targetQueueB` across both `JobDriver_SMFetchForBill` and `SMDirectLinkChip` so `JobDriver_DoBill` no longer fails pre-toil reservation and bounces ingredients back into hoppers.
- **Fix Intake Hopper ↔ Terminal Sync**: Added `pool.AllowsIntake(item)` enforcement to `SMHopperHaulGuard.AllowsHaulItem`, patched `Building_Storage.Accepts(Thing)` via `Patch_HopperAcceptsGuard`, and automatically synced all map hoppers' `StorageSettings` whenever the Terminal's Map-Wide Intake Filter is applied or a new hopper is built.
- **Repo Cleanup**: Consolidated internal dev tools, specs, logs, and scratch artifacts into `_dev/`.

## v1.0.2 DLC 與選配模組隔離、封面與文件 (2026-12-22)
- **Complete DLC & Optional-Mod Auto-Sealing**: Added centralized `SMFeatureGate` and XML `MayRequire` / `MayRequireAnyOf` guards across Odyssey, Biotech, Royalty, Ideology, Anomaly, DMS/Exosuit, Vehicle Framework/VVE, VFE Factories/PipeSystem, CeleTech, Pick Up And Haul, VoidVault, Reel's Turret Pipeline, and Combat Extended so inactive DLC/mod features are cleanly sealed with zero errors.
- **Cover Art & Documentation**: Added DMS-styled 16:9 `About/Preview.png`, schematic diagrams, scrapped-rack markers in `docs/images/03_TextureGallery.png`, bilingual Steam/GitHub guides, and Harmony Workshop dependency.

## v1.0.1 六階核心、貼圖與補燃料修正 (2026-12-22)
- **DMS Texture Overhaul**: Redesigned all 92 textures (35 building bases, 35 `_light.png` breathing glow masks, 22 UI icons) in Dead Man's Switch industrial-military style, plus Steam Workshop `About/Preview.png`.
- **6-Tier Single-Core Progression (`512 → ∞`)**: Removed cluttered storage racks from the build menu (old saves remain compatible), kept T1 `SM_ProtoCore` as the sole buildable core, and added in-place upgrades up to T5 `SM_HorizonCore` (250,000 slots) and T6 `SM_EternityCore` (∞ infinite capacity).
- **Default Intake Filter Preset & UI Polish**: Added customizable map-wide intake filter (`Dialog_SMStorageFilter`) with one-click Save/Load Preset (`Presets/DefaultIntakeFilter.xml`), plus layout, sorting, search-clear, and infinite-capacity `∞` display improvements across all dialogs.
- **Refuel Standing Bug Fix**: Fixed vanilla `RefuelWorkGiverUtility.RefuelJob` returning an invalid `targetB` when ground fuel is absent, eliminating the 250-tick colonist standing loop.
- **3-Model Security & Reliability Audit Fixes**: Fixed T6 black-market capacity overflow, black-market purchase reentrancy, self-healer authoritative-owner ordering, bill dispense `try/finally` staging cleanup, ground withdrawal post-commit isolation, unique-item pre-split protection, VE vehicle refuel rollback, and trilingual wording parity.

## v1.0.0 首版帳本、終端、黑市與相容功能 (2026-12-22)
- Initial full-feature release (S0–S36): D0 two-phase atomic ledger, 4-tier cores, terminals, hoppers, gravship bulkheads & blackbox pods, ammo pylons, decoy core, EMP shielding & supercapacitors, autonomic/nutrition/direct-link chips, mech modification bay, telemetry & forecasting, cross-map void grid & supply crates, pod/caravan instant loading, night black market, milestones & skins, frozen `StorageMechanismAPI` v1.0.0, one-line XML endpoint, and compatibility bridges for VE Vehicles/Factories, CeleTech, Pick Up And Haul, and Biotech Gene Assembler.
