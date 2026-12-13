# What does “3/3 peers linked” mean?

**2026-12-12 · SPEAR 632a2b6 · Discovery only**

In [CEC 01](../CEC/CEC_MANUAL_TEST.md), the EW card showed “Clear (3/3 peers linked)” while CEC showed “Link health unknown” (player images 4–6). The first number comes from exactly the same variable as the second. It is a count of peers EW evaluated. There is no independent observation of three established connections in that text.

**Feasibility verdict.** SPEAR can show a game-authored capability alongside its own profile and EW assessment. The inspected build does not provide a verified way to report that a particular peer session failed or recovered because of damage. A new SPEAR simulation is technically possible but remains outside the approved diagnostics scope. See [the registration audit](#registration-audit) and [project rules](#project-rules).

## Subsequent gameplay decision

Following the audit, the player chose the [radar damage simulation](../CEC/README.md#simulated-cec-module). This supersedes the earlier diagnostics-only scope for that one gameplay rule. The audit findings about native evidence remain unchanged.

## Reporting update

The original screenshot and trace below describe the earlier build. The [CEC panel](../../src/SPEAR.CEC/CecDebugOverlay.cs) now reads the loaded platform tier and lists game records separately from the SPEAR profile. Missing game records remain unknown. The [EW card](../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs) uses a shared availability check, labels peer counts as evaluations and distinguishes skipped from empty results. No simulation, gameplay or QA interface changed. [Manual checks](../CEC/CEC_MANUAL_TEST.md#reporting-follow-up) are pending.

## Trace of the displayed values

| Surface | Evidence | What it establishes |
|---|---|---|
| CEC | [Selected platform](../../src/SPEAR.CEC/CecDebugOverlay.cs#L256) | “Native link health unknown” is constant. Equipment counts describe local entries. No connection query populates that label. |
| CEC pair evaluation | [EvaluateInteraction](../../src/SPEAR.CEC/CecCapability.cs#L423) and [EW bridge](../../src/SPEAR.EW/Compat/CecEwBridge.cs#L113) | A pair can receive a compatibility classification. That result is not an observation of a session. |
| EW peer list | [Evaluation](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L223) and [count](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L301) | The list is rebuilt from the taskforce. A peer is excluded for incompatibility only when CEC is active and the query resolves as incompatible. Without that assessment, inclusion does not even certify compatibility. |
| EW state | [Record and cache](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L33) | The display record contains a name and model results. The pair cache stores a disruption flag and expiry. Neither records a successful exchange or a transition between connected and disconnected. |
| EW card | [Readout](../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs#L2537) | The original clear branch printed `dlTotalPeers` twice. The separate [sharing check](../../src/SPEAR.EW/Compat/CecEwBridge.cs#L145) is not the source of that numerator. |
| QA matrix | SeaPowerAgyMCP a13a8ec, `src/SeaPowerTestBridge/DynamicEwReflectionAdapter.cs`, lines 312–375 | The adapter invokes the same EW evaluation, skips zero-peer rows and exports peer names. Agreement checks the reporting path only. A missing row cannot prove disconnection. The [AIO bridge builder](../../scripts/build-qa-bridge.ps1#L22) adapts assembly selection. |

A second ambiguity affects zero peers. The [evaluator](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L234) initializes counts to zero before early returns. The [card](../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs#L2542) previously showed “Standalone / Clear” for an unavailable evaluation. The evaluator's Boolean return reports disruption, so false alone cannot distinguish unavailable from evaluated and clear.

## Installed game assembly

Inspected the local Unity Mono assembly `Sea Power_Data/Managed/Seapower-Scripts.dll` with Mono.Cecil. SHA-256 `5E9D1A19FB48FEFDC1647EEAB028021085DC3F34D6151591EC2C6865503A8B44`. Searched type and member names and followed candidate references in the compiled code. Of 6,093 type definitions including nested types, 427 declared CLR events were enumerated across the assembly. No event name contained `link`, `connect`, `peer` or `network` (case insensitive).

| Candidate | What the compiled code shows |
|---|---|
| `SeaPower.Link` | Start and End are campaign points. CampaignMain and CampaignMapViewModel hold these links. They are campaign map edges. |
| `SeaPower.Session` | Mission and editor session metadata. No unit pair identity found. |
| `Taskforce._sensorSystemsLink` | A taskforce-owned object. The two update methods call SetupUpdate and OnUpdate. The inspected collections and update bookkeeping expose no established peer session with two unit IDs. |
| `SeapowerUI.MapUnitViewModel.OnUnitDatalinkTick` | The constructor subscribes to Vehicle.Updated. The callback invalidates the contact display and Dispose unsubscribes. It does not carry peer identity or a connection result. |
| `ObjectBaseParameters` and `CombatSystem` | Datalink tier and source fields describe attributes of one object. Neither identifies a connected counterpart. |

**Limit of the finding.** No persistent peer session or connected, lost or restored event was found in these paths. A generic callback, differently named structure or native implementation could escape this search. The metadata scan cannot rule those out. During the initial review the QA bridge reported MainMenu, uninitialized, zero units. Its retained CEC 01 path was not an active mission. No live pair observation was possible and the game was left unchanged.

## Runtime follow-up · 2026-12-12

Ran [CEC 01](../CEC/CEC_MANUAL_TEST.md) through seapower-qa. The installed bridge initially reported that DynamicEwMod.dll was not loaded. A temporary AIO bridge sampled native objects on the game thread independently before each EW matrix query. Logs confirmed built-in CEC and EW with 31 and 65 methods patched and zero patch errors for both. The original bridge, contracts and symbols were restored and hash-checked.

| Paused sample | Tick | Taskforce identity hash | SensorSystemsLink identity hash | EW peers per unit |
|---|---:|---:|---:|---:|
| Initial | 380 | -1763511768 | -310416928 | 3 |
| After 20.05 mission seconds at 2× | 1409 | -1763511768 | -310416928 | 3 |
| Reload | 1700 | 1800064592 | -1706500000 | 3 |

Each matrix listed IDs 1, 12, 53 and 54 with three peers apiece and zero disruptions, including the fallback-profile Shrimp Boat. These are 12 directed listings. The shared object identities changed on reload while IDs repeated. Reset any future observation history on mission changes. Runtime identity hashes are diagnostic only.

**Independent inventory.** The probe inspected the four unit instances, their four parameter objects, one shared taskforce and its one SensorSystemsLink. It examined game-assembly instance fields through base classes, including private fields. It screened names, declared types with two unit references, collection element types and selected dictionary key shapes. It read candidate value types and collection counts where available. Each sample covered 2,773 field occurrences including 504 collection fields. All three returned the same 118 distinct candidate descriptions.

No candidate established a peer session with two endpoints and a lifetime. The inventory did not recursively inspect collection contents, trace callbacks or inspect native memory. No unit selection command was available, so selection changes were not tested. No independent loss or recovery event was observed. Connection state remains **unknown**.

## Registration audit

**Offline follow-up on 2026-12-12.** Same assembly hash as above, SPEAR 60f2fe6. Examined managed field references across the assembly, then read the relevant method bodies with ILSpy. This pass did not launch the game or run automated tests. The live samples above belong to the earlier run.

| Question | Installed game evidence | Conclusion |
|---|---|---|
| Does a game-owned object exist? | `ObjectBaseLoader.LoadCombatSystems` constructs a `CombatSystem` for each resolved section and registers it in `_combatSystems` and `_systemsDictionary`. `CombatSystem.LoadFromInI` reads the system library. | Yes, a configured object can exist independently of the sensor list. A dictionary entry alone establishes no connection. |
| Is this an ordinary damage participant? | `CombatSystem` derives from `BaseSystem`, but its loader omits the `_systems.Add` call present in `loadSensorSystems`. `ObjectsManager.SetFinalSettings` iterates `_systems` for compartment registration. `ObjectBase.SaveStateToFile` and `LoadStateFromFile` also iterate `_systems` for ordinary system condition. | No registration of these combat-system objects in that lifecycle was found. Reading an inherited default condition would give false confidence. A separately registered `VesselControlCenterSystem` is a different object. No authoritative mapping from it was found. |
| Are the game attributes live health signals? | `ObjectBaseLoader.LoadCombatSystems` aggregates configuration into platform fields. `ReactionTime.DatalinkTier` caches a resolved value and can derive one when no explicit value exists. `ReactionTime.IsDatalinkSource` reads the platform flag. `EngagementBoardViewModel.BuildDatalinkText` uses those accessors. | These are platform attributes. The inspected accessors do not read component condition or identify a peer. No damage-driven refresh of the aggregate was found. The native tier and SPEAR CEC tier are separate classifications. |
| Could a generic dictionary be the missing connection? | A second metadata pass checked types with multiple unit references or endpoint-like names plus state or time fields, and dictionary/tuple declarations with multiple unit-like types. `Taskforce._orientedContacts` is keyed by a contact. `PlottingTable.LocalVehicles` associates an object with its vehicle representation. | Neither represents a pair of communicating peers with session state. Arbitrary packed IDs, reflection, third-party runtime patches and native code remain outside this evidence. |

### Coverage and defaults

In the installed `StreamingAssets/original` data, a read-only scan of top-level INIs excluding variant and squadron files found numbered combat-system sections in 145 of 295 vessel files and 55 of 144 aircraft files. None of the 200 sections explicitly set `ModuleType`, `Integrity` or `Repairable`. This is a count of files and section keys, not a count of loaded instances. The [Workshop follow-up](#workshop-and-local-mod-audit) examines mod files separately.

In the [CEC 01 fixture](../../tests/manual/SPEAR-CEC-01-Equipment-Diagnostics.ini), three definitions contained one such section with only a system name. The fishing boat had none. The three referenced library records in `original/systems/combatsystems.ini` declared both datalink keys. `CombatSystemRecord` makes both optional, and its source flag defaults to true. A positive flag alone cannot certify that equipment is fitted. The [SPEAR default platform profile](../../src/SPEAR.CEC/CecDataTables.g.cs#L92) is a separate fallback.

## Workshop and local mod audit

**2026-12-12 · Offline, installed content only.** Some mods supply additional configuration. None of the reviewed definitions or managed assembly references establishes a live peer session or proves that ordinary damage updates its state. In particular, a configured module can have initial values without ever participating in the damage lifecycle.

### Inventory

Read the 165 installed Workshop item directories under Steam app 1286220. Of these, 124 were marked enabled in the current `[LoadOrder]` section of `usersettings.ini`. Saved presets were excluded. These settings describe intended loading, not a verified running session. Of 118 Workshop items containing unit files in the paths below, 96 were marked enabled. Eight local StreamingAssets directories outside original and EntityScenes, including user, contributed no additional top-level unit INIs in these paths.

| Root folder | Installed files | Files with numbered sections | Numbered sections | Enabled files | Enabled files with sections | Enabled sections |
|---|---:|---:|---:|---:|---:|---:|
| vessels | 764 | 478 | 484 | 540 | 348 | 348 |
| aircraft | 676 | 219 | 308 | 523 | 129 | 148 |
| land_units | 297 | 18 | 18 | 211 | 10 | 10 |
| **Total** | **1,737** | **715** | **810** | **1,274** | **487** | **506** |

Counted direct child INIs except variant and squadron sidecars. Each numbered `CombatSystemN` block counts once. All 810 declared `SystemName`. Four also declared `Collider`, two of those also declared `ModuleType`. No block declared `Integrity`, `Repairable` or `AlwaysRepairable`. The separate recursive search found 16 more files in legacy, test, retired or alternate paths. Those 16 sections supplied only a system name and are excluded from the table.

These counts are physical files, not unique units. The 1,737 files have 1,687 distinct folder/filename combinations. Fifty combinations repeat across items. There are 93 files with directive markers (80 alias, seven extend, six copy), including 28 numbered sections in files with directives. Three sections lacked a matching positive local count covering that index. The scan did not assume these sections were instantiated, flatten inheritance or choose winners for conflicting files.

### Exceptions to the vanilla pattern

| Installed Workshop item | Observed declaration | Interpretation |
|---|---|---|
| EuroMod - Modern US Navy (3390330875) | Two vessel files add `Collider` beside `SystemName`. Both library references match EuroMod - Main Pack (3629144864). | Both packages are marked enabled. One filename also occurs in item 3461044389 with a name-only block. The effective definition depends on file resolution. |
| Republic of China Armed Forces (3836580322) | Two vessel files add both `Collider` and `ModuleType`. Both names resolve in this package's split system library, with matching module records in the original library. | These are the strongest configuration examples. Both numbered blocks are declared locally without copy directives. No automatic damage registration follows from these keys. |

The four sections above each have a single matching library record with both datalink attributes in the inspected files. The installed `SystemLibraries.CombatSystems` initializer calls `Utils.openVirtualIniFile`. It considers both `systems/combatsystems.ini` and `systems/combatsystems/*.ini` in enabled root layouts and merges section keys. Inspecting only the single-file libraries would miss the second item's matches.

Across the enabled subset, 211 of 506 references matched their own package first in the audit, 111 matched original next, 176 matched another enabled package and eight had no literal match. This grouping is for provenance only. It does not reproduce game precedence. Of the 506 references, 193 had multiple candidate records. The eight unmatched references are four each in 3455404959 and 3587877691. They are unresolved offline, not confirmed load errors.

### Does a mod change the engine path?

- In the game assembly identified above, `BaseSystem.LoadBaseParameters` reads a nonempty module type and loads its parameters. `ObjectBaseLoader.LoadCombatSystems` neither calls `addColliderToSystemReference` nor appends these objects to `_systems`. The numbered blocks do not change those code paths. Inherited condition fields do not prove participation in damage, repair or save handling.
- Inspected metadata from 147 Workshop and five local managed DLL files without executing the plugins. None referenced the native `SeaPower.CombatSystem` type directly. The targeted member-reference and literal-name checks found no direct combat-system registration override. Six files referenced the general system dictionary. That reference alone does not imply a new registration. Dynamically constructed reflection targets, external loaders, native code and runtime-generated objects remain unverified.
- **Decision:** The same evidence standard applies to stock and modded content. A mod may supply richer authored metadata. Keep actual link health unknown absent an independent runtime association. Do not rewrite Workshop files, infer health from an inherited default or add package-specific gameplay exceptions from this audit.

## Project rules

The [blueprint](../../SPEAR_VISION_AND_ARCHITECTURE.md#L29) and [contributor guide](../../AGENTS.md#L39) permit diagnostics under the [approved decision](../../SPEAR_VISION_AND_ARCHITECTURE.md#L108). They do not require all game mechanics to have native equivalents. They do require evidence, clear estimates, compatible ownership and preservation of existing gameplay in this milestone.

- **Within scope:** Report authored, derived, fallback and unknown separately where provenance is available. Retain unknown where it is not. A profile, an on/off count or an EW result cannot establish connection health.
- **Outside this milestone:** Reinterpreting another module as a terminal, adding an object to native damage or save lists, or changing gameplay based on assumed equipment associations. A separate model would need explicit scope approval and public evidence for its assumptions. A label alone does not justify an arbitrary rule.
- **Architecture:** Keep engine reads in the game integration layer. Core can hold game-independent data. CEC owns its compatibility assessment, EW owns its disruption assessment. Neither should require the other to be active. Keep standalone ownership, zero work while disabled, main-thread cached reads and unchanged game and Workshop files.
- **Reopen the native question** if a game-owned record can be shown to associate two endpoints with a current session and a condition transition tied to an independently identified component. A new platform field alone would change the capability report only.

## Reporting recommendation

- For the screenshot case, use **EW clear · 3 peers evaluated**. Use **No peers evaluated** for a valid empty result and **Unavailable** when the evaluation did not run. This requires a separate evaluation status.
- Keep CEC compatibility, EW status and observed connection state separate. Reserve **Connected** for a current game observation that identifies both endpoints. Never infer **Disconnected** from a missing row, a model result or a stale snapshot.
- Require independent endpoint identities and a session lifetime before reporting observed transitions. Treat any SPEAR-owned session model as a simulation requiring separate gameplay approval.
