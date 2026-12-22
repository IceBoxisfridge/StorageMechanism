# 储能机关 The Storage Mechanism

![Preview](About/Preview.png)

> **RimWorld 1.7** — Dead Man's Switch (失能机关) styled void storage, tactical logistics, autonomic life-support chips, and mech modification system built on a **D0 two-phase atomic ledger** (zero-loss, zero-duplication).

## Highlights

- **D0 Two-Phase Atomic Ledger**: Every deposit, withdrawal, upgrade, trade, and cross-map transfer uses `Prepare → Commit / Rollback` with persistent staging, localized Cryo Vault freezing on destruction, and 4-stage ghost self-healing.
- **6-Tier Single-Core Progression (`512 → ∞`)**: Start with a single `SM_ProtoCore` (512 slots) and upgrade in-place without power interruption or item loss through `SM_ArrayCore` (2,500) → `SM_PhaseMatrix` (12,000) → `SM_Singularity` (60,000) → `SM_HorizonCore` (250,000) → **`SM_EternityCore` (∞ Infinite Capacity)**.
- **Full Base & Gravship Logistics**: Standing / Wall / 10W Floor terminals, smart intake hoppers with map-wide customizable intake presets, zero-beacon orbital trading, gravship airtight bulkheads (`SM_GravWall` / `SM_GravPort`) & crash-proof Blackbox Pods, ammo pylons, decoy cores, EMP shielding & solar-flare supercapacitors.
- **Autonomic Chips & Mech Mod Bay**: Autonomic Life, Nutrition, and Direct-Link chips with per-group policy controls; `SM_MechModBay` with atomic single-frame mech/exosuit refitting and DMS/Exosuit soft-reflection bridge.
- **Late-Game Telemetry, Cross-Map Grid & Black Market**: Daily/quarterly line charts with depletion forecasting, Stage IV cross-map void grid & power-free tactical supply crates, pod/caravan instant loading, night-only black market radio, milestones & visual skins.
- **Developer API & One-Line XML Endpoint**: Frozen `StorageMechanismAPI` v1.0.0 + `CompProperties_SMStorageEndpoint` + standalone `StorageMechanism_ExampleAddon/` mod package.
- **Broad Mod Compatibility (Zero Hard Dependencies)**: Vanilla Vehicles Expanded, VFE Factories, CeleTech Automation Hub, Pick Up And Haul, Biotech Gene Assembler, and strictly isolated Combat Extended support.
- **Full Trilingual Localization**: English, Simplified Chinese (`ChineseSimplified`), and Traditional Chinese (`ChineseTraditional`).

## Texture Showcase

![All 92 DMS-Styled Textures](docs/StorageMechanism-Textures.png)

## Building from Source

```powershell
# Compile & deploy to RimWorld\Mods\StorageMechanism
powershell -ExecutionPolicy Bypass -File build.ps1

# Run automated static, localization, XML, and Harmony checks
powershell -ExecutionPolicy Bypass -File check.ps1 -Strict
```
