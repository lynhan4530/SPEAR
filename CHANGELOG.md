# SPEAR changelog

## 0.2.0 — 2026-12-12

- Made the four-mod AIO the first release milestone. The integration order is RCS, IR, CEC, then EW. Radar and Seeker follow the first release.
- Integrated DynamicRCS as the first built-in pillar. Its simulation code and four profile tables come from standalone revision `ec6a888208e8593f2b52a7de1143d8e9c88d298c`. SPEAR owns its startup, settings, and hooks.
- Added the `[RCS] Enabled` restart toggle. SPEAR yields hook ownership when the standalone RCS mod is active. The built-in diagnostics use `Ctrl+Shift+F9` to avoid CEC's shortcut.
- Kept the Seeker classification prototype available through `[Seeker] EnablePrototype`, which defaults to off.
- Verified the standalone baseline, the disabled profile, and the built-in profile in Sea Power. The five fixture aircraft produced identical RCS diagnostics in the standalone and built-in runs. The built-in registered 17 patched methods with zero patch errors. The build with the updated shortcut passed the automated fixture again. Manual verification of the updated shortcut is pending.

See the [RCS integration notes](docs/RCS_INTEGRATION.md) for packaging, configuration, and the QA fixture.
