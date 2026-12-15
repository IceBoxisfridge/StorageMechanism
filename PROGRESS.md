# 《储能机关》PROGRESS（每步交接用，新对话先读这份）

## 当前状态
- **已完成**：S0 骨架、S1 移植核心、S2 D0 交易引擎、S3 阶段 I 建筑与科技（2026-12-15，tag: `step-S3`）
- **待确认**：下次启动 RimWorld 后可跑 `powershell -ExecutionPolicy Bypass -File check.ps1 -CheckLog` 确认加载无报错，并用 RimMolt 实测 S4。
- **下一步**：**S4 殖民者自动取用（补全自动换衣 + RimMolt 实测验证）**（见下方 S4 任务卡）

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

## S4 任务卡（下一步：殖民者自动取用补全与实测）
- 参考：`docs\STEPS.md` S4、`Source\Patches\SMColonistWorkPatches.cs`、`Source\Jobs\JobDriver_SMTerminalBase.cs`
- 现状：建造（`ResourceDeliverJobFor`）、工作台制作（`SMDoBillPatches`）、医疗救治（`WorkGiver_Tend`）、进食（`JobGiver_GetFood`）、加燃料（`RefuelWorkGiverUtility`）已在 S1 移植就绪；尚缺 **自动换衣（`JobGiver_OptimizeApparel`）** 从虚空池按着装方案取更好衣物／护甲！
- 目标：
  1. 新增 `SM_TakeApparelAndWear` JobDef + `JobDriver_SMTakeApparelAndWear` + `Patch_OptimizeApparelFromPool`（遵循原版 `ApparelScoreGain` 与着装方案，含生物编码／死人衣校验与 `AvailableToWithdraw` 预留）。
  2. 补齐三语 `DefInjected/JobDef/SM_Jobs.xml`（含繁中／英文）。
  3. 编译、跑 `check.ps1`（确认 `VerifySM.exe` 补丁数增至 16）、DeepSeek 审码 PASS、`commit-step.ps1 -Step S4` 打标签 `step-S4`；若游戏开启则用 RimMolt 实测盖墙＋制作账单。

## 完成记录
| 步骤 | 日期 | Tag | 结果 |
|---|---|---|---|
| S0 | 2026-12-15 | `step-S0` | About.xml、StorageMechanismMod.cs、build.ps1、check.ps1、commit-step.ps1、Git 初始化完成 |
| S1 | 2026-12-15 | `step-S1` | VoidVault 移植并拆分为 15 个 `.cs`（全 <=406 行）+ 10 份 XML + 三语 Keyed + 贴图；编译 66,048 B（0 警告），`VerifySM.exe` 验证 15/15 Harmony 补丁 OK，DeepSeek 审码 PASS |
| S2 | 2026-12-15 | `step-S2` | D0 两阶段原子交易引擎（`SMLedgerEngine` + `SMTransactionJournal` + `SMThingLedgerOps` + `txStaging`）落地；编译 86 KB（0 警告），`TestD0Ledger.exe` 4 套测试全 PASS（120 次存取/20 次回滚/崩盘恢复/AC2 唯一实例），DeepSeek 审码 PASS 并已修复全部 4 项 P1 |
| S3 | 2026-12-15 | `step-S3` | 阶段 I 研究 `SM_Research_Tier1`（500 点/电力）与三件核心建筑 `SM_ProtoCore`(2x2,128槽)、`SM_FieldRack`(1x2,+128槽)、`SM_Hopper`(1x1) + 三语 DefInjected 完成；`build.ps1` + `check.ps1`（15 补丁、0 FAIL/WARN）通过 |
