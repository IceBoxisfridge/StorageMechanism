# 储能机关 The Storage Mechanism

![Preview](About/Preview.png)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-2bb8a8?style=flat-square)](https://rimworldgame.com/)
[![Steam Workshop](https://img.shields.io/badge/Steam%20Workshop-3860955247-1b2838?style=flat-square&logo=steam)](https://steamcommunity.com/sharedfiles/filedetails/?id=3860955247)
[![License: MIT](https://img.shields.io/badge/License-MIT-e0a83a?style=flat-square)](LICENSE)

> **《储能机关》（The Storage Mechanism）** 是一款为 **RimWorld 1.7** 打造的**失能机关（Dead Man's Switch / DMS）风格**虚空存储、战备物流、自律维生芯片与机兵整备模组。底层基于 **D0 两阶段原子账本**，坚持「零丢物、零复制、原地无损升级、单核心极简基地」的设计理念。

---

## 核心特色 / Key Features

### 1. 六阶单核心原地无损升级（`512 → ∞`）
建造选单仅保留一座 **T1 初代分拣中枢（`SM_ProtoCore`）**，告别满地杂乱货柜；支持**原地不断电保物升级**与**一键从虚空池拉料**：

| 阶段 | 核心名称 | 容量（槽位） | 耗电 / HP | 特色解锁 |
|---|---|---:|---:|---|
| **T1** | 初代分拣中枢 `SM_ProtoCore` | **512** | 150W / 600 | 无线虚空存取、永久保鲜、制式吞吐漏斗 |
| **T2** | 阵列主控机关 `SM_ArrayCore` | **2,500** | 350W / 1,200 | 立式／嵌墙／10W 地坪终端、漏斗范围吸收、机兵改装架、诱饵伪核、黑市电台 |
| **T3** | 高密相位矩阵 `SM_PhaseMatrix` | **12,000** | 750W / 2,200 | EMP 免疫、太阳闪焰 8h 超级电容、阵地供弹桩、反重力船舱壁、维生／营养芯片、空投装填器 |
| **T4** | 奇点折叠核心仓 `SM_Singularity` | **60,000** | 1,400W / 3,600 | 跨地图并网枢纽、免电跨图定时补给箱、工匠／医官直连芯片 |
| **T5** | 视界坍缩核心 `SM_HorizonCore` | **250,000** | 2,500W / 6,000 | 完全免疫虚空过载事件与 EMP |
| **T6** | 永恒虚空核心 `SM_EternityCore` | **∞（无限）** | 4,000W / 10,000 | 真正无限容量、10,000HP 堡垒级无损装甲、零满槽警示 |

### 2. D0 两阶段原子账本与安全防护
- **Prepare → Commit / Rollback**：存取、拆堆、合堆、升级、交易与跨图调拨全程保留原始 `Thing` 引用（皮质栈、基因包、改装武器、生物编码装备绝不降级重建）。
- **局部安全冷冻层 + 四级幽灵自愈**：建筑被毁仅封存该建筑物资并支持一键解冻回池；读档自动修复损坏引用与残留预留。
- **战备三态总闸门**：正常 / 战备防御 / 紧急静默一键切换；支持财富隐匿、`V` 键快开仓库与 500 笔唯读稽核日志。
- **自定义默认收纳预设**：全图入库筛选支持「载入预设 / 存为预设」，开新档自动排除腐烂物、尸体、死人衣与生物编码武器。

### 3. 全链路基地、太空与战备物流
- **自动取用**：建造选材、工作台制作、医疗救治、手术、进食、自动换衣、修故障设备、喂病患／婴儿、免信标轨道交易全自动从虚空池取料。
- **反重力船专精**：`SM_GravWall` 气密舱壁、`SM_GravPort` 舰载配给口与迫降黑匣子救生舱（`SM_BlackboxPod`），起降守恒、绝不向太空真空倾倒物资。
- **防御与补给**：`SM_AmmoPylon` 阵地自动供弹桩、`SM_DecoyCore` 28 格海盗仇恨诱饵核心、`SM_PodLoader` 100% 真实重量校验空投／穿梭机秒填与旅队瞬发。
- **芯片与机兵**：自律维生芯片（成瘾／基因依赖／预防／战斗急救）、营养芯片（昏迷／太空直输）、工匠／医官直连芯片、分群方针面板；`SM_MechModBay` 单帧原子机兵与外骨骼改装架。
- **遥测、黑市与成就**：每日／每季折线报表与含预留扣除的缺料日预测、夜间黑市电台（追查热度机制）、8 项跨图里程碑成就与建筑换肤／呼吸灯改色。

### 4. 开发者 API 与一行 XML 接入
- 冻结稳定版 **`StorageMechanism.StorageMechanismAPI` v1.0.0**（Fail-Closed 参数校验、D0 原子存取与预留、跨图调拨与 `OnPoolAuditRecorded` 稽核事件）。
- 纯 XML 端点组件：任意建筑的 `<comps>` 只需加入一行即可接入虚空库存池：
  ```xml
  <li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />
  ```
- 随附完整可加载的示范模组包 [`StorageMechanism_ExampleAddon/`](StorageMechanism_ExampleAddon/) 与开发指南。

---

## 全套 92 张失能机关风格贴图预览 / Texture Showcase

![All 92 DMS-Styled Textures](docs/StorageMechanism-Textures.png)

---

## 模组兼容性 / Compatibility (Zero Hard Dependencies)
- **必需前置**：[Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)
- **原生软兼容（零硬依赖）**：
  - **Biotech 基因组装台**（直接读取并安全校验虚空池基因包）
  - **Vanilla Vehicles Expanded / Vehicle Framework**（停泊载具 D0 原子补燃料）
  - **Vanilla Furniture / Factions Expanded Factories**（自动识别 `ItemProcessor` / `PipeSystem` 避免漏斗误吸）
  - **CeleTech 自动化中枢**（软反射无缝供料）
  - **Pick Up And Haul**（搬运目标全面遵守漏斗过滤器、保留量与防回吸租约）
  - **Dead Man's Switch / Exosuit Framework**（机兵重武白名单与外骨骼模块事务安装）
  - **VoidVault**（内置一键零损吞并迁移工具）
  - **Combat Extended**（独立文件严格隔离，未加载 CE 时零执行）
- **完整三语支持**：简体中文、繁體中文、English。

---

## 从源码编译与自动化发布 / Build & Publish

```powershell
# 编译并部署至 RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# 静态与 Harmony 严格体检（文件行数、XML、三语占位符、CE 隔离、补丁验证）
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict

# 一键发布管线（编译 -> 体检 -> D0 测试 -> Git Push -> GitHub Release -> SteamCMD）
powershell -ExecutionPolicy Bypass -File publish.ps1 -Version v1.0.1 -Notes "Release v1.0.1"
```

## License
MIT License — Copyright (c) 2026 IceBoxisfridge.
