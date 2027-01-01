# 《儲能機關》免授權無痛適配開發指南（RimWorld 1.7）

> 任何第三方模組只要遵循《環世界》1.7 原版核心 API 規範，**無需聯絡作者授權、無需寫相容補丁、零硬依賴**即可自動與《儲能機關》互通。若模組擁有自建物流或私有容器，亦可使用文末提供的一行 XML 端點或 `StorageMechanismAPI v1.0.0` 軟反射範本接入。

---

## 一、遵循以下原版核心 API 即可「零代碼自動適配」

只要你的模組使用或繼承下列《環世界》1.7 原版入口，《儲能機關》已於原版核心層完成對接，小人與設施會自動從虛空池領料或按需補貨：

| 類別 | 建議復用的原版核心 API / 基類 | 適配模式 |
| :--- | :--- | :--- |
| **製造與手術** | `Building_WorkTable`、`Building_WorkTableAutonomous`、`Bill_Production`、`Bill_Medical`、`WorkGiver_DoBill`、`Recipe_Surgery`、`RecipeDef.PotentiallyMissingIngredients` | 直連終端機／支援直連晶片 |
| **建造與藍圖** | `IConstructible`、`WorkGiver_ConstructDeliverResources`、`GenConstruct.CanGetResources_NewTemp` | 直連終端機 |
| **燃料補給** | `CompRefuelable`、`RefuelWorkGiverUtility.CanRefuel` / `RefuelJob`（含 `atomicFueling`） | 直連終端機 |
| **彈藥裝填與炮塔** | `IReloadableComp`、`CompApparelReloadable`、`ReloadableUtility.FindEnoughAmmo`、`Building_TurretGun`、`CompChangeableProjectile`、`JobDriver_ManTurret.FindAmmoForTurret` / `FindFuelForTurret`（40 格半徑） | 按需補貨（D0 守恆＋防回吸租約） |
| **指定物品搜尋** | `GenClosest.ClosestThingReachable(..., ThingRequest.ForDef(def), ...)`、`ClosestThing_Regionwise_ReachablePrioritized(..., ThingRequest.ForDef(def), ...)`、`HaulAIUtility.FindFixedIngredientCount(pawn, def, count)` | 按需補貨（貨架／終端） |
| **醫療與塗裝** | `HealthAIUtility.FindBestMedicine`、`WorkGiver_Tend`、`WorkGiver_TendEntity`、`PaintUtility.FindNearbyDyes`、`WorkGiver_PaintBuilding` / `WorkGiver_PaintFloor` | 直連或按需補貨 |
| **飲食、藥物、血袋與隨身配額** | `JobGiver_GetFood`、`WorkGiver_FeedPatient`、`WorkGiver_Warden_Feed`、`WorkGiver_Warden_DeliverFood`、`WorkGiver_InteractAnimal`、`JobGiver_TakeDrugsForDrugPolicy`、`JobGiver_SatifyChemicalDependency`、`JobGiver_SatisfyChemicalNeed`、`JoyGiver_Ingest` / `JoyGiver_TakeDrug`、`JobGiver_MoveDrugsToInventory`、`JobGiver_TakeForInventoryStock`、`JobGiver_PackFood`、`WorkGiver_Warden_DeliverHemogen`、`Workgiver_AdministerHemogen` | 直連終端機（不落地浪費） |
| **互動物件與設施** | `CompInteractable` ＋ `InteractionUtility.OrderInteraction(pawn, thing, optionalItem, count)`、`WorkGiver_HaulToGrowthVat`、`WorkGiver_HaulToBiosculpterPod`、`WorkGiver_HaulToSubcoreScanner`、`Building_GeneAssembler`、`Dialog_SelectXenogerm` | 點擊原子備料或直連容器 |
| **全局計數與任務檢查** | `Map.resourceCounter.GetCount(def)`、`RecipeWorkerCounter.CountProducts`、`PlayerItemAccessibilityUtility.PlayerOrQuestRewardHas` | 唯讀同步統計 |

---

## 二、常見會阻斷倉儲模組的寫法（建議避免）

1. **直接列舉 `map.listerThings.ThingsOfDef(def)` 卻不呼叫原版搜尋原語**：若只做 `ThingsOfDef(def).Count == 0` 提前返回，未落地物品不會被感應；建議改用 `GenClosest.ClosestThingReachable(ForDef)` 或 `HaulAIUtility.FindFixedIngredientCount`。
2. **使用 `ThingRequest.ForGroup(HaulableEver)` 搭配私有 `Predicate<Thing>` 閉包**：外部倉儲模組無法安全對未生成堆疊執行未知閉包；若品項明確，改傳 `ThingRequest.ForDef(def)` 即可立即受惠。
3. **在 `WorkGiver.ShouldSkip` 直接 `return map.listerThings.ThingsOfDef(def).Count == 0`**：這會在到達搜尋 API 前就把工作整個跳過；建議改在 `HasJobOnThing` / `JobOnThing` 中透過原版搜尋原語檢查。

---

## 三、私有物流主動接入方案（零硬依賴）

### 方案 A：一行 XML 掛載端點元件（免寫 C#）
任何建築加上 `CompProperties_SMStorageEndpoint` 即可自動接入同圖虛空池，支援終端存取、可選 D0 自動補燃料與地面吸收（細節見 `StorageMechanism_ExampleAddon/`）：

```xml
<li Class="StorageMechanism.CompProperties_SMStorageEndpoint">
  <enableTerminal>true</enableTerminal>
  <enableAutoRefuel>true</enableAutoRefuel>
  <refuelThreshold>0.5</refuelThreshold>
  <workIntervalTicks>120</workIntervalTicks>
</li>
```

### 方案 B：純軟反射呼叫 `StorageMechanismAPI` v1.0.0（零編譯期相容依賴）
所有變動均經由 D0 兩階段原子帳本，保證零複製、零丟失且自動尊重戰備鎖定與保留額：

```csharp
using System;
using System.Reflection;
using Verse;

public static class StorageMechanismSoftBridge
{
    private static readonly Type ApiType = GenTypes.GetTypeInAnyAssembly("StorageMechanism.StorageMechanismAPI");
    private static readonly MethodInfo HasActivePoolMethod = ApiType?.GetMethod("HasActivePool", new[] { typeof(Map) });
    private static readonly MethodInfo GetTotalCountMethod = ApiType?.GetMethod("GetTotalCount", new[] { typeof(Map), typeof(ThingDef) });
    private static readonly MethodInfo WithdrawMethod = ApiType?.GetMethod("TryWithdrawToContainer",
        new[] { typeof(Map), typeof(ThingDef), typeof(int), typeof(ThingOwner), typeof(Predicate<Thing>), typeof(Pawn), typeof(bool) });

    public static bool Available => ApiType != null && HasActivePoolMethod != null;

    public static long GetVaultCount(Map map, ThingDef def)
    {
        if (!Available || map == null || def == null) return 0L;
        if (!(bool)HasActivePoolMethod.Invoke(null, new object[] { map })) return 0L;
        return (long)GetTotalCountMethod.Invoke(null, new object[] { map, def });
    }

    public static bool TryPullIntoContainer(Map map, ThingDef def, int count, ThingOwner dest, Pawn requester = null)
    {
        if (!Available || WithdrawMethod == null || map == null || def == null || count <= 0 || dest == null) return false;
        object result = WithdrawMethod.Invoke(null, new object[] { map, def, count, dest, null, requester, true });
        return result != null && (bool)result.GetType().GetField("Succeeded").GetValue(result);
    }
}
```
