# Compass Call C2 Attack

## Player controls

Select a friendly aircraft with a C2-capable profile and a noise jammer. Open **Radio Routine → Electronic Warfare → EA MISSION MODE**, above Pod Strategy. Choose a mode and give the usual offensive jam order. A mode choice alone does not start transmission. Manual selections take priority over AI changes for that unit.

| Mode | C2 effect | Radar EA | Map outline and fill |
| --- | ---: | ---: | --- |
| C2 Attack | 100% | 0% | Amber and violet |
| Hybrid | 65% | 65% | Teal and amber |
| Radar EA | 0% | 100% | Standard EW colors |

Each percentage scales a separate gameplay effect. Surge colors take priority. **Alt+E** toggles the map overlay. The status line counts hostile units affected by this transmitter, including how many reached Severe. Several transmitters can contribute to the same unit. The global total counts that unit once.

On the receiving side, **Incoming Spectrum Picture** shows a C2 badge only while disrupted. Hover for the orient and acquisition penalties and the local plot and deconfliction rules. The ordinary radar jamming assessment and Datalink / CEC row remain separate.

Open **F10 → SPEAR → EW → Diagnostics** or **Ctrl+Shift+F12** to check active jammers, disrupted and isolated units, blocked off-board AI targets, delayed AI launches and deferred alerts. The last three count intervention events. The external profile area shows file and entry counts, clamps, blocked overrides and warnings. **Reload External Profiles** refreshes the tables. The switches are stored under `[EW]` in `BepInEx/config/com.spear.seapower.cfg`.

| Setting | Default | Effect |
| --- | --- | --- |
| EnableC2Attack | true | Enables mission modes and disruption. Turning it off restores Radar EA. |
| EnableExternalEwProfiles | true | Reads INI files from checked mods. |
| AllowExternalEwOverrides | false | Permits INI replacement of built-in ECM and ESM keys. |

## Simulation rules

All quantities below are game balance estimates. The [math](../../../src/SPEAR.EW/Physics/C2AttackMath.cs) and [mission state](../../../src/SPEAR.EW/State/EwC2AttackManager.cs) use mission time. Pausing freezes evaluation. Every half second, each active logical jammer contributes once to each eligible hostile within its face range, horizon and terrain line of sight. The strongest weighted band, beam angle, available power, crew, link tier and simulated CEC health determine each contribution. Loads add before classification. Explicit SATCOM profiles cap at 0.74. When CEC provides no link flags, native tiers 0–1 use legacy resistance, 2–4 tactical and 5 directional.

| Load | Level | Additional effects |
| --- | --- | --- |
| Below 0.35 | None | No C2 penalty |
| 0.35 to below 0.75 | Light | Slower orientation and acquisition |
| 0.75 to below 1.20 | Heavy | One fewer orient slot; remote orientation, datalink-source broadcasting and target deconfliction blocked |
| 1.20 or higher | Severe | Half the orient slots rounded up, local plot only when orientation is active, and AI off-board/taskforce-cued targeting stripped (must see target on own local sensors) |

