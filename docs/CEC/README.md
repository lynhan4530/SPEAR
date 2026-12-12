# CEC_mod

[All SPEAR documentation](../README.md)

Add CEC design notes, reference files, and test reports directly to this folder.

- [SPEAR source](../../src/SPEAR.CEC/)
- [Four-mod integration and QA](../Shared/AIO_INTEGRATION.md)
- [Peer link discovery](../Shared/CEC_LINK_DISCOVERY.md) — what CEC, EW and QA can verify
- [Offline tests](../../tests/SPEAR.CEC.Tests/)
- [Module damage discovery](MODULE_DAMAGE_DISCOVERY.md) — equipment state, repair and CEC reporting

## Equipment diagnostics

[CEC 01 manual test table](CEC_MANUAL_TEST.md) · [Mission INI](../../tests/manual/SPEAR-CEC-01-Equipment-Diagnostics.ini)

Select a platform and press **Alt+F10** or **Ctrl+F10**. **Configured** shows the profile source, tier and links. **Observed** summarizes the current sensor list. Open **Show sensor details** to see individual entries. See the [display conventions and acceptance checks](MODULE_DAMAGE_DISCOVERY.md#diagnostics-implementation).

**Game configuration** shows the selected unit's loaded record count and platform tier. **Show game configuration** expands its library entries, including Workshop contributions. The game and SPEAR use different tier scales. An omitted source flag is marked as a default. **Link health unknown** remains independent of both configuration and EW results.

## Generate CEC tables

Edit the [seven CSVs](../../data/cec_tables/) in SPEAR. Run `python tools/generate_cec_tables.py --verify` for CSV diagnostics, then `python tools/generate_cec_tables.py` to regenerate and `python tools/generate_cec_tables.py --check` to check parity without writing. Commit the generated [SPEAR.CEC source](../../src/SPEAR.CEC/CecDataTables.g.cs) with its inputs. The [external profile template](../../workshop/cec_profiles.template.ini) remains optional.

## Standalone documentation

Snapshot from [CEC_mod](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [Modder guide](Standalone/docs/MODDER_GUIDE.md)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [HANDOVER.md](Standalone/HANDOVER.md)
- [knowledge.md](Standalone/knowledge.md)
- [README.md](Standalone/README.md)
- [TASK_CEC_MODULE_DAMAGE.md](Standalone/TASK_CEC_MODULE_DAMAGE.md)
- [TASK_DYNAMIC_RCS.md](Standalone/TASK_DYNAMIC_RCS.md)
- [TASK_PLA_DATALINK_REFACTOR.md](Standalone/TASK_PLA_DATALINK_REFACTOR.md)
- [test_case.md](Standalone/test_case.md)
