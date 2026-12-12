# Sea Power CEC (`CecMod`)

Real-world **Cooperative Engagement Capability (CEC)**, **Launch-on-Remote (LOR)**, **Forward Pass SARH**, and **10×10 Datalink Compatibility Matrix** for *Sea Power: Naval Combat in the Missile Age* — with **zero `.ini` file overrides** and seamless support for both **Vanilla Sea Power** and **ExtendedGuidance**.

- **Steam Workshop**: [Cooperative Engagement Capability (CEC)](https://steamcommunity.com/sharedfiles/filedetails/?id=3835062590)
- **Interactive Unit Database, 10×10 Matrix & Modder Profile Builder**: [https://lynhan4530.github.io/CEC_mod/](https://lynhan4530.github.io/CEC_mod/)
- **Modder Onboarding Guide**: [docs/MODDER_GUIDE.md](docs/MODDER_GUIDE.md)
- **Blank Starter Template**: [docs/cec_profiles.template.ini](docs/cec_profiles.template.ini) (and worked examples in [docs/cec_profiles.example.ini](docs/cec_profiles.example.ini))

---

## For Mod Authors: Add CEC Support to Your Mod (No Coding Required)

As of **`v0.9.7`**, any *Sea Power* mod author can make custom ships, aircraft, SAM batteries, radars, and missiles work natively with **Sea Power CEC** — with **zero C# code and zero DLL dependency**.

### 3-Step Quick Start

1. **Copy the starter template** ([docs/cec_profiles.template.ini](docs/cec_profiles.template.ini), also bundled inside the Steam Workshop mod folder) into your mod's root directory and rename it to:
   ```text
   <YourModRoot>/cec_profiles.ini
   ```
   *(Or split profiles across multiple files in `<YourModRoot>/cec/*.ini`.)*
2. **Define your units, radars, or missiles** — the fastest way is inheriting from any of the 1,749 verified built-in profiles via `CopyFrom=`:
   ```ini
   [Platform:my_mod_ddg_flight_iv]
   CopyFrom = usn_ddg_burke_f2a_079
   DisplayName = My Custom DDG Flight IV

   [Radar:MY_SPY_AESA]
   CopyFrom = eu_SPY-1D(V)
   DisplayName = My Custom SPY AESA

   [Missile:my_mod_sm6_custom]
   CopyFrom = usn_rim-174a
   DisplayName = My Custom SM-6
   ```
   Or generate ready-to-paste INI blocks using the **[Interactive Profile Builder](https://lynhan4530.github.io/CEC_mod/#modders)** (with searchable built-in IDs for `CopyFrom=`).
3. **Verify live in-game**:
   - Launch *Sea Power* with your mod + `Sea Power CEC` enabled.
   - Press **`Alt + F10`** or **`Ctrl + F10`** (or click **`CEC`** on the F10 Developer Menu) and check:
     - **`Profile Source: External: <YourMod>`** on your shooter, radars, consorts, and missiles.
     - **`External Load Warnings`** for any typos, `CopyFrom=` issues, or real-world doctrinal clamps.
     - Edit your `.ini` file on disk and click **`Reload External Profiles`** to test changes immediately without restarting *Sea Power*.

See [docs/MODDER_GUIDE.md](docs/MODDER_GUIDE.md) for the complete schema, enum list, Mod Manager priority rules, real-world doctrinal guardrails, and BepInEx configuration (`AllowExternalOverrides = false` protects verified built-in profiles by default).

---

## Core Capabilities

- **4-Tier Real-World Qualification Engine**:
  - **Tier 1 (Full CEC / "A-Shoot-B-Guide")**: Blind OTH & silent EMCON Launch-on-Remote, third-party mid-course guidance, Forward Pass & Own-Ship Terminal SARH LOR, stealth MADL/IFDL intra-flight isolation + airborne gateway bridging.
  - **Tier 2 (Mid-Course Cooperative — Link 16 / HN-900 / Fort-TVM)**: Local radar lock required to fire, with automatic consort/AWACS mid-course handoff & track rescue.
  - **Tier 3 (Cold War Local Guidance Only — Link 11 / Legacy)**: Local FCR guidance only; datalinks act strictly as track relays.
  - **Tier 0 (Autonomous / Non-Networked)**: No cooperative links.
- **Built-In Verified Database**: **514** ships & SAM batteries, **268** aircraft, **557** radars, and **410** missiles across Vanilla and major Steam Workshop packs.
- **Dual-Engine Bridge**: Works automatically in Vanilla *Sea Power* and alongside **ExtendedGuidance** via a zero-dependency runtime reflection bridge.

---

## Installation

1. Install [**Keel**](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459).
2. Subscribe and enable **Cooperative Engagement Capability (CEC)** below Keel in *Sea Power*'s Mod Manager, click **Apply**, and restart the game.

## Building & Testing (Contributors)

- **Unit Tests**: `dotnet run --project CecMod.Tests/CecMod.Tests.csproj -c Release`
- **Build & Stage**: `powershell -ExecutionPolicy Bypass -File stage_workshop.ps1`
- **Regenerate Tables / GitHub Pages**:
  - `python tools/generate_cec_tables.py --verify`
  - `python tools/generate_github_pages.py`

See [CHANGELOG.md](CHANGELOG.md) for full release history.
