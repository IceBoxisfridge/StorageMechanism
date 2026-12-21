# 《储能机关》PROGRESS（每步交接用，新对话先读这份）

## 当前状态
- **已完成**：第一期 MVP（S0–S6）＋ 第二期成长型仓库（S7–S12）＋ 第三期终端与交易（S13–S15）＋ 第四期反重力船（S16–S17）＋ **S18 阵地自动供弹桩**（`SM_AmmoPylon` 1,200HP/60W/12.9格半径，原版/DMS/VFE D0 原子秒补弹，礼让 Turret Pipeline，CE 独立文件隔离，2026-12-21，tag: `step-S18`）
- **下一步**：**S19 第五期防御：海盗优先攻击核心 ＋ `SM_DecoyCore` 诱饵伪核机关（2×2、2,200HP、40W）**（见下方 S19 任务卡）

## 固定资料
- 总章程：`docs\CHARTER.md`（v7.5）　分步章程：`docs\STEPS.md`（S0–S36）
- 专案根：`C:\Users\User\Desktop\ai\FIX\modsrc\StorageMechanism\`（已初始化本地 Git，分支 `main`）
- 建置＋部署：`powershell -ExecutionPolicy Bypass -File build.ps1`（加 `-NoDeploy` 只编译）
- 自动静态体检（免耗 AI 额度）：`powershell -ExecutionPolicy Bypass -File check.ps1`（检查 ≤500 行、TODO/FIXME/NotImplemented、XML 语法、defName 重复与前缀、CE 隔离、三语 Keyed 缺漏；加 `-CheckLog` 顺便扫 `Player.log`）
- 每步收尾封版（自动编译＋体检＋git commit＋tag）：`powershell -ExecutionPolicy Bypass -File commit-step.ps1 -Step Sx -Message "说明"`
- 编译坏掉回滚：`git reset --hard step-S<上一步>`（或先 `git checkout -- .` 放弃未提交改动）
- 部署位置：`C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\StorageMechanism`（RimWorld 只读这里，不读 LocalLow\Mods）
- 已加入 `ModsConfig.xml`（排在 `local.voidvault` 之后）；备份在 `C:\Users\User\Desktop\ai\FIX\backup\`
- 日志：`C:\Users\User\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`
- 游戏内实测：RimMolt MCP（`rimworld-mcp_rimmolt`，游戏开着时可用）
- 环境：RimWorld 1.7.5028（Waylith / .NET 10）；没有 dotnet SDK，`build.ps1` 用 Roslyn `csc.dll` 编译；测试程序 `.exe` 需搭配 `.runtimeconfig.json`，用 `dotnet xxx.exe` 执行（范本：`C:\Users\User\Desktop\ai\FIX\buildtest\bridge\VerifyBridge.runtimeconfig.json`）

## 分工与省额度规则
- **脚本能查的绝不用 AI 查**：文件行数、XML 语法、遗留 TODO/NotImplemented、三语缺键、CE 隔离、日志报错一律跑 `check.ps1` 看结果，不花 AI 轮次人工逐档检查。
- **每步必 commit + tag**：改坏随时 `git reset --hard step-Sx` 秒退。
- 大段程序交给 DeepSeek 4.1：`coder.patch.yml`（workspace-write，**调用前务必先 `Set-Location 'C:\Users\User\Desktop\ai\FIX\modsrc\StorageMechanism'`** 否则沙箱拒绝写入 `Source\`！**只准改指定文件**，DeepSeek 不能跑 shell，编译与测试由主 Agent 跑）
- 核心逻辑写完交 `reviewer.patch.yml` 审码（read-only，跑完用 `git status` 核对无越权改动）
- dsh 提示词必须是**单行、不含 `<` `>` `|`**；长规格写成文件，让 dsh 用 read 工具读
- 所有界面字串从 S8 起只放 Keyed（繁中／简中／英文）；S1–S7 新增字串也尽量先放 Keyed
- CE（Combat Extended）相关代码一律放独立文件，未加载 CE 时完全不执行

## 已确定决定
- 功能一个都不砍（37 步）
- VoidVault 的物品在 S6 一键迁移进来，迁移完停用 VoidVault
- 贴图：S1–S6 先沿用 VoidVault 旧图，S7 统一换成 DMS 风格新图

## S19 任务卡（下一步：海盗优先攻击核心 + `SM_DecoyCore` 诱饵伪核机关）
- 参考：`docs\STEPS.md` S19、`docs\CHARTER.md` 第二节阶段 II 硬件表（`SM_DecoyCore` `2×2`、2,200HP、40W、诱敌装甲伪核）与 Batch 3（海盗 `LordToil` 仇恨引导）
- 目标：
  1. **`SM_DecoyCore`（诱饵伪核机关）**：阶段 II（`SM_Research_Tier2`）解锁，`2×2`、高装甲 `2,200HP`、40W，模拟储能核心的电磁信号特征，吸引来袭海盗/袭击者优先集火（不提供槽位，不存放真实物资，专用于防线诱敌吸火）。
  2. **海盗仇恨引导补丁**：在袭击目标选择/近战或破坏目标评估中，为通电中的 `SM_DecoyCore`（最高权重）与真实储能核心（次高权重）提供合理的战略仇恨加权，仅对敌对袭击者生效、不破坏原版寻路与不可达校验。
  3. 配齐 DMS 4× 超采样贴图/呼吸灯/UI 图标、完整三语 DefInjected/Keyed、`build.ps1`、`check.ps1 -Strict`、单元测试、跨家审码，`commit-step.ps1 -Step S19` 打标签 `step-S19`。

## 完成记录
| 步骤 | 日期 | Tag | 结果 |
|---|---|---|---|
| S0 | 2026-12-15 | `step-S0` | About.xml、StorageMechanismMod.cs、build.ps1、check.ps1、commit-step.ps1、Git 初始化完成 |
| S1 | 2026-12-15 | `step-S1` | VoidVault 移植并拆分为 15 个 `.cs`（全 <=406 行）+ 10 份 XML + 三语 Keyed + 贴图；编译 66,048 B（0 警告），`VerifySM.exe` 验证 15/15 Harmony 补丁 OK，DeepSeek 审码 PASS |
| S2 | 2026-12-15 | `step-S2` | D0 两阶段原子交易引擎（`SMLedgerEngine` + `SMTransactionJournal` + `SMThingLedgerOps` + `txStaging`）落地；编译 86 KB（0 警告），`TestD0Ledger.exe` 4 套测试全 PASS（120 次存取/20 次回滚/崩盘恢复/AC2 唯一实例），DeepSeek 审码 PASS 并已修复全部 4 项 P1 |
| S3 | 2026-12-15 | `step-S3` | 阶段 I 研究 `SM_Research_Tier1`（500 点/电力）与三件核心建筑 `SM_ProtoCore`(2x2,128槽)、`SM_FieldRack`(1x2,+128槽)、`SM_Hopper`(1x1) + 三语 DefInjected 完成；`build.ps1` + `check.ps1`（15 补丁、0 FAIL/WARN）通过 |
| S4 | 2026-12-15 | `step-S4` | 补全 `JobGiver_OptimizeApparel` 自动换衣（`SMApparelPatch.cs` + `JobDriver_SMTakeApparelAndWear.cs` + 三语 JobDef）；`VerifySM.exe` 16/16 补丁 OK，已修复 DeepSeek 审码发现的 P0 穿戴异常防丢物与 2 项 P1 预留/中断回收 |
| S5 | 2026-12-15 | `step-S5` | `SMSafeDropResolver`（当前图/气密非真空/整堆容积 Direct 落点防溢散）、`SMReabsorbLeaseTable`（持久化防回吸租约）、`Dialog_SMInventory` `[×]` 四模式倾倒 + 三语 Keyed；已修 DeepSeek 审码 2 项 P1（溢散与真空 Fail-Open）及 P2 计数与重入 |
| S6 | 2026-12-15 | `step-S6` | **第一期 MVP 封版**：零硬依赖软反射迁移工具（`SMVoidVaultMigrator.cs` + `.UI.cs` + 三语 Keyed），修复 DeepSeek 审码 1×P1 / 7×P2；RimMolt 实机完成研究/建三件套/漏斗入库/一键迁移（15组972件零丢物零复制）/存读档往返守恒（修复 .NET 10 `ThingOwner` 3 参 `Scribe_Deep.Look` 致命 Bug 并同步救回旧库 `Autosave-4` 178槽 14,121 件物资）；`check.ps1 -CheckLog -Strict` 0 FAIL / 0 WARN |
| S7 | 2026-12-15 | `step-S7` | DMS 军工冷钢 4× 超采样矢量贴图（`tools\GenerateTextures.ps1` 生成全套 35 张建筑/UI/`_light.png` 并清除全部旧 VoidVault 占位图）＋ `CompSMBreathingLight` 自发光呼吸灯组件（通电青绿呼吸/≥90%满槽琥珀警示/离线熄灭/预留 S34 改色，零逐帧分配）；DeepSeek 审码 PASS（无 P0/P1）并补齐 5 项 P2 硬化；`build.ps1` + `check.ps1 -Strict` 0 FAIL / 0 WARN |
| S8 | 2026-12-16 | `step-S8` | 全量三语 Keyed（42 键×3 语）与 DefInjected（21 项×3 语，补齐简中 5 份并清理废弃键）＋ 升级 `check.ps1`（Keyed/DefInjected 校验、占位符集合校验、重键检查、DLL 新鲜度与 Fail-Closed Harmony 验证）＋ 开发者模式一键完成储能科技（`SMDebugActions.cs` 除错菜单双动作 + `SMResearchDevPatch.cs` 研究分页直达按钮）；修复 DeepSeek 审码 2×P1 与多项 P2；`HARMONY_PATCHES=17`、0 FAIL / 0 WARN |
| S9 | 2026-12-16 | `step-S9` | 4 阶科技树（`SM_Research_Tier1`–`Tier4`：500/1400/2600/4000 点，全挂 `SM_ResearchTab` 自动被 S8 Dev 一键完成覆盖）＋ 阶段 II–IV 四座核心与货柜（`SM_ArrayCore` 1,024 / `SM_FoldUnit` 1,024 / `SM_PhaseMatrix` 8,192 / `SM_Singularity` 65,536，终端归位阶段 II）＋ 18 张新 DMS 4× 超采样贴图/呼吸灯/UI 图标（全套 53 PNG）＋ 完整三语 DefInjected/Keyed ＋ `SMCapacityAndFormat.cs`（`long` 饱和累加、NaN/Inf 夹紧、10x 倍率 655,360 槽验证、千分位/紧凑大数字格式化与设置实时预览）；DeepSeek 审码 PASS（0 P0/P1）并补齐 3 项 P2 硬化；`TestD0Ledger` + 40 项 S9 断言 + `check.ps1 -Strict`（17 补丁、0 FAIL/WARN）全过 |
| S10 | 2026-12-21 | `step-S10` | `CompProperties_SMUpgradeable` / `CompSMUpgradeInProgress`（`SMUpgradeCore.cs` + `CompSMUpgradeInProgress.cs` + `.Swap.cs` + `SMUpgradeJobs.cs`）落地 4 条原地不断电保物升级链（`ProtoCore→ArrayCore→PhaseMatrix→Singularity`、`FieldRack→FoldUnit`），含差额材料自动计算、殖民者地面/终端运料与一键从虚空池拉料、施工进度条、完成帧唯一实体引用原子替换与状态继承、3 参 `Scribe_Deep.Look` ＋ `IThingHolder` 挂树持久化与完整三语 Keyed/DefInjected；修复 DeepSeek 审码 1×P0（交换段异常回滚防丢物）、2×P1（回滚残余救援与 `PostDeSpawn` 坐标防真空倾倒）及 2×P2；`TestD0Ledger` + 66 项 S10 断言 + `check.ps1 -Strict`（17 补丁、0 警告、0 FAIL/WARN）全过 |
| S11 | 2026-12-21 | `step-S11` | 漏斗 `Building_SMHopper` 升级（`SMHopperFilterCore.cs` + `Dialog_SMHopperConfig.cs`）落地 `0`/`1～5` 格范围吸收（`SM_Research_Tier2` 解锁、选中范围边界框）、品质/耐久/死人衣/生物编码过滤（预留 S28 `SMBiocodedWhitelist` 机兵重武器白名单）、`SMForeignStorageDetector` 自动跳过 `Magic Storage`/`VoidVault`/SM 出料格与建筑格、地面保留 N 个（`Keep Stock` + `TryStoreSpawnedCount` 部分拆堆入库）与检视/悬浮/弹窗拒收原因诊断；全局战备三态总闸门（`SMReadinessMode.cs`：正常/战备防御/紧急静默，全图核心/终端/漏斗 Gizmo、全自动出入库补丁门控、`ReleaseAllOutgoing` 安全释预留与 `ExposeData` 持久化）＋ 46 组三语 Keyed；修复 ChatGPT Plus (`codex · reviewer`) 审码 1×P1（`TryStoreSpawned`/`TryStoreSpawnedCount` 暂存与落地双失败兜底 `RescueOrphan` 防丢物）及 1×P2（`DrawGUIOverlay` 地图上下文与异常保护）；`TestD0Ledger` + 53 项 S11 断言 + `check.ps1 -Strict`（17 补丁、0 警告、0 FAIL/WARN）全过 |
| S12 | 2026-12-21 | `step-S12` | **第二期成长型仓库封版**：局部安全冷冻层（`SMCryoVault.cs`，建筑被毁仅封存该建筑物资不连坐、3 参 `Scribe_Deep.Look` 挂树 `IThingHolder`、一键解冻回池 Gizmo/UI）＋ 幽灵物品四级自愈（`SMGhostSelfHealer.cs`，`FinalizeInit` 自动执行，参考身份＋所有权校验不误伤有效实例）＋ 财富隐匿（`SMWealthConcealPatch.cs` Postfix `WealthWatcher.WealthItemsFilter` + Mod 设置实时重算）＋ `V` 热键（`SM_OpenVaultHotkey` 可改键 + 文本输入焦点防护）＋ 首次建核新手引导信件 ＋ 开发者诊断面板与 500 笔物理隔离唯读稽核日志（`SMAuditLog.cs` + `Dialog_SMDevDiagnostics.cs` + `SMDebugActions`）＋ 27 组三语 Keyed 及 KeyBinding DefInjected；修复 ChatGPT Plus (`codex · reviewer`) 审码 2×P0（自愈去重保 `holdingOwner`、冷冻转存残余兜底 `EvacuateUnit` 防丢物）及 4×P1（部分解冻精确计数与预检不溢出、审计异常与交易提交隔离、`V` 键文本焦点防误触、解冻提示占位符参数对齐）；`TestD0Ledger` + 53 项 S11 + 15 项 S12 断言 + `check.ps1 -Strict`（18 补丁、0 警告、0 FAIL/WARN）全过 |
| S13 | 2026-12-21 | `step-S13` | 阶段 II 新增 10W 超低功耗可通行地坪锚点 `SM_FloorAnchor`（`1x1`、`Standable`、`pathCost=0`、`FloorEmplacement` 不占位）＋ DMS 4× 超采样贴图/呼吸灯/UI 图标（全套 56 PNG）＋ 三语 DefInjected/Keyed；完善三型态终端（`SMTerminalKind`：立式 `InteractionCell` / 嵌墙 `Touch` / 地坪 `OnCell`、`AccessCell` 精准测距、`IsAccessUsable` 阻塞检测与检视提示）；采纳 ChatGPT Plus (`codex · reviewer` PASS) 2 项 P1 硬化（工单卸料优先落于 `pawn.Position` 防嵌墙穿墙吐料、终端作业中途复检 `IsAccessUsable`）；`TestD0Ledger` + 12 项 S13 断言 + `check.ps1 -Strict`（18 补丁、0 警告、0 FAIL/WARN）全过 |
| S14 | 2026-12-21 | `step-S14` | 建造选材 `StuffDef` 透传（`SMBuildStuffPatch.cs` Postfix `ResourceCounter.GetCount`，零双计数且遵循迷雾与新鲜度过滤）＋ 修故障机器自动拿零件（`SMFixAndFeedPatches.cs` + `JobDriver_SMFixBrokenDownFromPool`，D0 事务取 1 零件且完成帧原子消耗防刷）＋ 喂病患/喂婴儿（`WorkGiver_FeedPatient` / `JobInfo` / `WorkGiver_BottleFeedBaby` / `JobGiver_Autofeed` + `JobDriver_SMFeedPatientFromPool` / `JobDriver_SMBottleFeedBabyFromPool` + 3 组三语 `JobDef`）；修复 ChatGPT Plus (`codex · reviewer`) 审码 1×P0（`JobDriver_SMTerminalBase` 预留/寻路/取物三处复检 `AllowsAutoWithdraw`，彻底堵死紧急静默竞态）、4×P1（征召中止防丢喂食衔接、`AutofeedMode.Urgent` 优先级对齐、交由 `FoodUtility.WillEat` 统一政策、建材统计对齐迷雾/新鲜度）及 1×P2（核对 `ReferenceEquals(carried, TargetStack)`）；`TestD0Ledger` + 16 项 S14 断言 + `check.ps1 -Strict`（26 补丁、0 警告、0 FAIL/WARN）全过 |
| S15 | 2026-12-21 | `step-S15` | **第三期终端与交易封版**：免信标轨道电台交易（`SMOrbitalTradePatch.cs`，6 项 Harmony 补丁：`AllLaunchableThingsForTrade` / `InSellablePosition` / `TradeDeal.TryExecute` 成交前全额预校验 / `GiveSoldThingToTrader` D0 原子扣库 / `GiveSoldThingToPlayer` 买进直入虚空池且满池无缝转空投 / `LaunchThingsOfType` 电台扣费隔离防绕过 D0）＋ Mod 设置 `orbitalTradeDirectDeposit`（默认开启）与三语 Keyed；修复 ChatGPT Plus (`codex · reviewer`) 审码 2×P0（`TradeDeal.TryExecute` 成交前核验全额可交付防半套结算、`ExecuteStagedDeposit` 事务提交后刷新包裹 `try/catch` 防超额交付）、3×P1（`SuppressPoolItems` 线程静态隔离原版地面筛选与防绕过 D0、`toGive` 失效引用保护、`InSellablePosition` 限定 `TradeShip` 兼容 `TradeHelper`）及 1×P2（移除重复 Deposit 稽核）；`TestD0Ledger` + 17 项 S15 断言 + `check.ps1 -Strict`（32 补丁、0 警告、0 FAIL/WARN）全过 |
| S16 | 2026-12-21 | `step-S16` | **第四期反重力船起点**：新增阶段 III 气密舱壁基类 `SM_GravWallBase`（原版 `Wall` 气密契约 `isAirtight=true`/`isWall=true`/`isPlaceOverableWall=true`/`supportsWallAttachments=true`/`replaceTags=Wall`/`holdsRoof=true`/`transmitsPower=true`，兼容暗管与 `Replace Stuff`）＋ `SM_GravWall`（`1×1`、1,800HP、20W、`+1,024` 槽、16 格无缝拼接图集）＋ `SM_GravPort`（`Building_SMGravPort`：`1×1`、1,800HP、35W、`+512` 槽、`isCore=true` 舰载微型主控＋`ISMTerminal` 气密舱壁终端）＋ `ISMTerminal` 接口重构（统一 4 型态终端与 `ActiveCoreCount`/`HasActiveCore`）＋ 6 张 DMS 4× 超采样新贴图/呼吸灯/UI 图标（全套 62 PNG）＋ 完整三语 DefInjected/Keyed；修复 ChatGPT Plus (`codex · reviewer`) 审码全部 2×P0（`PreSwapMap`/`PostSwapMap`＋`GravshipUtility.generatingGravship` 飞船起降保物不遗留、`FlushRecoveryBatch` 改走 `SMSafeDropResolver`＋`Direct` 防真空吐料）、4×P1（`SelectBulkheadDropIndex` 严禁回退真空格、`BulkheadPort` 强制路由至加压舱内 `AccessCell`、`JobDriver_SMFetchForBill` 经 `SMSafeDropResolver` 安全落料、`TryWithdrawAtTerminal` 补全到站禁用与可达复检）及 1×P2（真空反射缺失时真空生态 Fail-Closed）；`TestD0Ledger` + 53 项 S16 断言 + `check.ps1 -Strict`（32 补丁、0 警告、0 FAIL/WARN）全过 |
| S17 | 2026-12-21 | `step-S17` | **第四期反重力船封版**：飞船起降守恒软反射监控（`SMGravshipLifecyclePatch.cs`，零硬依赖 Odyssey，双端签名校验与回滚，Prefix＋Postfix 捕获 `GravshipUtility.GenerateGravship` 与 `GravshipPlacementUtility.PlaceGravshipInMap`，`ConditionalWeakTable` 零泄漏追踪，逐 `defName` 数量＋唯一实体 ID＋黑匣子 Pod ID＋全图含容器内殖民者 `AllPawns` 守恒校验与稽核日志）＋ 迫降黑匣子救生舱（`SM_BlackboxPod` / `Building_SMBlackboxPod.cs`，`3,000HP` 零可燃零劣化、`IThingHolder`＋3 参 `Scribe_Deep.Look`、舰载/真空生态/末核损毁自动弹射、一键原子回收回池与加压室内安全卸出、`PreSwapMap`/`PostSwapMap` 随舰迁移与 Fail-Closed 兜底回冷冻层）＋ 3 张 DMS 4× 超采样贴图/琥珀应急信标灯/UI 图标（全套 65 PNG）＋ 完整三语 DefInjected/Keyed；修复 ChatGPT Plus (`codex · reviewer`) 审码全部 2×P0（先生成空舱再转移防异常丢物＋`RollbackFailedPod` 严禁销毁非空舱、`DeSpawn`/`RescueOrphan` Fail-Closed 转存与真空安全落点）、8×P1（Prefix 起飞前快照、按 `defName` 校验防互抵掩盖、限定已起飞 `PodIds`、`AllPawns` 覆盖容器内殖民者、`ConditionalWeakTable` 防泄漏、Harmony 签名预检与半补丁回滚、`generatingGravship` 反射漂移告警、`WipeMode.VanishOrMoveAside` 防毁地物）及 2×P2（合堆精确计件与空舱自动清理）；`TestD0Ledger` + 32 项 S17 断言 + `check.ps1 -Strict`（32 补丁、0 警告、0 FAIL/WARN）全过 |
| S18 | 2026-12-21 | `step-S18` | **第五期防御与供弹起点**：新增阶段 III `SM_AmmoPylon` 阵地自动供弹桩（`1×1`、1,200HP、60W、半径 12.9 格，拆分为 `SMAmmoPylonCore.cs` + `Building_SMAmmoPylon.cs`），支持原版/DMS/VFE `CompRefuelable` 机枪与 `CompChangeableProjectile` 迫击炮 D0 原子秒补弹、25/50/75/90% 阈值循环、全局战备三态门控（`AllowsAmmoAndCombatMed`）、`Reel's Turret Pipeline` / 弹药管道网礼让（含 15% 应急兜底）与 `SMAuditKind.AmmoSupply` 稽核日志 ＋ 绝对隔离 `Compat_CombatExtended.cs`（严格校验 `ModsConfig.IsActive("CETeam.CombatExtended")`，未加载 CE 零执行）＋ 3 张 DMS 4× 超采样贴图/琥珀呼吸灯/UI 图标（全套 68 PNG）＋ 完整三语 DefInjected/Keyed；修复 ChatGPT Plus (`codex · reviewer`) 审码全部 1×P0（`Refuel`/`LoadShell` 异常前快照并在抛错时原子回滚炮塔状态防复制）、5×P1（`atomicFueling` 跨堆多组暂存、跳过禁用/断电/关机炮塔、`IsActive` 纳入禁用检查、限定弹药管道网 `defName`、CE 强校验启用列表）及 2×P2（每塔礼让仅计一次、反射异常限频告警）；`TestD0Ledger` + 37 项 S18 断言 + `check.ps1 -Strict`（32 补丁、0 警告、0 FAIL/WARN、0 `CE_LEAK`）全过 |
