# Changelog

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
