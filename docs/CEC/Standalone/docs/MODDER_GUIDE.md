# Sea Power CEC (`CecMod`) — External Modder Profile Guide (`v0.9.7+`)

`CecMod` supports **external modder CEC profiles** with **zero DLL dependency** and **zero vanilla INI overrides**. If your Workshop or local mod adds custom ships, aircraft, land SAM batteries, radars, or missiles, you can drop a plain-text `cec_profiles.ini` (or `cec/*.ini` files) into your mod folder so `CecMod` automatically recognizes your units with authentic networked warfare capabilities.

If a player does not have `CecMod` installed, *Sea Power* simply ignores those files.

> **Quick Links**
> - **Interactive Profile Builder & Template Download**: [https://lynhan4530.github.io/CEC_mod/#modders](https://lynhan4530.github.io/CEC_mod/#modders)
> - **Blank Starter Template** (copy & rename to `cec_profiles.ini`): [`cec_profiles.template.ini`](cec_profiles.template.ini) (also bundled directly in the Steam Workshop mod folder)
> - **Worked Examples**: [`cec_profiles.example.ini`](cec_profiles.example.ini)

---

## 1. Where to Put Your Profile Files

Place profile files in your mod's root directory (next to `_info.ini`):

- `<ModRoot>/cec_profiles.ini` — single profile file (loaded first for your mod)
- `<ModRoot>/cec/*.ini` — optional modular split files (e.g., `cec/ships.ini`, `cec/aircraft.ini`, `cec/radars.ini`, `cec/missiles.ini`), loaded in case-insensitive alphabetical order after `cec_profiles.ini`

> **Tip for Mission Makers & Local Testing:** `Sea Power_Data/StreamingAssets/user/` is an enabled layer at the top of *Sea Power*'s directory stack, so you can also place a local `user/cec_profiles.ini` or `user/cec/*.ini` for quick testing without creating a separate mod folder.

---

## 2. Mod Manager Priority Order & Built-In Protection

### Priority Order (Matches *Sea Power* `FileManager`)
`CecMod` scans only **enabled (checked)** directories in *Sea Power*'s Mod Manager (`FileManager.Instance.Directories`, excluding base `original/`):

1. **Top of Mod Manager list = Highest Priority** (`user` > `Mod 1` > `Mod 2` > ... > `Mod N`).
2. If two enabled mods define the same custom entity ID, the **higher-priority mod wins**.
3. Within a single mod, `cec_profiles.ini` loads first, followed by `cec/*.ini` sorted alphabetically (later files override earlier files within the same mod).
4. Profiles automatically refresh whenever *Sea Power* calls `FileManager.RefreshSearchDirectories()` (startup, Mod Manager Apply, or MissionBundle mount).

### Built-In Verified Database Protection
By default, `CecMod`'s verified built-in database (780 platforms, 545 radars, 392 missiles) is **protected** so external mods cannot accidentally downgrade or alter verified real-world units:

- Config file: `BepInEx/config/com.cecmod.seapower.cfg` (`[ExternalProfiles]` section)
  - `EnableExternalProfiles = true` *(default `true`)* — Enables or disables scanning external mod folders.
  - `AllowExternalOverrides = false` *(default `false`)* — When `false`, external profiles targeting an already built-in entity ID are skipped with a warning in `BepInEx/LogOutput.log` and the F10 overlay. Players who explicitly want a rebalance/alternate-history mod to override built-in entries can set `AllowExternalOverrides = true` and click **Reload External Profiles** in-game.

---

## 3. INI Format & Entity IDs

Each section header uses the format `[<Type>:<EntityId>]`:

| Section Header | Where `<EntityId>` Comes From in *Sea Power* |
|---|---|
| `[Platform:<id>]` | Unit INI filename without `.ini` (`ObjectBase._obp._objectIniName`, e.g., `my_ddg_flight_iv`, `my_f35d`) |
| `[Radar:<id>]` | Sensor section/system name (`SensorSystemRadar._systemName`, e.g., `MY_SPY-8_AESA`, `MY_SPG-62_CW`) |
| `[Missile:<id>]` | Ammunition INI filename without `.ini` (`AmmunitionParameters._ammunitionFileName`, e.g., `my_sm6_blk2`) |

### Syntax & Tolerance
- **Encoding**: UTF-8 with or without BOM (`\uFEFF` is stripped automatically).
- **Comments**: Full-line or inline comments starting with `;`, `#`, or `//`. Single slashes inside names like `AN/SPY-6(V)1` or `H/LJG-346A` are preserved. Wrap values containing `#`, `;`, or `//` in double quotes (`DisplayName = "DDG #1 // Test"`).
- **Case-Insensitive**: Entity IDs, section types, keys, booleans (`true`/`false`, `yes`/`no`, `1`/`0`, `on`/`off`), and enum names are case-insensitive.
- **`(P2027)` Normalization**: Trailing ` (P2027)` suffixes are normalized automatically to match `CecCapability.NormalizeRadarKey`.
- **Resilient Parsing**: Unknown keys or malformed lines log a clear warning with filename and line number without aborting the rest of your file.

---

## 4. Section Reference

### `[Platform:<id>]`
Defines a ship, aircraft, helicopter, or land SAM/radar vehicle.

| Key | Type | Default (no `CopyFrom`) | Description |
|---|---|---|---|
| `CopyFrom` | Entity ID | *(none)* | Inherit all unspecified fields from a built-in or external `[Platform:...]` profile. |
| `DisplayName` | String | `<id>` | Human-readable name (defaults to own `<id>`, never inherited from `CopyFrom`). |
| `CecTier` | `CecTier` | `Tier3` | Platform qualification tier (`Tier0`, `Tier1`, `Tier2`, `Tier3`). |
| `Datalinks` | List of `DatalinkStandard` | `None` | Comma-, pipe-, or `+`-separated list of datalink standards carried by the platform. |
| `SarhIllumFamily` | `SarhIllumFamily` | `None` | Primary physical SARH/TVM illumination family aboard the platform. |
| `IsGateway` | Bool | `false` | `true` for airborne stealth MADL/IFDL-to-CEC/Link 16 gateways (e.g., E-2D, F/A-18E/F Blk III). |

### `[Radar:<id>]`
Defines a shipboard, land, airborne, AWACS, synthetic datalink, or CW illuminator sensor.

| Key | Type | Default (no `CopyFrom`) | Description |
|---|---|---|---|
| `CopyFrom` | Entity ID | *(none)* | Inherit unspecified fields from a built-in or external `[Radar:...]` profile. |
| `DisplayName` | String | `<id>` | Human-readable name. |
| `CecTier` | `CecTier` | `Tier3` | Sensor tier (`Tier0`, `Tier1`, `Tier2`, `Tier3`). |
| `Datalinks` | List of `DatalinkStandard` | `None` | Datalink standard(s) associated with this radar/combat system. |
| `SarhIllumFamily` | `SarhIllumFamily` | `None` | SARH/TVM illumination waveform family (physical illuminators / ICWI MFRs only — **never AWACS**). |
| `IsAwacs` | Bool | `false` | `true` for AEW&C / AWACS airborne surveillance radars (32-channel expansion, non-SARH guidance only). |
| `IsSyntheticDatalink` | Bool | `false` | `true` for invisible datalink carrier proxy sensors (e.g., `eu_AEGIS_BL9`-style mid-course carriers). |
| `IsPureCwIlluminator` | Bool | `false` | `true` for dedicated CW illuminator dishes (e.g., SPG-62, STIR, CEAMOUNT). |
| `IsMfr` | Bool | `false` | `true` for phased-array multi-function radars (enables 32-channel mid-course expansion). |

### `[Missile:<id>]`
Defines an AAW, AShM, ARM, or command-guided munition.

| Key | Type | Default (no `CopyFrom`) | Description |
|---|---|---|---|
| `CopyFrom` | Entity ID | *(none)* | Inherit unspecified fields from a built-in or external `[Missile:...]` profile. |
| `DisplayName` | String | `<id>` | Human-readable name. |
| `CecTier` | `CecTier` | `Tier3` | Munition tier (`Tier0`, `Tier1`, `Tier2`, `Tier3`). |
| `GuidanceFamily` | `GuidanceFamily` | `Unknown` | Seeker/guidance architecture (`ARH`, `SARH`, `TVM`, `Command`, `IR`, `ARM`, `Other`). |
| `AllowLaunchOnRemote` | Bool | Auto (`Tier1` & ARH/IR/ARM/Command) | Permits blind OTH/EMCON Launch-on-Remote via Tier 1 cooperator. Clamped `false` for Tier 0/2/3 and SARH/TVM. |
| `AllowMidCourseHandoff` | Bool | Auto (`Tier1` or `Tier2`) | Permits mid-course datalink handoff / rescue. Clamped `false` for Tier 0/3. |
| `RequiredSarhFamily` | `SarhIllumFamily` | `None` | Required terminal CW/TVM illuminator family for `SARH` or `TVM` missiles (enables Forward Pass & Own-Ship Terminal LOR on Tier 1 shooters). |

---

## 5. Valid Enum Values & Shorthand Aliases

### `CecTier`
- `Tier1` *(aliases: `1`, `T1`, `CEC`)* — Full CEC / NIFC-CA / JSIDLS ("A-Shoot-B-Guide")
- `Tier2` *(aliases: `2`, `T2`, `Midcourse`)* — Mid-course cooperative handoff / rescue (local lock required to launch)
- `Tier3` *(aliases: `3`, `T3`, `Local`, `Legacy`)* — Cold War / local FCR guidance only (track relay only)
- `Tier0` *(aliases: `0`, `T0`, `Standalone`, `None`)* — Standalone, no datalink

### `DatalinkStandard` (combine with `,`, `|`, or `+`)
- `Usg2Cec` *(aliases: `CEC`, `USG-2`, `USG-3`, `NIFC-CA`)* — US/Allied USG-2/3 CEC
- `Ttnt` — Tactical Targeting Network Technology
- `Link16` *(aliases: `Link-16`, `L16`, `MIDS`, `JTIDS`, `TADIL-J`, `MeteorDL`)* — NATO/Allied Link 16
- `Link11` *(aliases: `Link-11`, `L11`, `TADIL-A`)* — Cold War Link 11
- `Ifdl` — F-22 Intra-Flight Data Link (intra-flight stealth isolation)
- `Madl` — F-35 Multifunction Advanced Data Link (intra-flight stealth isolation + gateway bridge)
- `Jsidls` — PLA/PLAN Joint Service Integrated Data Link System
- `Hn900` *(aliases: `HN-900`, `DataLink4`)* — PLAN HN-900
- `RuFortTvm` *(aliases: `Fort-TVM`, `Fort`)* — Soviet/Russian Naval Fort-TVM
- `Tks2Apd518` *(aliases: `TKS-2`, `APD-518`, `Shmel`, `S-111`)* — Russian Air datalink
- `RuNavalTactical` *(aliases: `RuNaval`, `RuC4I`)* — Russian legacy naval C4I (Tier 3 track relay)
- `SatcomUplink` *(aliases: `SATCOM`)* — Dedicated SATCOM uplink (global OTH reach; do **not** assign to passive GPS weapon helpers)
- `None` — No datalink

### `SarhIllumFamily`
- `None`
- `UsNatoXBandCw` *(aliases: `XBandCw`, `UsNato`, `NatoCw`, `SPG-62`)*
- `RuFortTvm` *(aliases: `FortTvm`, `Fort`)*
- `RuShtilCw` *(aliases: `ShtilCw`, `Shtil`)*
- `PlanHhq9` *(aliases: `Hhq9`, `HQ-9`)*
- `PlanHhq16` *(aliases: `Hhq16`, `HQ-16`)*
- `RuZaslonPesa` *(aliases: `ZaslonPesa`, `Zaslon`)*

### `GuidanceFamily`
- `ARH` *(aliases: `Active`, `ActiveRadar`)*
- `SARH` *(aliases: `SemiActive`, `SemiActiveRadar`)*
- `TVM` *(alias: `TrackViaMissile`)*
- `Command` *(aliases: `RadioCommand`, `Cmd`)*
- `IR` *(alias: `Infrared`)*
- `ARM` *(alias: `AntiRadiation`)*
- `Other`
- `Unknown`

---

## 6. `CopyFrom=` Inheritance & Safety Guards

Use `CopyFrom=<ExistingEntityId>` to inherit from any **built-in `CecMod` entry** or any **external profile of the same type** (even across mods or forward-referenced in the same file):

```ini
[Platform:my_burke_flight_iv]
CopyFrom = usn_ddg_burke_f2a_079
DisplayName = Arleigh Burke Flight IV (Custom)
```

> **Note when upgrading a copied Tier 2/3 missile to Tier 1:** `CopyFrom` inherits the parent's `AllowLaunchOnRemote` and `AllowMidCourseHandoff` values, so explicitly add `AllowLaunchOnRemote = true` and `AllowMidCourseHandoff = true` when promoting a copied Tier 2/3 ARH missile to Tier 1.

**Built-In Safety Guards:**
- **Cycle Protection**: Self-references (`A -> A`), mutual loops (`A -> B -> A`), multi-node loops, and chains deeper than 16 hops are detected, logged as warnings, and safely skipped (falling back to `Default Tier 3`).
- **Missing Target Protection**: If a `CopyFrom` ID does not exist in either external profiles or built-in `CecDataTables`, the broken section is skipped with a warning so it cannot produce a half-configured profile.

---

## 7. Real-World Doctrinal Sanity Clamping

To preserve real-world realism across the ecosystem, `CecMod` automatically clamps physically impossible or doctrinally invalid combinations and reports each clamp as a warning in the log and F10 overlay:

| Rule | Clamped Behavior |
|---|---|
| **No AWACS CW SARH** | If `IsAwacs = true`, forces `IsPureCwIlluminator = false` and `SarhIllumFamily = None`. |
| **Synthetic Datalink Carrier** | If `IsSyntheticDatalink = true`, forces `IsAwacs = false`, `IsPureCwIlluminator = false`, `SarhIllumFamily = None`. |
| **Pure CW vs. MFR** | If `IsPureCwIlluminator = true`, forces `IsMfr = false`. |
| **Tier 0 Platforms & Radars** | Forces `Datalinks = None` (and `IsGateway = false` on platforms). |
| **Tier 3 Legacy Gateways** | If `CecTier = Tier3` on a platform, forces `IsGateway = false`. |
| **Tier 0 / Tier 3 Missiles** | Forces `AllowLaunchOnRemote = false` and `AllowMidCourseHandoff = false`. |
| **Tier 2 Missiles** | Forces `AllowLaunchOnRemote = false` (`AllowMidCourseHandoff` remains permitted; Tier 2 SARH Forward Pass / Own-Ship Terminal LOR is controlled via `RequiredSarhFamily`). |
| **SARH / TVM Missiles** | Forces blind `AllowLaunchOnRemote = false` (must use Forward Pass or Own-Ship Terminal LOR via `RequiredSarhFamily`). |
| **Non-SARH/TVM Missiles** | If `GuidanceFamily` is `ARH`/`IR`/`ARM`/`Command`/`Other`, forces `RequiredSarhFamily = None`. |

---

## 8. Debugging & Live Hot-Reload In-Game

1. Launch a mission containing your custom unit and press **`Alt + F10`** or **`Ctrl + F10`** (or click **`CEC`** on the F10 Developer Toolbar) to open **`CecDebugOverlay`**.
2. Check the **External Profiles** summary at the top of the window:
   - Shows loaded counts (`Platforms / Radars / Missiles`), file count, `Built-ins: Protected` / `Allowed`, and any **External Load Warnings** (typos, blocked overrides, missing `CopyFrom`, or doctrinal clamps).
3. Select your unit and verify **Profile Source** shows **`External: <YourModName>`** (cyan) rather than `Default Tier 3` (orange).
   - Consort, Radar Profiles, and selected Ammo also display their source tags.
4. Edit your `cec_profiles.ini` (or `com.cecmod.seapower.cfg`) on disk and click **`Reload External Profiles`** in the overlay to immediately reload without restarting *Sea Power*.

See [cec_profiles.example.ini](cec_profiles.example.ini) for a complete, copy-pasteable template.
