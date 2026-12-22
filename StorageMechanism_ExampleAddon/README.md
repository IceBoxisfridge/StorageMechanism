# StorageMechanism Example Addon & Developer API Guide (v1.0.0)

本资料夹是一个可直接载入 RimWorld 1.7 的完整示范模组包（将 `StorageMechanism_ExampleAddon` 复制至 `RimWorld\Mods\` 并排在 `local.storagemechanism` 之后即可启用）。

---

## 1. 一行 XML 接入虚空库存池（零 C# 代码）

在任意建筑 `ThingDef` 的 `<comps>` 中加入这一行即可将该建筑接入本图虚空库存池：

```xml
<li Class="StorageMechanism.CompProperties_SMStorageEndpoint" />
```

### 可选 XML 参数（皆有安全默认值）

| 字段 | 默认值 | 说明 |
|---|---|---|
| `enableTerminal` | `true` | 注册为虚空终端（`ISMTerminal`），殖民者可直接在该建筑取料 |
| `terminalKind` | `Standing` | `Standing` / `Wall` / `FloorAnchor` / `BulkheadPort` |
| `enableAutoRefuel` | `false` | 若建筑含 `CompRefuelable`，自动经 D0 原子事务从虚空池补燃料（支持 `atomicFueling` 与异常回滚） |
| `refuelThreshold` | `0.5` | 触发自动补燃料比例（自动钳位 `0.05`–`0.95`） |
| `enableGroundIntake` | `false` | 自动将自身格（或 `intakeRadius` 范围内）未禁用、未预留、无防回吸租约的地面物品 D0 原子入库 |
| `intakeRadius` | `0` | 吸收半径（自动钳位 `0`–`3`；`>0` 时自动跳过外国仓库与建筑占格） |
| `workIntervalTicks` | `120` | 自动补燃料/吸收检查周期（自动钳位 `30`–`6000` ticks） |
| `requirePower` | `true` | 若建筑有 `CompPowerTrader`/`CompFlickable`，需通电且开启（支持太阳闪焰超级电容备援） |
| `showOpenVaultGizmo` | `true` | 是否显示「开启虚空仓库」按钮 |
| `respectReadinessMode` | `true` | 是否遵守全局战备三态总闸门（紧急静默自动暂停） |

---

## 2. 稳定版 C# API：`StorageMechanism.StorageMechanismAPI` (v1.0.0)

所有 API 均采用 **Fail-Closed** 参数校验，且所有写操作均经由 D0 两阶段原子账本（防复制、防丢物、异常自动回滚）。

### 2.1 版本与状态查询

```csharp
using StorageMechanism;
using Verse;

if (StorageMechanismAPI.IsCompatible(requiredMajor: 1, minMinor: 0)
    && StorageMechanismAPI.HasActivePool(map))
{
    SMPoolCapacitySnapshot cap = StorageMechanismAPI.GetCapacity(map);
    long freeSlots = cap.FreeSlots;
    long steelAvail = StorageMechanismAPI.GetAvailableCount(map, ThingDefOf.Steel);
}
```

### 2.2 D0 原子存取与预留

```csharp
// 1) 地面物品 D0 原子入库
SMDepositResult dep = StorageMechanismAPI.TryDepositSpawned(map, spawnedThing, maxCount: 75);

// 2) 从外部 ThingOwner D0 原子入库
SMDepositResult depFromCont = StorageMechanismAPI.TryDepositFromContainer(map, myContainer, item, count);

// 3) 从虚空池 D0 原子提取到目标容器
SMWithdrawalResult wd = StorageMechanismAPI.TryWithdrawToContainer(
    map, ThingDefOf.Steel, requestedCount: 50, destination: myContainer);

// 4) 两阶段预留 + 定向提取（适合长耗时 Job）
if (StorageMechanismAPI.TryReserve(map, stack, 25, out SMReservationHandle handle))
{
    try
    {
        if (StorageMechanismAPI.IsReservationActive(handle, minCount: 25))
        {
            SMWithdrawalResult res = StorageMechanismAPI.TryWithdrawStackToContainer(handle, 25, myContainer);
        }
    }
    finally
    {
        StorageMechanismAPI.ReleaseReservation(handle);
    }
}

// 5) 安全落地（经 SMSafeDropResolver 加压防真空 + 防回吸租约）
SMWithdrawalResult dropped = StorageMechanismAPI.TryWithdrawToSafeGround(
    map, ThingDefOf.ComponentIndustrial, 5, preferredCell: building.InteractionCell, leaseTicks: 1800);
```

### 2.3 跨地图并网与稽核事件

```csharp
// 查询跨地图并网状态与调拨
if (StorageMechanismAPI.IsCrossMapGridLinked(destMap, out SMGridOfflineReason reason))
{
    SMGridTransferResult xfer = StorageMechanismAPI.TryCrossMapPullDef(destMap, ThingDefOf.Steel, 100);
}

// 订阅仓库稽核事件（内部已隔离 try/catch，外部异常不会破坏 D0 事务）
StorageMechanismAPI.OnPoolAuditRecorded += (Map map, SMAuditEntry entry) =>
{
    // entry 为防御性副本，可安全读取 entry.kind / entry.itemDefName / entry.count
};
```
