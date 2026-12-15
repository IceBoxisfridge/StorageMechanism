# 《储能机关》PROGRESS（每步交接用，新对话先读这份）

## 当前状态
- **已完成**：S0 专案骨架、S1 移植核心、S2 D0 原子交易引擎（2026-12-15，tag: `step-S2`）
- **待确认**：下次启动 RimWorld 后跑 `powershell -ExecutionPolicy Bypass -File check.ps1 -CheckLog` 确认加载正常且零报错。
- **下一步**：**S3 阶段 I 建筑**（见下方 S3 任务卡）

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

## S3 任务卡（下一步：阶段 I 建筑与科技）
- 参考：`docs\CHARTER.md` 第二节（阶段 I：野战机电集装）
- 目标：
  - 新增 `Defs\ResearchProjectDefs\SM_Research.xml`（先开阶段 I：`SM_Research_Tier1` 500 点，前置 `Electricity`）。
  - 更新 `Defs\ThingDefs_Buildings\SM_Buildings.xml`（及三语 `DefInjected` / `Keyed`）：
    - `SM_ProtoCore`（初代分拣中枢，2×2，600HP，100W，+128 槽，免高级零件）
    - `SM_FieldRack`（野战磁带集装架，1×2，450HP，30W，+128 槽，累加）
    - `SM_Hopper`（制式吞吐漏斗，1×1，400HP，40W，接触吞入）
    - 保留 `SM_Terminal` / `SM_WallTerminal` 供 S4 测试（贴图先沿用旧图，S7 统一换 DMS 矢量图）。
  - 确认食物永久保鲜（保持原新鲜度冻结、不重置已腐烂状态）。
- 验收：`build.ps1` + `check.ps1` 全绿；游戏内能研究、建造、通电、漏斗投入自动入库；DeepSeek `reviewer` 审码（若有 C# 改动）；`commit-step.ps1 -Step S3` 打标签 `step-S3`。

## 完成记录
| 步骤 | 日期 | Tag | 结果 |
|---|---|---|---|
| S0 | 2026-12-15 | `step-S0` | About.xml、StorageMechanismMod.cs、build.ps1、check.ps1、commit-step.ps1、Git 初始化完成 |
| S1 | 2026-12-15 | `step-S1` | VoidVault 移植并拆分为 15 个 `.cs`（全 <=406 行）+ 10 份 XML + 三语 Keyed + 贴图；编译 66,048 B（0 警告），`VerifySM.exe` 验证 15/15 Harmony 补丁 OK，DeepSeek 审码 PASS |
| S2 | 2026-12-15 | `step-S2` | D0 两阶段原子交易引擎（`SMLedgerEngine` + `SMTransactionJournal` + `SMThingLedgerOps` + `txStaging`）落地；编译 86 KB（0 警告），`TestD0Ledger.exe` 4 套测试全 PASS（120 次存取/20 次回滚/崩盘恢复/AC2 唯一实例），DeepSeek 审码 PASS 并已修复全部 4 项 P1 |
