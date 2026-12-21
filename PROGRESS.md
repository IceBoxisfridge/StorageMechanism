# 《储能机关》PROGRESS（每步交接用，新对话先读这份）

## 当前状态
- **已完成**：第一期 MVP 全部封版（S0–S6）＋ S7 DMS 贴图与呼吸灯 ＋ S8 三语校验与 Dev 一键科技 ＋ S9 4 阶科技树与 8 倍指数容量体系 ＋ **S10 `CompSMUpgradeInProgress` 原地不断电保物升级与中途存读档持久化**（2026-12-21，tag: `step-S10`）
- **下一步**：**S11 漏斗 1～5 格范围吸收（品质/耐久/死人衣过滤、跳过异构库出料格）＋ 战备三态总闸门 ＋ 拒收原因提示 ＋ 地面保留 N 个**（见下方 S11 任务卡）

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

## S11 任务卡（下一步：漏斗 1～5 格范围吸收 + 战备三态总闸门 + 拒收诊断 + 地面保留 N 个）
- 参考：`docs\STEPS.md` S11、`docs\CHARTER.md` 第三节第 2/3 点（战备三态总闸门、拒收原因悬浮诊断、地面保留库存、三库并存防乒乓死锁）
- 目标：
  1. **漏斗 `Building_SMHopper` 升级**：
     - 支持 `0`（仅自身格）或 `1～5` 格范围扫地吸收（Gizmo 调节半径并持久化，选中时显示吸收范围虚线框；阶段 II 科技 `SM_Research_Tier2` 解锁范围吸收，阶段 I 保持接触吞入）。
     - 过滤规则：支持品质区间、耐久度区间、禁止吸收死人衣物（`Tainted`）与生物编码武器（预留 S28 机兵重武器白名单接口），自动跳过 `Magic Storage` / `VoidVault` 出料格与建筑格防止三库乒乓死锁。
     - **地面保留 N 个（Keep Stock）**：可按漏斗配置保留阈值，范围内同 `ThingDef` 地面数量不超过 N 时不吸走，保障阵地/工作台应急物资。
     - **拒收原因诊断**：检视面板/选中漏斗悬浮提示最近或范围内未入库物品的具体原因（如*死人衣物 / 品质不符 / 防回吸租约剩余 Xs / 战备防御冻结 / 地面保留中 / 槽位已满*）。
  2. **全局「战备三态总闸门」（`MapComponent_StoragePool` + 核心/漏斗快捷 Gizmo）**：
     - `正常模式`（全自动吞吐与范围吸收）、`战备防御模式`（冻结全图漏斗范围扫地吸收，保留供弹与急救通道）、`紧急静默模式`（暂停一切自动出入库并安全释放预留），完整 `ExposeData` 持久化。
  3. 补齐三语 `Keyed`、`build.ps1`、`check.ps1 -Strict`、单元测试、DeepSeek 审码，`commit-step.ps1 -Step S11` 打标签 `step-S11`。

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
