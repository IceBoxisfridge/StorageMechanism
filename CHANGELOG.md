# Changelog

## v1.0.4 (2026-12-24)
- **Fix Right-Click Force-Build & Force-Work Orders**:
  - Patched RimWorld 1.7's `GenConstruct.CanGetResources_NewTemp` (`SMConstructAndRightClickPatches.cs`) so blueprints and frames whose materials are stored in the Void Pool show right-click "Prioritize building / delivering" options (and allow autonomous construction).
  - Removed the false `WorkTags.Hauling` block in `Patch_ConstructDeliverFromVault` so pure builders can deliver materials from terminals.
  - Added `Toils_Goto.MoveOffTargetBlueprint` and player-forced continuation (`SM_DeliverConstruction` → remaining trips → `JobDefOf.FinishFrame`) so a single right-click force-build delivers from terminals and completes the building.
  - Aligned forced right-click handling (`Danger.Deadly`, `JobFailReason.Clear()`, forbidden menu reporting, and standby refuel parity) across Construction, Workbenches (`DoBill` + `directWorkbenchSupply`), Refueling, Breakdown Repair, Tending, Patient/Baby Feeding, Core Upgrades, and Mech Mod Bay.
- **Duplicate-Load Protection & Version Sync**: Added `Harmony.HasAnyPatches` double-load guard in `Bootstrap` and synced `StorageMechanismMod.Version` with `About.xml`.
- **Full-Codebase Reliability Pass (34 C# files)**:
  - **Pod Loader Double-Decrement Fix**: Removed duplicate transfer-list decrement in `SMPodLoaderEngine` (vanilla container notifications already decrement once), added rollback restoration and mass-cache refresh.
  - **DMS Mech Storage Reflection Fix**: Added the actual `WhiteGiver` namespace type lookup in `SMMechModSoftBridge` with legacy fallback.
  - **Crafting, Direct-Link & JobDriver Hardening**: Enforced `ingredientSearchRadius` & reachability checks, exact per-drop refund accounting (never scoops pre-existing ground items), full queue restore on Direct-Link rollback, dead-driver claim cleanup, lease-expiry overflow protection, and abort reabsorb leases across construction, tending, feeding, refueling, apparel, and upgrades.
  - **Hopper & Preset Hardening**: Preserved per-hopper custom filters during map-wide sync, fixed KeepStock forbidden-item & overflow edge cases, expanded ranged-hopper exclusion for workbenches/terminal drop cells/3rd-party storage, and preserved explicit empty allowlists & Anomaly book filters.
  - **Ledger, Black Market, Caravan, Orbital Trade & UI**: Fixed ghost self-healer ownership detection, caravan rollback ownership checks, black-market refund reentrancy, nested orbital trade suppression, T6 `∞` display in Global Grid & Telemetry dialogs, `build.ps1` `robocopy ERROR 5` + SHA-256 deploy check, and RimWorld 1.7 `Logs\Player.log` detection in `check.ps1`.

## v1.0.3 (2026-12-23)
- **Fix Crafting Fetch-to-Hopper Loop**: Granted a 60-second anti-reabsorb lease (`GrantReabsorbLease`) to all ingredients dispensed by `JobDriver_SMFetchForBill`, preserved `haulMode`, and coalesced duplicate merged stack entries in `targetQueueB` across both `JobDriver_SMFetchForBill` and `SMDirectLinkChip` so `JobDriver_DoBill` no longer fails pre-toil reservation and bounces ingredients back into hoppers.
- **Fix Intake Hopper ↔ Terminal Sync**: Added `pool.AllowsIntake(item)` enforcement to `SMHopperHaulGuard.AllowsHaulItem`, patched `Building_Storage.Accepts(Thing)` via `Patch_HopperAcceptsGuard`, and automatically synced all map hoppers' `StorageSettings` whenever the Terminal's Map-Wide Intake Filter is applied or a new hopper is built.
- **Repo Cleanup**: Consolidated internal dev tools, specs, logs, and scratch artifacts into `_dev/`.

## v1.0.2 (2026-12-22)
- **Complete DLC & Optional-Mod Auto-Sealing**: Added centralized `SMFeatureGate` and XML `MayRequire` / `MayRequireAnyOf` guards across Odyssey, Biotech, Royalty, Ideology, Anomaly, DMS/Exosuit, Vehicle Framework/VVE, VFE Factories/PipeSystem, CeleTech, Pick Up And Haul, VoidVault, Reel's Turret Pipeline, and Combat Extended so inactive DLC/mod features are cleanly sealed with zero errors.
- **Cover Art & Documentation**: Added DMS-styled 16:9 `About/Preview.png`, schematic diagrams, scrapped-rack markers in `docs/images/03_TextureGallery.png`, bilingual Steam/GitHub guides, and Harmony Workshop dependency.

## v1.0.1 (2026-12-22)
- **DMS Texture Overhaul**: Redesigned all 92 textures (35 building bases, 35 `_light.png` breathing glow masks, 22 UI icons) in Dead Man's Switch industrial-military style, plus Steam Workshop `About/Preview.png`.
- **6-Tier Single-Core Progression (`512 → ∞`)**: Removed cluttered storage racks from the build menu (old saves remain compatible), kept T1 `SM_ProtoCore` as the sole buildable core, and added in-place upgrades up to T5 `SM_HorizonCore` (250,000 slots) and T6 `SM_EternityCore` (∞ infinite capacity).
- **Default Intake Filter Preset & UI Polish**: Added customizable map-wide intake filter (`Dialog_SMStorageFilter`) with one-click Save/Load Preset (`Presets/DefaultIntakeFilter.xml`), plus layout, sorting, search-clear, and infinite-capacity `∞` display improvements across all dialogs.
- **Refuel Standing Bug Fix**: Fixed vanilla `RefuelWorkGiverUtility.RefuelJob` returning an invalid `targetB` when ground fuel is absent, eliminating the 250-tick colonist standing loop.
- **3-Model Security & Reliability Audit Fixes**: Fixed T6 black-market capacity overflow, black-market purchase reentrancy, self-healer authoritative-owner ordering, bill dispense `try/finally` staging cleanup, ground withdrawal post-commit isolation, unique-item pre-split protection, VE vehicle refuel rollback, and trilingual wording parity.

## v1.0.0 (2026-12-22)
- Initial full-feature release (S0–S36): D0 two-phase atomic ledger, 4-tier cores, terminals, hoppers, gravship bulkheads & blackbox pods, ammo pylons, decoy core, EMP shielding & supercapacitors, autonomic/nutrition/direct-link chips, mech modification bay, telemetry & forecasting, cross-map void grid & supply crates, pod/caravan instant loading, night black market, milestones & skins, frozen `StorageMechanismAPI` v1.0.0, one-line XML endpoint, and compatibility bridges for VE Vehicles/Factories, CeleTech, Pick Up And Haul, and Biotech Gene Assembler.
