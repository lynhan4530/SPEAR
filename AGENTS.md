# SPEAR contributor guide

SPEAR is a modular realism suite for *Sea Power: Naval Combat in the Missile Age*. Start with [SPEAR Vision and Architecture](SPEAR_VISION_AND_ARCHITECTURE.md) for pillar responsibilities, rollout stages, and open decisions. The four-mod AIO is in development. Check the current tree before citing a build command, test case, or implemented feature.

## Work in roadmap order

- **Stage 1.** Ship the four existing mods in one SPEAR package. Integrate in the order below, preserving gameplay, data, and settings. Verify the finished AIO with all four standalone copies disabled. During migration, each built-in must yield when its standalone copy owns the same hooks.

  | Pillar | Primary development checkout | Standalone checkout |
  | --- | --- | --- |
  | RCS | SPEAR, under `src/SPEAR.RCS` and `data/rcs_tables` | `G:\Project\SP_DynamicRCS` |
  | IR | `G:\Project\DynamicIR` | `G:\Project\DynamicIR` |
  | CEC | `G:\Project\CEC_mod` | `G:\Project\CEC_mod` |
  | EW | `G:\Project\DynamicEW` | `G:\Project\DynamicEW` |

- **Stage 2.** Bring Radar and Seeker onto the shared Core after the four-mod release. Keep the Seeker prototype available for this stage.
- **Stage 3.** Extend EW with player warnings, then add Guns and CIC as independent pillars. CIC must honor the game's OODA difficulty settings.

Move primary development to SPEAR as each pillar is integrated. Make shared Core, package, and cross-pillar changes in SPEAR. Use a standalone checkout for its own releases or hotfixes. If a fix belongs in both editions, port and verify it in both repositories. Update this table when a pillar changes ownership. Record accepted changes to scope or rollout in the blueprint.

## Engineering conventions

- Target Unity 2022.3 Mono and .NET Standard 2.1 for the plugin, with BepInEx 5.4.21, Harmony 2.2, and Anchor Chain. Use .NET 8 for offline tests.
- Put shared classification, per-tick environment and geometry caches, Harmony entry points, settings, and diagnostics in Core. Classify vanilla and Workshop content at load time using game data. Leave their `.ini` files untouched.
- Give each behavior one owner. Route shared hooks through Core and detect loaded standalone plugins so each effect is applied once. Keep all eight pillars independently switchable. A disabled pillar should incur zero update cost.
- Keep hot loops on the main thread and allocation-free. Reuse per-tick results and avoid LINQ, closures, heap allocations, and per-frame raycasts in update paths.
- Use the shared F10 hub for settings, presets, and diagnostics. Integrate player controls with the native game UI. Check existing standalone UI registrations before choosing a window ID or menu slot.
- Verify game symbols and data fields against the target build and representative game or Workshop content. Cite public sources for factual claims and label gameplay estimates in design notes. Explain player-visible changes in plain English.

## Verify playable changes

1. Finish the agreed integration before starting in-game QA. Before staging, run the applicable offline checks and record the build under test.
2. Batch the in-game checks through the SeaPowerAgyMCP declarative `run_qa.ps1` runner. For each migrated pillar, verify the built-in behavior, its disabled state, and ownership when the standalone is also enabled. Compare the built-in and standalone in the same fixture.
3. Keep physics at or below 10× during checks. Inspect error logs, compare FPS under the same scenario, and inspect screenshots for visible changes. Report pass/fail and measured results. Identify any checks that could not run.
4. Keep development bridges and QA tools outside Workshop staging folders. Use SPEAR-specific build artifacts and test cases as they become available.
