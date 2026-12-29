# DynamicRCS in SPEAR

The first built-in pillar uses the DynamicRCS source and four profile tables from standalone revision `ec6a888208e8593f2b52a7de1143d8e9c88d298c`. The port changes loading, settings, ownership, and the diagnostic window title. Its simulation code is retained.

Build the package from SPEAR.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-package.ps1
```

`dist/SPEAR` contains the SPEAR game DLL, four RCS tables, and Sea Power metadata. The game DLL includes Core, the RCS pillar, and the opt-in Seeker prototype. The local BepInEx development install uses the same DLL and tables in one directory.

The `[RCS] Enabled` entry in `BepInEx/config/com.spear.seapower.cfg` controls registration on startup. Open SPEAR with `Ctrl+Shift+F8` and select **Diagnostics** beside RCS. The built-in overlay polls **Ctrl+Shift+F9** once per press. Physical keyboard acceptance is pending. In a mission with diagnostics enabled, test left and right modifiers with F10 open and closed. Hold F9, release and press again. Expect one open and one close. Repeat with Alt held and with the overlay disabled. Neither should toggle the built-in window. Check the shared button independently. The first bind of each RCS tuning setting uses a matching value from the standalone configuration if available. SPEAR stores its own values under the `RCS.` sections.

Run [the integration case](../../tests/qa/SPEAR-RCS-Integration.json) after staging [the fixture](../../tests/qa/SPEAR-RCS-Integration.ini) in the game's user missions folder. Compare three launch profiles using the same fixture.

| Profile | Expected evidence |
| --- | --- |
| Standalone active and built-in enabled | Standalone loads and SPEAR logs that its own hooks and overlay were skipped. Use the standalone diagnostics as the baseline. |
| Standalone inactive and built-in disabled | SPEAR reports RCS disabled. Neither RCS owner registers hooks. |
| Standalone inactive and built-in enabled | SPEAR loads four bundled tables, registers its own RCS hooks, and opens the RCS diagnostics. Compare the same fixture aircraft against the standalone baseline. |

## External Workshop profiles

The [modder guide](../../../workshop/MODDER_COMPATIBILITY.md) defines file order and matching. The Core tests link the production parser and table resolver. Keep file I/O off the radar evaluation path. Treat loaded band arrays as immutable and copy on override.

For manual QA, use two enabled mods with the same test ID and different values. Reverse their order, start a new mission, and confirm the higher priority mod wins without stale unit IDs. Reload while a pod is mounted and verify its values revert when profiles are disabled. Compare the unit reference and live inspector with curated baselines enabled. Check that a malformed section produces a line-numbered warning while a valid adjacent entry still loads.