1. **Reaction time** follows the game's per-unit difficulty setting. Positive delays scale up to 2.50× for orient and 1.85× for acquisition. Automatic mounts cap at 1.15×. A positive slot limit stays at least one. Severe is counted as isolated even if difficulty suppresses the reaction-time effects.
2. **Communications** uses the existing datalink simulation. C2 Attack favors VHF, UHF, L and S bands even without active radars. Hybrid blends radar and C2 priorities. Extra C2 and Hybrid beams select only hostile contacts in the taskforce's local plot. Active radar seekers that have gone autonomous leave uplink evaluation. Pure C2 removes offensive and universal radar screening and escort cover. Separate defensive equipment remains available.
3. **Counter-ARM** adds 2–8 mission seconds to affected reaction and blink handoff timers. Heavy or Severe on either endpoint interrupts remote land-site coordination beyond the 5 nmi hardwired allowance.
4. **AI** delays CAP and strike checks independently by 20 seconds at Heavy or 45 at Severe. Severe also strips off-board contacts (any contact absent from the unit's own `PlottingTable.LocalVehicles`) out of `AI._possibleTargetsWithPriorities` (preserving explicit player manual attack orders) and clears `_taskforceCuedMissileTargets`, forcing isolated AI units to engage only targets detected by their own sensors. Severe may defer sensor activation during a taskforce alert for 15–30 seconds. An identified inbound weapon or relief from Severe releases the delay early. EMCON, destruction and Counter-ARM suppression still apply. Every 20 seconds an AI C2 jammer checks for another friendly aircraft within 40 nmi of its assigned air-defense target. It uses Hybrid when one is nearby and C2 Attack otherwise.

## Mod profiles

Place `ew_profiles.ini` at the checked mod root or use `ew/*.ini`. Files ending in `.template.ini` are skipped. The loader applies lower-priority directories first, then higher-priority ones. Within a directory the root file comes first, followed by the folder files in case-insensitive name order. Later entries replace earlier external keys. Built-in protection applies to normalized receiver names too. Reload restores built-in snapshots, applies enabled files, then replays C# registrations.

Use the actual ECM system names, ESM system names and airframe INI ID. Section names, keys and enum names ignore case. Use invariant decimals. Semicolon and hash introduce comments anywhere on a line. This example assumes four existing ECM systems on the aircraft. The profile supplies metadata only. The content mod still defines each face's power, gain, bands and range.

```ini
[ECM:port]
CopyFrom=AN/ALQ-249
Architecture=MultiBeamAESA
SimultaneousBands=3
DefaultCoverRangeNm=12
PowerSource=AirborneInternalGen
Capabilities=C2Attack
DefaultEaMode=C2Attack
C2PowerScale=1
ArrayGroup=CompassCallBL3
SectorDeg=-150,-30

[ECM:starboard]
CopyFrom=port
SectorDeg=30,150

[ECM:nose]
CopyFrom=port
SectorDeg=-30,30

[ECM:tail]
CopyFrom=port
SectorDeg=150,-150

[ESM:usaf_ea37b_bl3_esm]
Tier=Wideband

[Airframe:usaf_ea37b]
BusClass=HeavyApuBus
Capabilities=C2Attack
DefaultEaMode=C2Attack
```

- **ArrayGroup** groups slots on one host. The first active tasked slot supplies aim. The first operational face covering the bearing supplies the parameters. A group consumes one pod position and cannot split a second face off as a separate pod. (On surface/land hosts with component damage models, a damaged face leaves a gap where no other face covers that bearing; aircraft in *Sea Power* have no per-sensor component damage model.)
- **SectorDeg** uses nose 0°, starboard +90°, port −90° and tail ±180°. The tail above also accepts `150,210`. Boundaries are inclusive. Mount order resolves overlaps. A span must exceed 0.1° and be at most 360°. An invalid sector warns and removes the sector restriction. An ungrouped system can also have a sector.
- **CopyFrom** names a built-in or an already applied ECM entry. Missing parents skip that section with a warning. Bands clamp to 1–4, cover to 0–20 nmi and C2PowerScale to 0.5–1.5. Capabilities accepts comma-separated flags. Hybrid and C2Attack require the C2Attack flag in the resulting profile or revert to RadarEa. Receiver tiers are Analog, EarlyDigital and Wideband.
- A capable airframe sets the default before the first capable mounted ECM. Known Compass Call IDs have a C2 Attack fallback. See [profile types](../../../src/SPEAR.EW/Data/EwTypes.cs) for the enum names.

## Public C# bridge

Reference `SPEAR.Game.dll` and use [DynamicEwMod.Data.EwCapabilityBridge](../../../src/SPEAR.EW/Data/EwCapabilityBridge.cs) on the game thread. The INI switches govern file input. Code registrations have their own explicit `allowOverride` argument, default false. Register after EW initialization for immediate built-in protection feedback.

```csharp
using DynamicEwMod.Data;

var profile = new EcmEwProfile(EcmArchitecture.MultiBeamAESA, 3, 12f,
    JammerPowerSource.AirborneInternalGen, EcmCapabilities.C2Attack,
    AirborneEaMode.C2Attack, 1f, "CompassCallBL3", true, -150f, -30f);
bool added = EwCapabilityBridge.RegisterEcmProfile("example_port", profile);
bool receiver = EwCapabilityBridge.RegisterEsmReceiverTier("example_esm", "Wideband");
EwCapabilityBridge.RegisterAirframeProfile("example_airframe",
    new AirframeEwProfile(AirframeEwBusClass.HeavyApuBus,
        EcmCapabilities.C2Attack, AirborneEaMode.C2Attack));
```

Query `TryGetEcmProfile(systemName, out profile)` or `HasC2AttackCapability(systemName, platformName)`. Pass the live unit's integer UniqueID to `GetUnitC2DisruptionLoad`, `GetUnitEaMode` and `SetUnitEaMode`. A successful set counts as manual. With no runtime attached, these return zero, RadarEa and false respectively.

## Verification

[EW checks 54–57](../../../tests/SPEAR.EW.Tests/Program.cs) cover math, sectors, receiver aliases, allocation measurement, parsing, override protection and registration replay. Gameplay acceptance is separate. Check a four-face aircraft with a silent hostile contact, turn through each sector (confirming active face and range/power difference in F10), and compare the displayed counts and band bars across all three modes. Confirm the receiving badge clears when emissions stop, the mode survives a profile reload, and disabling C2 restores ordinary radar behavior.

## Planned expansion — additional C2 / standoff EW airframes

SPEAR can enable C2 Attack for third-party Workshop EW aircraft entirely from its own built-in tables (`ecm_system_profiles.csv`, `esm_system_profiles.csv`, and `EwTableDatabase.cs`) with zero edits to Workshop files whenever the aircraft already mounts an offensive ECM covering `VHF`/`UHF`/`L`/`S`:

- **PLAAF `Y-9LG` / `Y-9G` (Workshop `3775128499`, `plaaf_y-9lg.ini`):** Mounts offensive `RKZ-1000_ECM` (`Frequencies=All`, `95 kW`, `Gain=8`, `1000 km`, `30°`) and `RKL-500A_OTH_ESM` (`Y-9DZ` / `Y-9JZ` in the same pack carry only defensive `RKZ-500_ECM`). Safe to add directly as built-in `C2Attack` + `MultiBeamAESA` + `HeavyApuBus` + `Wideband` ESM profiles.
- **JASDF `EC-2` (Workshop `3813033771`, `jasdf_ec-2.ini`):** Mounts offensive `J/ALQ-5` (`Frequencies=All`, `40 kW`, `Gain=5`, `450 km`, `30°`, `CommsJam=True`) and `EC-2_ESM` (`Wideband`), and ships its own obfuscated Keel plugin `EC2CommsJamming.dll` (`EC-2 Communications Jamming`) which hooks `PlottingTable`, `ReactionTime`, and `AI` unconditionally whenever `J/ALQ-5` jams. Planned integration: add `J/ALQ-5` / `EC-2_ESM` / `jasdf_ec-2` built-in profiles plus a `ModCompat` check for `EC2CommsJamming` — yield `J/ALQ-5` C2 Attack while `EC2CommsJamming.dll` is loaded (preventing double-stacking and `Radar EA` mode desync), and automatically enable SPEAR C2 Attack when the player disables `EC-2 Communications Jamming` in Keel (`DisabledPlugins`) or runs without that DLL.
- **Other dedicated C2/standoff EW airframes (`EC-130H`, `Il-22PP`, `Y-8G`, etc.):** Add built-in mappings on the same pattern as Workshop packs appear.
