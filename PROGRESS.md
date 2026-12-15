# 《储能机关》PROGRESS（每步交接用，新对话先读这份）

## 当前状态
- **已完成**：第一期 MVP 全部封版（S0–S6）＋ S7 DMS 贴图与呼吸灯 ＋ **S8 全量三语 Keyed / DefInjected 抽离校验与开发者模式一键完成科技**（2026-12-16，tag: `step-S8`）
- **下一步**：**S9 4 阶科技树 ＋ 容量 `128 → 1,024 → 8,192 → 65,536` ＋ 设置倍率**（见下方 S9 任务卡）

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

## S9 任务卡（下一步：4 阶科技树 + 容量 128 → 1,024 → 8,192 → 65,536 + 设置倍率）
- 参考：`docs\STEPS.md` S9、`docs\CHARTER.md` 第二节 4 阶段科技树与硬件表
- 目标：
  1. 补齐 `Defs\ResearchProjectDefs\SM_Research.xml` 全部 4 阶科技树：
     - 阶段 I：`SM_Research_Tier1`（500 点 · 电力）
     - 阶段 II：`SM_Research_Tier2`（1400 点 · 微电子基础 `MicroelectronicsBasics` ＋ `SM_Research_Tier1`）
     - 阶段 III：`SM_Research_Tier3`（2600 点 · 精密装配 `Fabrication` ＋ `SM_Research_Tier2`）
     - 阶段 IV：`SM_Research_Tier4`（4000 点 · 高级精密装配 `AdvancedFabrication` ＋ `SM_Research_Tier3`）
  2. 新增阶段 II–IV 核心与货柜建筑 Def（`SM_ArrayCore` 1,024 槽、`SM_FoldUnit` +1,024 槽、`SM_PhaseMatrix` 8,192 槽、`SM_Singularity` 65,536 槽），并将 `SM_Terminal` / `SM_WallTerminal` 归位阶段 II（或按章程配置），配套 `GenerateTextures.ps1` 生成对应 DMS 贴图＋`_light.png` 呼吸灯，以及完整三语 `DefInjected` / `Keyed`。
  3. 验证设置倍率（最高 `10x` → 单台奇点核最高 65 万槽，注意整数溢出检查与 UI 大数字显示格式化），确保 S8 的 Dev Mode 一键完成科技自动涵盖全部 4 阶科技！
  4. 跑 `build.ps1`、`check.ps1 -Strict`、DeepSeek 审码，`commit-step.ps1 -Step S9` 打标签 `step-S9`。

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
