# Refactor Plan: PLA / PLAN Datalink Architecture (`PLAN CEC` Placeholder, `JSIDLS`, `NCTDL`, `HN-900`)

> **Status**: Draft Implementation Plan (Pending User Sign-Off on Open Decisions)  
> **Target Version**: `CecMod` v0.9.7 (or next minor release)  
> **Target Assembly**: `CecMod.dll` (`com.cecmod.seapower`)  
> **Motivation**: Align PLA/PLAN datalink modeling with verified real-world C4ISR doctrine—separating joint tactical networking (`JSIDLS` ≈ Link 16), legacy/modernized naval tactical links (`HN-900` ≈ Link 11; `NCTDL` successor), and dedicated fire-control cooperative engagement (`PLAN CEC (Placeholder)` / "A-Shoot-B-Guide") instead of overloading `JSIDLS` as a `USG-2/3 CEC` equivalent.

---

## 1. Context & Problem Statement

### 1.1 Current Modeling Gaps in `CecMod` v0.9.6
1. **`JSIDLS` is overloaded as Tier 1 Full CEC**:
   - In [02_Datalink_Compatibility_Matrix.csv](file:///G:/Project/CEC_mod/data/cec_tables/02_Datalink_Compatibility_Matrix.csv), `JSIDLS <-> JSIDLS` evaluates to `Tier 1 - Full CEC`.
   - In [03_Ships.csv](file:///G:/Project/CEC_mod/data/cec_tables/03_Ships.csv) and [04_Aircraft.csv](file:///G:/Project/CEC_mod/data/cec_tables/04_Aircraft.csv), Tier 1 platforms already carry descriptive labels such as `JSIDLS / Wideband Net Node`, `Directional AESA Datalink / JSIDLS`, and `JSIDLS (HN-900) / AESA Link`, but [tools/generate_cec_tables.py](file:///G:/Project/CEC_mod/tools/generate_cec_tables.py#L118-L125) collapses all of them into `DatalinkStandard.Jsidls`.
   - Although [CecCapability.cs](file:///G:/Project/CEC_mod/CecMod/CecCapability.cs#L795-L907) gates Launch-on-Remote (LOR) on `CecTier == Tier1` (so Tier 2 `JSIDLS` ships like Type 054A do not blind-fire in-game), the compatibility matrix, hover telemetry, F10 debug overlay, and documentation inaccurately portray `JSIDLS` itself as a fire-control CEC waveform.
2. **`HN-900` is overstated as Tier 2 Mid-Course Rescue**:
   - In [02_Datalink_Compatibility_Matrix.csv](file:///G:/Project/CEC_mod/data/cec_tables/02_Datalink_Compatibility_Matrix.csv), `HN-900 <-> HN-900` is currently `Tier 2 - Midcourse Rescue` and `HN-900 -> JSIDLS` is `Tier 2 - Cue Only`.
   - In reality, **HN-900** (1990s–2000s PLAN ship-to-ship link) is functionally equivalent to **NATO Link 11 (TADIL-A)** — a **Tier 3 Track Relay** network, not a mid-course cooperative missile handoff network.
3. **No explicit placeholder for PLAN CEC ("A-Shoot-B-Guide")**:
   - Open-source reporting confirms PLAN cooperative targeting linking AEW&C (`KJ-500`, `KJ-600`) with modern AESA warships (`Type 055`, etc.) and modern PLAAF/PLANAF AESA fighters, but there is **no single confirmed public official designation** for the underlying fire-control cooperative waveform (analysts reference wideband/directional AESA links, H/TJN-906, or DTS-03 without a confirmed USG-2-style acronym).
4. **Platform-tier audit needed on legacy/carrier entries**:
   - `plan_cv16_liaoning` (`JSIDLS (HN-900)`) and `plan_cv17_shandong` / `plan_cv17_shandong_ly1` (`JSIDLS`) are currently `Tier 1` in [03_Ships.csv](file:///G:/Project/CEC_mod/data/cec_tables/03_Ships.csv) despite lacking confirmed fire-control CEC / wideband node parity with Type 055 / Type 003.

### 1.2 Verified Real-World Equivalency Mapping
| PLA / PLAN System | Real-World Role | Western Functional Counterpart | Target `CecMod` Tier |
|---|---|---|---|
| **PLAN CEC (Placeholder)** | Dedicated wideband / AESA cooperative fire-control network ("A-Shoot-B-Guide" / A射B导) linking modern AEW&C, AESA combatants, and modern fighters. No confirmed public official acronym. | `AN/USG-2/3 CEC` / `TTNT` (NIFC-CA) | **Tier 1 — Full CEC** |
| **JSIDLS** (Joint Service Integrated Data Link System) | Joint-service encrypted tactical data & C2 distribution across PLA/PLAN/PLAAF (certified ~2012). | `Link 16 (MIDS / JTIDS)` | **Tier 2 — Midcourse Rescue** |
| **NCTDL** (Naval Common Tactical Data Link) | Modernized two-way encrypted PLAN naval link replacing HN-900 on Type 052D/055 (supports EO/laser UAVs). | Modernized naval tactical link (Link 16/22-class role; **not** CEC) | **Tier 2** (grouped with `JSIDLS` in matrix unless split; documented in Glossary/CSVs) |
| **HN-900** (and legacy Data Link 4) | Legacy 1990s–2000s PLAN surface tactical datalink. | `Link 11 (TADIL-A)` | **Tier 3 — Track Relay** |

---

## 2. Open Design Decisions (Confirm Before Implementing)

Per Hard Gates #2 and #3 in [AGENTS.md](file:///G:/Project/CEC_mod/AGENTS.md), confirm the following choices before editing code or CSVs:

### Decision 1 — Which PLA Platforms Receive `PLAN CEC` (Tier 1)?
- **Option 1A — Conservative (Strictest Public Evidence)**:
  - **Tier 1 (`PLAN CEC / JSIDLS`)**: `Type 055` (`2020`, `2026`), `Type 003 Fujian`, `KJ-500 / KJ-500A`, `KJ-600`, `KJ-3000`, 5th/6th-gen & modern AESA fighters (`J-20A`, `J-35`, `J-36`, `J-50`, `J-16 / J-16D`, `J-15T / J-15DT`, `J-10C`), and modern long-range IADS (`HQ-9B / HQ-9C / HQ-19` batteries & `SLC-14 / YLC-XX`).
  - **Downgrade to Tier 2 (`JSIDLS / NCTDL`)**: `Type 052D` (all phases), `Type 054B`, `CV-16 Liaoning`, `CV-17 Shandong`.
- **Option 1B — Broader Modern PLAN (Recommended Gameplay/Doctrine Balance)**:
  - **Tier 1 (`PLAN CEC / JSIDLS`)**: Everything in Option 1A **plus** `Type 052D` (all phases) and `Type 054B` (both equipped with modern Type 346A/B / dual-face AESA MFRs and widely assessed in modern PLAN networked air-defense architecture).
  - **Downgrade to Tier 2 (`JSIDLS / NCTDL` or `JSIDLS / HN-900`)**: `CV-16 Liaoning`, `CV-17 Shandong`, `CV-17 Shandong (LY-1)`.
  - *(Optional sub-variant: keep `Type 052D Phase 3/4` at Tier 1 and move `Phase 1/2` to Tier 2 if desired.)*

### Decision 2 — Matrix Dimension (`11x11` vs. `12x12`)
- **Option 2A — `11x11` Matrix (Recommended)**:
  - Add **`PLAN CEC (Placeholder)`** as a new row/column alongside `JSIDLS` and `HN-900`.
  - Document **`NCTDL`** in [00_Glossary.csv](file:///G:/Project/CEC_mod/data/cec_tables/00_Glossary.csv) and CSV `DataLinkType` fields (e.g., `JSIDLS / NCTDL`), mapping `NCTDL` to the `Jsidls` Tier 2 naval/joint tactical flag so we don't inflate the matrix with an identical duplicate Tier 2 PLA row.
- **Option 2B — `12x12` Matrix**:
  - Give `NCTDL` its own dedicated matrix row/column (`Tier 2 - Midcourse Rescue` with `PLAN CEC` / `JSIDLS` / `NCTDL`, `Tier 3 - Track Relay` with `HN-900`).

### Decision 3 — PLA Stealth Fighter LPI Intra-Flight Isolation (`J-20`, `J-35`, `J-36`, `J-50`)
- **Option 3A — Defer (Recommended for this refactor)**: Keep `J-20A`, `J-35`, `J-36`, `J-50` on `PLAN CEC / JSIDLS` (`Tier 1 - Full CEC`) in this pass so the scope stays focused on separating `PLAN CEC` / `JSIDLS` / `HN-900`.
- **Option 3B — Future Follow-Up**: Model a separate `PLA Stealth AESA Link` (analogous to `MADL`/`IFDL` with `KJ-500/600` gateway bridging) in a separate task after verifying real-world gateway constraints.

---

## 3. Target Architecture (`11x11` Option 2A Recommended)

### 3.1 New `11x11` Pairwise Compatibility Matrix
Adding `PLAN CEC` at index `6` (shifting `JSIDLS` → `7`, `HN-900` → `8`, `RuNaval / Fort-TVM` → `9`, `TKS-2 / APD-518` → `10`), mirroring the Western `USG-2/3 CEC` / `Link 16` / `Link 11` structure:

| Sender \ Receiver | ... Western (0–5) | **PLAN CEC** (6) | **JSIDLS** (7) | **HN-900** (8) | ... Russian (9–10) |
|---|---|---|---|---|---|
| **Western (0–5)** | *(unchanged)* | `N/A` | `N/A` | `N/A` | `N/A` |
| **PLAN CEC** (6) | `N/A` | **`Tier 1 - Full CEC`** | `Tier 2 - Midcourse Rescue` | `Tier 3 - Track Relay` | `N/A` |
| **JSIDLS** (7) | `N/A` | `Tier 2 - Midcourse Rescue` | **`Tier 2 - Midcourse Rescue`** | `Tier 3 - Track Relay` | `N/A` |
| **HN-900** (8) | `N/A` | `Tier 3 - Track Relay` | `Tier 3 - Track Relay` | **`Tier 3 - Track Relay`** | `N/A` |
| **Russian (9–10)** | `N/A` | `N/A` | `N/A` | `N/A` | *(unchanged)* |

> **Resulting Gameplay Behavior**:
> - `KJ-500 / KJ-600` (`PLAN CEC | JSIDLS`) + `Type 055` (`PLAN CEC | JSIDLS`) → **`Tier 1 - Full CEC`** (blind OTH Launch-on-Remote & EMCON engagement).
> - `Type 055` (`PLAN CEC | JSIDLS`) + `Type 054A` (`JSIDLS | HN-900`) → **`Tier 2 - Midcourse Rescue`** (Type 054A requires own radar sight to launch, but Type 055 or KJ-500 can rescue mid-course guidance; no blind LOR).
> - `Type 054A` (`JSIDLS`) + `Type 052C` (`JSIDLS`) → **`Tier 2 - Midcourse Rescue`** (exact Link 16 parity).
> - `Type 053H3` / `Type 052 (2004)` (`HN-900`) + any PLAN unit → **`Tier 3 - Track Relay`** (exact Link 11 parity; own local FCR required launch-to-impact).
> - Western ↔ PLA ↔ Russian → strictly `N/A` (`Incompatible`).

### 3.2 `DatalinkStandard` Enum & Bit-Width Update
In `tools/generate_cec_tables.py` (which emits [CecMod/CecDataTables.g.cs](file:///G:/Project/CEC_mod/CecMod/CecDataTables.g.cs)):

```csharp
[Flags]
public enum DatalinkStandard
{
    None = 0,
    Usg2Cec = 1 << 0,          // USG-2/3 CEC
    Ttnt = 1 << 1,             // TTNT
    Link16 = 1 << 2,           // Link 16 / MIDS / JTIDS / Meteor DL
    Link11 = 1 << 3,           // Link 11 / TADIL-A
    Ifdl = 1 << 4,             // IFDL (F-22)
    Madl = 1 << 5,             // MADL (F-35)
    PlanCec = 1 << 6,          // PLAN CEC (Placeholder / A-Shoot-B-Guide)
    Jsidls = 1 << 7,           // JSIDLS / NCTDL (PLA/PLAN Link 16-tier)
    Hn900 = 1 << 8,            // HN-900 / Data Link 4 (PLAN Link 11-tier)
    RuFortTvm = 1 << 9,        // RuNaval / Fort-TVM
    Tks2Apd518 = 1 << 10,      // TKS-2 / APD-518 (Russian Air)
    RuNavalTactical = 1 << 11, // RuNaval Tactical / C4I
    SatcomUplink = 1 << 12     // Dedicated SATCOM uplink
}
```

> **CRITICAL IMPLEMENTATION SAFETY CHECKS**:
> 1. **Bit-loop bound**: `CecDataTables.GetIndividualStandards` ([tools/generate_cec_tables.py:635](file:///G:/Project/CEC_mod/tools/generate_cec_tables.py#L635)) currently hardcodes `for (int i = 0; i < 12; i++)`. Adding `PlanCec` increases total flags to **13**, so this loop **must** be updated to `for (int i = 0; i < 13; i++)` (or computed dynamically from the enum count), otherwise `SatcomUplink` (`1 << 12`) will be silently skipped!
> 2. **Regex collision trap (`Usg2Cec` vs. `PLAN CEC`)**: [tools/generate_cec_tables.py:88](file:///G:/Project/CEC_mod/tools/generate_cec_tables.py#L88) currently matches `r"usg-[23]|cec"` for `Usg2Cec`. If any PLA CSV row contains `"PLAN CEC"`, that regex would accidentally assign `DatalinkStandard.Usg2Cec` (US Navy CEC!) to Chinese units! Fix by tightening `Usg2Cec` to `r"usg-[23]|(?<!plan\s)\bcec\b"` (or matching `plan\s*cec` separately and excluding `"plan cec"` from `Usg2Cec`).
> 3. **Matrix dimension assertions**: Update hardcoded `10` in [tools/generate_cec_tables.py](file:///G:/Project/CEC_mod/tools/generate_cec_tables.py) lines `18–30` (`MATRIX_STANDARDS`), `230` (verify check), `268` (log print), `582` (`new InteractionTier[11, 11]`), and `593` (`>= 11`) to derive dynamically from `len(MATRIX_STANDARDS)`.

---

## 4. File-by-File Implementation Checklist

### Phase 1 — Verified CSV Datasets (`data/cec_tables/`)
- [ ] **[00_Glossary.csv](file:///G:/Project/CEC_mod/data/cec_tables/00_Glossary.csv)**:
  - Add `PLAN CEC` (placeholder entry explaining unconfirmed official designation for PLAN "A-Shoot-B-Guide" cooperative engagement).
  - Add `NCTDL` (*Naval Common Tactical Data Link*, encrypted successor to HN-900; not CEC).
  - Refine `JSIDLS` description to clarify Link 16-equivalent joint tactical datalink.
  - Refine `HN-900` description to clarify legacy Link 11-equivalent naval datalink (remove "Link 16").
- [ ] **[02_Datalink_Compatibility_Matrix.csv](file:///G:/Project/CEC_mod/data/cec_tables/02_Datalink_Compatibility_Matrix.csv)**:
  - Expand from 10x10 to **11x11** (add `PLAN CEC` row & column).
  - Set `PLAN CEC <-> PLAN CEC` = `Tier 1 - Full CEC`; `JSIDLS <-> JSIDLS` and `PLAN CEC <-> JSIDLS` = `Tier 2 - Midcourse Rescue`; all `HN-900 <-> {PLAN CEC, JSIDLS, HN-900}` = `Tier 3 - Track Relay`.
- [ ] **[03_Ships.csv](file:///G:/Project/CEC_mod/data/cec_tables/03_Ships.csv)**:
  - Update approved Tier 1 PLAN ships/IADS `DataLinkType` from `JSIDLS / Wideband Net Node` or `JSIDLS` → `PLAN CEC / JSIDLS` (or `PLAN CEC / JSIDLS / NCTDL` on Type 055 / Type 052D).
  - Downgrade `plan_cv16_liaoning`, `plan_cv17_shandong`, `plan_cv17_shandong_ly1` (and any other ships selected under Decision 1) to `Tier 2` with `JSIDLS / NCTDL` or `JSIDLS (HN-900)`.
  - Leave Tier 2 ships (`Type 052C`, `Type 054A`, `Type 056A`, `Type 071`, `Type 001`, etc.) on `JSIDLS (HN-900)` / `JSIDLS / NCTDL` and Tier 3 ships (`Type 051B 1997`, `Type 052`, `Type 053H2G/H3`, `Type 054`) on `HN-900`.
- [ ] **[04_Aircraft.csv](file:///G:/Project/CEC_mod/data/cec_tables/04_Aircraft.csv)**:
  - Update Tier 1 PLA aircraft (`KJ-500`, `KJ-500A`, `KJ-600`, `KJ-3000`, `J-20A`, `J-35`, `J-36`, `J-50`, `J-16 / J-16D`, `J-15T / J-15DT`, `J-10C`) `DataLinkType` to explicitly include `PLAN CEC` (e.g., `PLAN CEC / JSIDLS`, `PLAN CEC / Directional AESA / JSIDLS`).
  - Verify Tier 2 PLA aircraft (`J-11B/BG/BGH`, `J-10A`, `J-15`, `JH-7A`, `H-6J/K/N`, `Y-8/Y-9`, `Z-18/Z-20`) carry `JSIDLS` (no `PLAN CEC`).
  - Verify Tier 3 PLA aircraft (`J-8F`, `Z-9C/D/F`, `J-11A`) carry `HN-900` (or `TKS-2 / HN-900`).
- [ ] **[05_Radars.csv](file:///G:/Project/CEC_mod/data/cec_tables/05_Radars.csv)**:
  - No `DatalinkStandard` string change required unless any radar uses `DataLinkType` containing `JSIDLS`/`HN-900` (currently radars use `"Tactical Datalink Transceiver"` / `"Synthetic Net Node"` / `"None / Dedicated FCR"`), but verify `CecTier` on any carrier-specific radars if Liaoning/Shandong change tier.

### Phase 2 — Code Generator (`tools/`)
- [ ] **[tools/generate_cec_tables.py](file:///G:/Project/CEC_mod/tools/generate_cec_tables.py)**:
  - Update `MATRIX_STANDARDS` to 11 entries (insert `("PLAN CEC", "PlanCec")` before `("JSIDLS", "Jsidls")`).
  - Update `parse_datalinks`:
    - Add `PlanCec` matcher: `re.search(r"plan\s*cec|wideband\s*net\s*node|directional\s*aesa", raw, re.I)`.
    - Tighten `Usg2Cec` matcher so `"PLAN CEC"` never matches `Usg2Cec`: `re.search(r"usg-[23]|(?<!plan\s)\bcec\b", raw, re.I)`.
    - Update `Jsidls` matcher to include `nctdl`: `re.search(r"jsidls|nctdl|pla tactical", raw, re.I)`.
    - Keep `Hn900` matcher: `re.search(r"hn-900|data link 4", raw, re.I)`.
  - Emit `PlanCec = 1 << 6` and shift subsequent enum bits (`Jsidls`..`SatcomUplink = 1 << 12`).
  - Replace hardcoded `10` matrix size with `n = len(MATRIX_STANDARDS)` and hardcoded `12` in `GetIndividualStandards` with `13` (dynamically derived from total enum bits).
  - Run `python tools/generate_cec_tables.py --verify` and then regenerate [CecMod/CecDataTables.g.cs](file:///G:/Project/CEC_mod/CecMod/CecDataTables.g.cs).
- [ ] **[tools/generate_github_pages.py](file:///G:/Project/CEC_mod/tools/generate_github_pages.py)**:
  - Update comments/UI labels referencing `10x10` → `11x11` (the table renderer dynamically reads `Object.keys(DB.matrix[0])`, so columns render automatically).
  - Regenerate [docs/index.html](file:///G:/Project/CEC_mod/docs/index.html).
- [ ] **[tools/generate_workshop_gallery.py](file:///G:/Project/CEC_mod/tools/generate_workshop_gallery.py)** *(if regenerating Workshop slides)*:
  - Add `"PLAN CEC"` to matrix label map and update Tier 1/Tier 2 slide copy (`USG-2/3, TTNT, PLAN CEC` for Tier 1; `Link 16, JSIDLS, Fort-TVM` for Tier 2; `Link 11, HN-900` for Tier 3).

### Phase 3 — Runtime C# Mod (`CecMod/`)
- [ ] **[CecMod/CecCapability.cs](file:///G:/Project/CEC_mod/CecMod/CecCapability.cs)**:
  - `GetSensorNetwork` (line 203) & `GetPlatformNetwork` (line 219): Add `DatalinkStandard.PlanCec` to the `PlaJoint` bitmask check:
    ```csharp
    if ((p.Datalinks & (DatalinkStandard.PlanCec | DatalinkStandard.Jsidls | DatalinkStandard.Hn900)) != 0)
        return CecNetwork.PlaJoint;
    ```
  - `FormatSingleDatalinkStandard` (line 2273): Add `DatalinkStandard.PlanCec => "PLAN CEC",`.
  - `GetDatalinkProtocolDisplayName` (lines 2293–2328):
    - Check `DatalinkStandard.PlanCec` **before** `Jsidls` so Tier 1 PLAN pairs display `"PLAN CEC"` on attack hover telemetry instead of `"JSIDLS"`.
    - Add cross-tier combined display fallback (`PlanCec` + `Jsidls` → `"PLAN CEC / JSIDLS"`).
  - Update XML summary comments (lines 11, 26, 32).
- [ ] **[CecMod/CecDebugOverlay.cs](file:///G:/Project/CEC_mod/CecMod/CecDebugOverlay.cs)**:
  - Verify `FormatDatalinks` (line 971) — iterates `CecDataTables.GetIndividualStandards(links)` and prints `s.ToString()`, so `PlanCec` works automatically once `GetIndividualStandards` iterates all 13 bits.
- [ ] **[CecMod/Plugin.cs](file:///G:/Project/CEC_mod/CecMod/Plugin.cs)**:
  - Bump `PluginVersion` (e.g., `"0.9.7"`) when ready to ship.

### Phase 4 — Knowledge Base, Changelog & Packaging (Hard Gate #4)
- [ ] Update [AGENTS.md](file:///G:/Project/CEC_mod/AGENTS.md) (version & matrix dimension references).
- [ ] Update [docs/kb/01_VISION_AND_DOCTRINE.md](file:///G:/Project/CEC_mod/docs/kb/01_VISION_AND_DOCTRINE.md) (4-Tier table, 11x11 matrix description, 11+2 `DatalinkStandard` flags).
- [ ] Update [docs/kb/02_MOD_ARCHITECTURE.md](file:///G:/Project/CEC_mod/docs/kb/02_MOD_ARCHITECTURE.md) & [docs/kb/05_WORKFLOWS_AND_ROADMAP.md](file:///G:/Project/CEC_mod/docs/kb/05_WORKFLOWS_AND_ROADMAP.md).
- [ ] Update [CHANGELOG.md](file:///G:/Project/CEC_mod/CHANGELOG.md) and [workshop/WORKSHOP_DESCRIPTION.bbcode](file:///G:/Project/CEC_mod/workshop/WORKSHOP_DESCRIPTION.bbcode) (if it mentions `10x10` or `JSIDLS` as Tier 1).
- [ ] Run [stage_workshop.ps1](file:///G:/Project/CEC_mod/stage_workshop.ps1) to build Release `CecMod.dll` and stage to `dist/CecMod` and `StreamingAssets/CecMod`.

---

## 5. Verification & QA Checklist

### 5.1 Automated Build & Generator Verification
1. `python tools/generate_cec_tables.py --verify` → **0 warnings, 0 unmapped entities, 11x11 matrix valid**.
2. Inspect generated [CecMod/CecDataTables.g.cs](file:///G:/Project/CEC_mod/CecMod/CecDataTables.g.cs) with a quick Python assertion script verifying:
   - **Zero PLA entities** have `DatalinkStandard.Usg2Cec` (guards against regex leakage).
   - **Every Tier 1 PLA entity** has `DatalinkStandard.PlanCec`.
   - **Zero Tier 2 / Tier 3 PLA entities** have `DatalinkStandard.PlanCec`.
   - **All SATCOM entities** still resolve cleanly via `GetIndividualStandards` (verifies `i < 13` bit loop).
3. `dotnet build CecMod/CecMod.csproj -c Release` (via `stage_workshop.ps1`) → **0 warnings, 0 errors**.

### 5.2 In-Game Verification Scenarios (`SeaPowerAgyMCP` / F10 Debug Overlay)
1. **Tier 1 PLAN CEC LOR**: `KJ-500` or `KJ-600` tracking OTH target + `Type 055` in EMCON → hover tag shows **`CEC Track: KJ-500 [PLAN CEC | Tier 1]`** and HHQ-9B fires blind OTH.
2. **Tier 2 JSIDLS (Link 16-equivalent)**: `Type 054A` + `Type 055` or `KJ-500` → `Type 054A` cannot blind-fire OTH (yellow tag `Cued via JSIDLS` / local lock required), **can** receive mid-course rescue if own radar turns off after launch.
3. **Tier 3 HN-900 (Link 11-equivalent)**: `Type 053H3` or `Type 052 (2004)` + `Type 055` → `Tier 3 - Track Relay` only (no blind LOR, no mid-course rescue).
4. **Cross-Faction Isolation**: `Type 055` (`PLAN CEC`) + `Arleigh Burke` (`USG-2/3 CEC`) on same side in a mixed test mission → `Incompatible` (`N/A`), zero cooperative targeting across blocs.
5. **Regression Check**: Existing `USN E-2D + Arleigh Burke` (USG-2/3), `F-35 MADL` intra-flight + gateway, and `SATCOM` units remain 100% unaffected.
