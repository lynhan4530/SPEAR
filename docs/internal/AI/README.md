# AI

[All SPEAR documentation](../../README.md)

Add AI doctrine design notes, reference files, and test reports directly to this folder.

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars) · [CIC boundary](../CIC/README.md) · [BMD boundary](../BMD/README.md) · [AirOps](../AirOps/README.md) · [Shared crew skill contract](../Shared/CREW_SKILL.md)

## Boundary with `SPEAR.CIC`

`SPEAR.AI` and `SPEAR.CIC` are separate pillars:

- **`SPEAR.CIC`** owns **perception, prioritization, and delay** — *when and in what order* a crew (player or AI) reacts, orient/threat queues, and autonomous-mount vs. CIC-directed weapon gates.
- **`SPEAR.AI`** owns **active tactical execution and doctrine** — *what* AI-controlled units choose to do to exploit or survive SPEAR's physics across all pillars (without silently overriding manual player orders).

## Planned Scope

- **Defensive notching / beaming:** Triggered only after threat perception (`SPEAR.EW` RWR / sensor awareness) and `SPEAR.CIC` + `CrewSnapshot` reaction delay; targets Doppler-gated threats only (not CW/non-Doppler radars or passive IR/IIR seekers), honoring real turn rates and energy loss.
- **Cross-pillar survival & signature discipline:** EW/EMCON/chaff timing (`SPEAR.EW`), stealth aspect & weapon-bay discipline (`SPEAR.RCS`), IR/afterburner management (`SPEAR.IR`), and ASW tactics (`SPEAR.Sonar`).
- **Strike & mission doctrine:** Weather-aware strike profiles (descend below overcast for LGB/TV or select all-weather ordnance), optimal glide-weapon release envelopes (e.g. `AGM-123` standoff range vs. turn rate), coordinated buddy-lasing, and smarter tanker/CAP/escort positioning.

## Realism & Compatibility Policy

- Never implement omniscient or instant arcade dodging; AI reacts only to information its sensors/RWR/datalinks actually possess, after crew reaction delay.
- Do not add cross-mod compatibility with *ExtendedGuidance*.
