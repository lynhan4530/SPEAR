# CEC Module Damage Discovery

Determine whether Sea Power exposes the fitted combat systems, sensors, onboard systems, and missile components that provide CEC functions, and whether those components can become inoperable independently during a mission.

## Investigation

1. Pick one CEC-capable ship and one compatible aircraft and missile from the current tables. Record the exact unit and equipment IDs. Trace how each definition loads and check whether a terminal, antenna, or datalink carrier appears as a distinct runtime component or is represented only by a profile flag or proxy sensor.
2. Trace the engine's module damage path. Record which components can be damaged, which runtime state changes, and whether the game exposes a damage or repair event. Use radar shutdown as a control so an operator turning a sensor off is distinguishable from damage. Record what can actually be observed on an airborne missile.
3. Follow those signals into CEC's existing eligibility, link reach, and handoff checks. Check whether losing a terminal removes only the functions it provides, whether a surviving link can still be used, and whether any profile or antenna fallback masks the loss.
4. If live QA is available, use `seapower-qa` to compare the intact setup with one verified component failure while the rest of the unit stays operational. Record the component state, CEC status, and effect on a new cooperative engagement or an active in-game handoff. If QA cannot isolate that component, record the limitation and label the result as source-only.

Start with [the game engine reference](docs/kb/03_GAME_ENGINE_REFERENCE.md), [CEC capability checks](CecMod/CecCapability.cs), and [the handoff patch](CecMod/Patches/HandoffPatch.cs). Treat Dynamic EW's existing datalink jamming as a separate variable and keep it disabled for the damage comparison.

## Done when

- A short evidence table records each tested component's fitted state, damage signal, and observed CEC behavior, with source references or QA evidence.
- The findings identify where Sea Power exposes a reliable component-level damage signal and where CEC would still need a profile fallback. Record any design choice that needs user input before implementation.
