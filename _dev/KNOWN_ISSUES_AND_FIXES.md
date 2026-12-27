# StorageMechanism 已知問題與歷史修復紀錄

每次修復正式 Bug 後在此追加一條，避免未來新對話重複踩坑或引入回歸。

| 日期 | 症狀 | 根因 | 修復方式與檔案 |
|---|---|---|---|
| 2026-12-22 | 小人補燃料時偶爾「只站著不動（Standing）」250 tick 循環，日誌出現大量預留失敗 | 地面無燃料時，`RefuelWorkGiverUtility.RefuelJob` 仍回傳 `targetB = Invalid` 的非 null Job | 攔截無效 fuel 目標並正確導向虛空終端取燃料（`Source/Patches/SMColonistWorkPatches.cs`、`Source/Jobs/SMUpgradeJobs.cs`） |
| 2026-12-22 | T6 無限容量核心下黑市容量計算溢位、購買重入、高風險邊界漏洞（三模型審查） | `long.MaxValue + freedSlots` 溢位、未鎖購買重入、異常路徑 staging 未清理、唯一裝備誤拆 | 加入飽和加法、重入鎖、`try/finally` staging 退款、唯一物保護與 VE 載具回滾（`SMBlackMarketService.cs`、`JobDriver_SMFetchForBill.cs`、`SMVehicleAndFactoryBridge.cs` 等） |
| 2026-12-22 | 未啟用 Odyssey / Biotech / DMS 等 DLC 或選配模組時，相關 Def、Patch 與 UI 仍會載入 | 缺少統一條件載入與功能閘門 | 新增 `Source/Core/SMFeatureGate.cs`（支援 `_steam`/`_copy` 後綴），於 `Defs/` 與三語 `DefInjected` 加上 `MayRequire` / `MayRequireAnyOf`，未啟用即封存 |
| 2026-12-22 | Steam 創意工坊儲存介紹文時後端報錯 `儲存標題和描述時發生問題` | Steam 網頁前端只數 UTF-16 字元（8,000），但後端強制限制 **8,000 UTF-8 位元組**（繁中每字 3 bytes） | 精簡 `_dev/docs/STEAM_DESCRIPTION.txt` 至 ≤ 7,900 UTF-8 bytes 並於推送前自動驗算位元組數 |
| 2026-12-23 | 小人製作時反覆「從終端拿出材料 → 搬回進料斗」死循環 | `JobDriver_SMFetchForBill` 落地未授予 `GrantReabsorbLease`；且多堆材料落地合併導致 `targetQueueB` 出現重複 `Thing` 引用，使 `JobDriver_DoBill` 預留失敗中斷 | 於 `JobDriver_SMFetchForBill.cs` 落地立即授予 60s 防回吸租約、保留 `haulMode`，並在 `JobDriver_SMFetchForBill.cs` 與 `SMDirectLinkChip.cs` 合併去重 `targetQueueB` |
| 2026-12-23 | 進料斗與終端全圖收納篩選不同步，小人仍持續把被終端禁止的物品搬到進料斗 | `SMHopperHaulGuard.AllowsHaulItem` 漏檢 `pool.AllowsIntake(item)`、原版 `Building_Storage.Accepts` 未攔截、終端套用篩選未同步到進料斗 `StorageSettings` | 補上 `pool.AllowsIntake`、新增 `Patch_HopperAcceptsGuard` 攔截 `Building_Storage.Accepts`（非 virtual 不能 override），並於 `SetIntakeFilter` 與新進料斗 `SpawnSetup` 自動 `SyncFromMapFilter` |
| 2026-12-24 | Steam 訂閱版與本地開發版在 RimWorld 模組管理出現兩份重複，且雙載時可能重複套用 Harmony Patch | 作者帳號同時訂閱自己的工坊 `3860955247`；`Bootstrap` 未檢查 `Harmony.HasAnyPatches` | 退訂作者自己的工坊條目並清除重複快取；`StorageMechanismMod.cs` 加入 `Harmony.HasAnyPatches` 防重與版本同步 |
| 2026-12-24 | 空投裝填重複扣減清單、DMS Mech Storage 命名空間失配、多處落地／退款／預留／黑市重入／T6 無限顯示溢位（GPT Astra L3 全庫總檢） | 原版容器通知已扣減清單後模組又手扣一次；DMS Mech Storage 實際型別含 `WhiteGiver` 命名空間；多條 JobDriver／回滾路徑缺租約或未驗證所有權 | 跨 34 個 `.cs` 檔一次修復（`SMPodLoaderEngine.cs`、`SMMechModSoftBridge.cs`、`JobDriver_SMFetchForBill.cs`、`SMDirectLinkChip.cs`、`SMGhostSelfHealer.cs`、`SMCaravanDispatchEngine.cs`、`SMBlackMarketService*.cs`、`SMOrbitalTradePatch.cs`、`Dialog_SMGlobalGrid.cs`、`Dialog_SMTelemetryReport.cs`、`build.ps1`、`check.ps1` 等） |
| 2026-12-24 | 無法右鍵強制小人建造藍圖／框架，或強制補燃料／修理／工作台製作／升級／餵食失敗 | RimWorld 1.7 的 `GenConstruct.CanGetResources_NewTemp` 只檢查地面 `ItemAvailability` 導致藍圖／框架右鍵無選項；`Patch_ConstructDeliverFromVault` 誤擋無搬運能力之建造工；多處強制工作誤用 `Danger.Some`、未清 `JobFailReason`、強補燃料誤用 `ShouldAutoRefuelNowIgnoringFuelPct`；`SM_DeliverConstruction` 未避開藍圖格且送完料未續建 | 新增 `SMConstructAndRightClickPatches.cs` 補丁 `GenConstruct.CanGetResources_NewTemp`；全工作補丁統一在 `forced` 時採 `Danger.Deadly`、清 `JobFailReason`、移除搬運標籤硬擋與過嚴燃料判斷；`JobDriver_SMDeliverConstruction` 加入 `MoveOffTargetBlueprint` 並在強制模式下送完料自動銜接後續運料與 `FinishFrame` |
| 2026-12-25 | 庫存快捷鍵與電源衝突、同款裝備取錯、太空艙誤判、補單與交易通知遺漏 | 按鍵先於原版處理、依 defName 重新選堆、舊真空查詢位置、共用類別總量與提前攔截交貨 | SMInventoryInput、Dialog_SMInventory、MapComponent_StoragePool、SMSafeDropResolver、SMChipStockMonitor、SMResourceAndStorePatches、SMOrbitalTradePatch 等。回歸測試見 _dev/tools/VerifySM105.ps1。 |
| 2026-12-25 | 1.1.0 補給、領裝與跨圖調度 | 同一影格反覆下令可清空佇列，雙向調度易重複調貨，解除警報不應覆蓋手動設定 | 領裝首件走原版下令，其後預約再排隊。雙方各自開啟並採同一目標作為收送界線，追蹤自動戰備狀態。詳見 TestSM110.cs。 |
| 2026-12-26 | 部分中文字型缺字 | 比較與供電符號可能無法顯示 | 合併兩種中文原版 SM_Keys.xml 的五處修正，指揮中心使用簡單按鍵標記。 |
| 2026-12-26 | 錢袋白銀保底和多堆預留 | 每堆重複扣保底會低估可用量，略過他人預留則會多花 | SMOperations.Spendable 依庫存與預約修訂更新分配。TestSM150 包含 2000 組測試。 |
| 2026-12-26 | 重構選到小堆就失敗 | 第一堆數量不足就中止 | SMExpedition.Forge 選擇足額且允許使用的單堆。 |
| 2026-12-26 | 工作區有舊測試或缺機兵條件 | 舊流程依賴 scratch 的 EXE | VerifySM105 重編全部測試，S34 由 TestSM105 的模擬機兵環境執行。 |
| 2026-12-26 | 不同存檔重複提示與雙目錄版本差異 | 按地圖記錄容易重複，只對照 DLL 會漏掉 XML 和圖檔 | SMReleaseNotice 用本機設定記住最後讀過的版本。安裝程序以 SyncCheck 核對遊戲使用的全部檔案。 |
| 2026-12-26 | 設定白銀保底或部分預留後，軌道交易與工作台看不到整堆白銀／原料 | `SMOrbitalTradeLogic.CanExposePoolItemForTrade` 與 `SMDoBillPatches` 要求 `AvailableToWithdraw >= stackCount`（整堆全額可取），扣完保底整堆即被排除 | 改為 `avail > 0` 曝光，補上 `Tradeable.CountHeldBy` 扣除不可用額與 `Tradeable.ResolveTrade` 按可用量分批出貨；工作台改為 `CheckPartialCaps` 事後校驗超額堆並安全重試（`SMOrbitalTradePatch.cs`、`SMDoBillPatches.cs`） |
| 2026-12-26 | T1–T5 大倉庫多漏斗定期掃描可能造成 TPS 下降 | `ComputeAcceptableCount` 對每個候選物品線性遍歷所有儲能單位 `InnerContainer` 全部物品 | 改為先做 `O(units)` 空槽與無限容量短路，近滿槽時只掃描 `stacksByDef[item.def]` 單桶（`MapComponent_StoragePool.Queries.cs`） |
| 2026-12-26 | 階段 I 開荒無終端可用、EMP 塗層解鎖過晚（T3 已天生免疫）、底部 Gizmo 過載 | 所有終端鎖在階段 II、EMP 塗層需 T3、核心／終端各自塞滿 8–12 個管理按鈕 | 讓 `Building_SMStorageUnit` 實作 `ISMTerminal`（核心內建觸及取物終端）、EMP 塗層改於階段 II 解鎖、整合 `Dialog_SMControlHub` 並大幅精簡核心與終端 Gizmo |
| 2026-12-26 | 嵌牆終端 `SM_WallTerminal` 貼圖未貼牆、飄在格子另一側 | 四向貼圖與 `Placeworker_AttachedToWall` 朝向反轉 180°，且缺 `drawOffset*` 與呼吸燈偏移 | 對調四向基礎與 `_light` 貼圖、修正 `GenerateTextures.ps1`、補上四向 `drawOffset` 並在 `CompSMBreathingLight.PostDraw` 套用 `DrawOffsetForRot` |
| 2026-12-26 | 艦載艙壁與配給口可在陸地隨意建造且性價比碾壓陸地 2×2 核心 | `SM_GravWallBase` 僅需 `Heavy` 地基、1,800HP/1,024 槽/20W 且白嫖 8h 超容 | 改為 `Substructure` 專屬地基＋`BasicGravtech`＋重力輕板、調平為 900HP / 384&256槽 / 40W&80W / 無 8h 超容，並將 `SM_GravPort` 升級為可旋轉專屬站立格存取一體口 |
| 2026-12-27 | 小人健康「手術」分頁感應不到儲能核心內的醫藥、仿生義體、晶片、藥物與血包，導致手術選項隱藏或灰化 | 原版 `RecipeDef.PotentiallyMissingIngredients`、`HealthCardUtility.CanDoRecipeWithMedicineRestriction` 與 `Recipe_BloodTransfusion.AvailableOnNow` 僅掃描地面 `Map.listerThings`，未查詢虛空池 | 新增 `Source/Patches/SMSurgeryMenuPatches.cs`（於 `Bootstrap` 隔離掛載三組補丁），讓手術選單、醫療等級警告與輸血條件均能感應虛空池內可用且未鎖定之醫療物資（並於 `TestSM190` 補回歸測試） |
