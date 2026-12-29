# SPEAR modder compatibility guide

Keep your normal Sea Power files in your own mod. SPEAR reads them first and can use an optional profile for exceptions. Leave the bundled CSVs and other mods untouched.

## Check the base game files

- Set each radar's `Frequency` to a band the game recognizes, `BeamWidth` to a positive width in degrees, and `RadarType` to the actual in-game role. Copy the spelling and units from a working sensor in your game version.
- Give the clean aircraft appropriate `MinRCS` and `MaxRCS` in square metres. Keep both positive and the minimum at or below the maximum. Avoid counting detachable stores twice. Very low values on stealth aircraft can be preserved by SPEAR unless an external profile explicitly replaces them.
- Include `Bay` or `Internal` in an internal weapon system's name, or supply the game's opening animation or hatch metadata. Keep external racks out of that naming scheme.
- Give external pylon submodels recognizable names such as `wing_pylon_left`. Set `SubmodelsToHide` for each loadout so removed pylons are hidden and mounted pylons remain visible.

## Add a profile

Copy the matching template to the top level of your enabled mod and remove `.template` from its name. Use the section syntax in that pillar's template. For example, the RCS template uses a dot after the type.

| Module | File in your mod |
| --- | --- |
| RCS | `rcs_profiles.ini` |
| CEC | `cec_profiles.ini` |
| EW | `ew_profiles.ini` |
| Radar | `radar_profiles.ini` |
| Seeker | `seeker_profiles.ini` |

For RCS, start with [rcs_profiles.template.ini](rcs_profiles.template.ini). Keep one complete section per new aircraft, store, missile or vessel. Replace the example IDs with the game IDs without the file extension. Use a decimal point, `true` or `false`, and semicolons for comments. Names and keys are case insensitive.

You can override a single value if an exact ID already resolves to a profile. For example, if a lower-priority mod supplies the template's aircraft, the following section changes only its tail multiplier.

```ini
[Aircraft.example_airframe]
TailMultiplier=1.3
```

- The highest-priority enabled mod with a matching rule wins. SPEAR reads `rcs_profiles.ini` first, then the files directly inside `rcs/` in alphabetical order. It ignores `*.template.ini`.
- Within a mod, `MatchMode=Exact` (the default) wins over `Prefix`, then `Contains`. Longer matches win within a mode. The last declaration breaks ties. Use literal text without wildcards. Supply complete fields for a new prefix or substring rule.
- Optional `BandMultiplier.L` and similar keys replace the aircraft's normal factor for that band. Other bands keep their usual factors. SPEAR honors upstream scaling and the frequency-band setting.
- In `[RCS.External]`, both switches default to true. Turn off `AllowExternalOverrides` to protect all IDs matched by bundled rules, including broad matches. Turn off `EnableExternalProfiles` to ignore all external RCS files.

## Verify changes

Open **Ctrl+Shift+F9** or **F10 → SPEAR → RCS Diagnostics**. Select **Reload RCS profiles** after editing files. Check the file and warning counts, then inspect your unit. The first five warnings appear in the overlay. The BepInEx log lists every warning with the file and, for parse errors, line number. A malformed required value skips that section. Fix the reported line and reload.
