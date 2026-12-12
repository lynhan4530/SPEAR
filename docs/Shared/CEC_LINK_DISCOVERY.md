# What does “3/3 peers linked” mean?

**2026-12-12 · SPEAR 632a2b6 · Discovery only**

In [CEC 01](../CEC/CEC_MANUAL_TEST.md), the EW card showed “Clear (3/3 peers linked)” while CEC showed “Link health unknown” (player images 4–6). The first number comes from exactly the same variable as the second. It is a count of peers EW evaluated. There is no independent observation of three established connections in that text.

## Trace of the displayed values

| Surface | Evidence | What it establishes |
|---|---|---|
| CEC | [Selected platform](../../src/SPEAR.CEC/CecDebugOverlay.cs#L257) | “Link health unknown” is constant. Equipment counts describe local entries. No connection query populates that label. |
| CEC pair evaluation | [EvaluateInteraction](../../src/SPEAR.CEC/CecCapability.cs#L419) and [EW bridge](../../src/SPEAR.EW/Compat/CecEwBridge.cs#L113) | A pair can receive a compatibility classification. That result is not an observation of a session. |
| EW peer list | [Evaluation](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L218) and [count](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L296) | The list is rebuilt from the taskforce. A peer is excluded for incompatibility only when CEC is active and the query resolves as incompatible. Without that assessment, inclusion does not even certify compatibility. |
| EW state | [Record and cache](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L33) | The display record contains a name and model results. The pair cache stores a disruption flag and expiry. Neither records a successful exchange or a transition between connected and disconnected. |
| EW card | [Readout](../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs#L2524) | The clear branch prints `dlTotalPeers` twice. The separate [sharing check](../../src/SPEAR.EW/Compat/CecEwBridge.cs#L145) is not the source of that numerator. |
| QA matrix | SeaPowerAgyMCP a13a8ec, `src/SeaPowerTestBridge/DynamicEwReflectionAdapter.cs`, lines 312–375 | The adapter invokes the same EW evaluation, skips zero-peer rows and exports peer names. Agreement checks the reporting path only. A missing row cannot prove disconnection. The [AIO bridge builder](../../scripts/build-qa-bridge.ps1#L22) adapts assembly selection. |

A second ambiguity affects zero peers. The [evaluator](../../src/SPEAR.EW/State/EwDatalinkManager.cs#L229) initializes counts to zero before early returns. The [card](../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs#L2529) can show “Standalone / Clear” for an unavailable evaluation. The evaluator's Boolean return reports disruption, so false alone cannot distinguish unavailable from evaluated and clear.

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

## Reporting recommendation

- For the screenshot case, use **EW clear · 3 peers evaluated**. Use **No peers evaluated** for a valid empty result and **Unavailable** when the evaluation did not run. This requires a separate evaluation status.
- Keep CEC compatibility, EW status and observed connection state separate. Reserve **Connected** for a current game observation that identifies both endpoints. Never infer **Disconnected** from a missing row, a model result or a stale snapshot.
- Require independent endpoint identities and a session lifetime before reporting observed transitions. Treat any SPEAR-owned session model as a simulation requiring separate gameplay approval.
