# Getting Started with SPEAR

## Installation

1. Install prerequisites in *Sea Power*: **BepInEx 5.4.x**, **Harmony 2.2**, and **Keel**.
2. Close *Sea Power* completely.
3. Copy the built `dist/SPEAR` folder into `Sea Power_Data/StreamingAssets/SPEAR`.
4. Enable **SPEAR** in the in-game mod manager and restart the game.

## Using Standalone Mods Alongside SPEAR

- **Recommended:** Disable standalone *SP_DynamicRCS*, *DynamicIR*, *CEC_mod*, and *DynamicEW* so SPEAR runs all four systems together.
- **Mixed mode:** If any standalone mod is active, SPEAR detects it at startup and yields that pillar to the standalone mod.
- Always **restart the game** after changing mod enablement or load order.

## Settings & Diagnostics

- **Config file:** `BepInEx/config/com.spear.seapower.cfg` (first-run values can be seeded from matching standalone configs).
- **In-game menu:** Press **F10 → SPEAR** (or **Ctrl+Shift+F8**) to check which pillars are active, inspect ownership, or open **Diagnostics**.

## Compatibility Note

Existing Stage 1 *ExtendedGuidance* bridges remain intact, but new SPEAR features and upcoming Stage 2/3 modules do not support cross-mod compatibility with *ExtendedGuidance*.
