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
