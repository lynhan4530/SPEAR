# CEC module damage discovery

**2026-12-12 · SPEAR dbdb05b · Source-only findings**

Sea Power tracks individual system condition separately from whether a system is on. SPEAR reads both values in several places, but its **CEC Tier** and **Datalinks** labels describe the selected profile. Those labels can remain unchanged when the active system count falls. A repaired system can also remain off. This initial review was offline. See the [subsequent player acceptance](CEC_MANUAL_TEST.md#screenshot-observations).

## Evidence

Engine references below name members in the installed `Sea Power_Data/Managed/Seapower-Scripts.dll`, inspected with ILSpy 8.1.1.7464. SHA-256 is `5E9D1A19FB48FEFDC1647EEAB028021085DC3F34D6151591EC2C6865503A8B44`. All engine types below use the `SeaPower` namespace.

The [historical engine reference](Standalone/docs/kb/03_GAME_ENGINE_REFERENCE.md#L48) discusses startup and operator controls. The installed `BaseSystem.init` also sets `IsOn` true. Initialization alone cannot establish the current condition. The repair observations below come from the installed assembly.

| Question | Runtime evidence | What SPEAR reports or checks |
| --- | --- | --- |
| What is fitted? | `ObjectBase.RepairAllSystems` iterates individual `_obp._systems` entries. `BaseSystem.LoadBaseParameters` reads a system name with a section fallback. A name alone does not establish a unique instance. | [Profile resolution](../../src/SPEAR.CEC/CecCapability.cs#L64) uses the platform INI key or system name. The [loader](../../src/SPEAR.CEC/CecExternalProfileLoader.cs#L480) checks the loaded profile store before built-ins. A missing platform lookup falls back to `DefaultTier3`. None of these lookups proves current operability. |
| Is it off or unavailable? | `BaseSystem.IsOn` and `Inoperable` are separate reactive booleans. `MakeInoperable` switches off and sets the latter. `OnUpdate` also switches off an inoperable system. Off alone gives no cause. | [Active counts](../../src/SPEAR.CEC/CecDebugOverlay.cs#L414) require on and operable. The [handoff state check](../../src/SPEAR.CEC/Patches/HandoffPatch.cs#L256) groups off, inoperable, destroyed and other conditions together. Its result cannot diagnose damage. |
| Is damage permanent? | `BaseSystem.AddDamage` can change integrity without making the system inoperable. `IsDestroyed` derives from `CurrentDamageType`. `Compartments.RepairSystems` excludes nonrepairable systems and destroyed systems without `_alwaysRepairable`. | The [overlay counts](../../src/SPEAR.CEC/CecDebugOverlay.cs#L414) do not evaluate repair eligibility. A zero count cannot establish permanent loss. |
| Has it recovered? | `Compartments.RepairSystems` can clear `Inoperable` when the current damage grade improves relative to the recorded worst grade. It does not universally turn systems back on. `SensorSystem.OnUpdate` moves a formerly destroyed sensor to idle when destruction clears. | The [active count](../../src/SPEAR.CEC/CecDebugOverlay.cs#L414) can stay unchanged after repair. [Profile labels](../../src/SPEAR.CEC/CecDebugOverlay.cs#L246) have no repair dependency. |
| Does a displayed connection prove a working component? | The runtime collection examined by [CEC](../../src/SPEAR.CEC/CecCapability.cs#L561) is `_obp._sensorSystems`. A dedicated instance for every profile capability remains unverified. | [Reach](../../src/SPEAR.CEC/CecCapability.cs#L518) and [profile fields](../../src/SPEAR.CEC/CecDebugOverlay.cs#L298) are separate calculations. Neither establishes the health of an individual component. |

## Where reporting can diverge

- [Profile and sensor fallback](../../src/SPEAR.CEC/CecCapability.cs#L561) accepts a SATCOM profile flag before inspecting runtime entries. The name-based scan skips destroyed or inoperable entries. A positive profile result can therefore persist without a usable matching entry.
- [Mast height](../../src/SPEAR.CEC/CecCapability.cs#L583) returns a negative sentinel for a missing collection. With a present collection but no qualifying entry, supported platform types can receive a position-based estimate with a minimum height. [Reach](../../src/SPEAR.CEC/CecCapability.cs#L518) also has unbounded results for vessel pairs or a positive SATCOM check after validating heights. A numeric estimate or unbounded result is insufficient evidence of working hardware.
- [Diagnostics](../../src/SPEAR.CEC/CecDebugOverlay.cs#L246) can therefore show configured links, zero active entries and positive reach together. This is a possible combination inferred from code. The later screenshots show changing equipment states but do not establish this specific combination.

## Lifecycle and reporting recommendations

`BaseSystem` implements `INotifyPropertyChanged` for properties including `CurrentDamageType`, `BiggestDamageType` and `Repairable`. Observe `IsOn` and `Inoperable` through their reactive values. The inspected ordinary repair path writes state directly. No dedicated repair-complete notification was identified there. `damageSummary.IsRepairing` samples an integrity increase in `OnUpdate` and cannot certify completion. `ObjectBase.RepairAllSystems` calls `DebugRepair`, which differs from ordinary compartment repair.

`BaseSystem.SaveStateToFile` and `LoadStateFromFile` handle integrity, inoperability and power with campaign-specific exceptions. For future diagnostics, read a fresh snapshot after load or instance replacement, detach old observers and refresh profile provenance after [profile reload](../../src/SPEAR.CEC/CecExternalProfileLoader.cs#L356). Compare settled snapshots because individual state writes can occur separately.

| Observed state | Suggested display |
| --- | --- |
| Profile only or ambiguous instance mapping | Configured · condition unknown |
| Operable, off, no destruction | Off · cause unknown |
| Inoperable and eligible for ordinary repair | Unavailable · repair possible |
| Damaged and excluded from ordinary repair | Show damage grade and “No ordinary repair” separately from on/off state |
| Previously inoperable, now operable and no longer destroyed | Restored · show current on/off state separately |

Keep the last transition unknown on first observation. Only attribute a shutdown to an operator when there is independent evidence. Do not extrapolate the compartment repair routine to every object type.

## Verification and decisions

- `python tools/generate_cec_tables.py --check` matched generated data with zero unmapped entities and zero missing matrix pairs. `dotnet run --project tests/SPEAR.CEC.Tests -c Release` passed 12 of 12 [profile tests](../../tests/SPEAR.CEC.Tests/Program.cs). Neither check exercises runtime damage or UI refresh.
- Read-only `seapower-qa.get_game_status` returned “No connection could be made because the target machine actively refused it.” No mission, component state or UI was verified. No game state was changed.
- Still open: which profile entries have independent runtime instances, whether duplicate names can be resolved across reloads, and whether available QA reports expose per-instance recovery. A future read-only comparison needs the same instance before and after an independently confirmed change, plus a separate ordinary off observation. Record profile source, component flags, damage grade, repair eligibility and displayed counts. Leave missing fields unknown.

### Decisions recorded 2026-12-12

- **Approved for diagnostics** — Show **Configured** and **Observed** side by side. Label estimates explicitly as **Fallback**.
- **Subsequent gameplay decision** — The player chose a [simulated unit-wide CEC outage](README.md#simulated-cec-module) for any reported radar damage, including one damaged entry among several. The native component-to-link relationship remains unknown.

## Diagnostics implementation

The investigation above describes the original revision. The [updated overlay](../../src/SPEAR.CEC/CecDebugOverlay.cs) now compares a selected platform's configured profile with its current sensor list. No gameplay decisions use the [display state](../../src/SPEAR.CEC/CecEquipmentStatus.cs).

- **Observed** counts all sensor slots with a readable entry. Missing entries are unknown. An absent, empty or entirely unreadable list shows unknown. Slot numbers distinguish repeated names within a snapshot and are not persistent IDs. This list does not establish which components provide a particular link.
- **Show sensor details** reports one state per entry. Destroyed takes precedence over inoperable, then on or off. The panel shows current values only. A recovered entry that remains off reads **Off**. No repair history or cause is inferred.
- **Fallback** marks default profiles, nearest-contact substitution and modeled values used in place of direct observations. A horizon or reach estimate carries the label even when it uses a measured position. Unlimited reach describes a model assumption. Missing mast or reach data shows **Unknown**. Link health remains unknown because there is no verified per-link mapping.

### Offline verification and player acceptance

The isolated build based on dbdb05b passed table parity and the Core, IR, EW and CEC suites. The [16 CEC tests](../../tests/SPEAR.CEC.Tests/Program.cs) include four checks for state precedence, repeated and missing entries, recovery while off and estimate labels. The compiler reported MSB3277 reference conflicts for System.IO.Compression and System.Net.Http in the game project and System.Threading.Channels in the CEC tests. These runs exclude pending EW changes in the main checkout.

The player passed all 11 [manual checks](CEC_MANUAL_TEST.md) on 2026-12-12. The screenshots show separate states for repeated names and a change from Inoperable to Off while the configured profile stayed unchanged. The player confirmed the repair and estimate checks. Mapping individual entries to link health remains open.
