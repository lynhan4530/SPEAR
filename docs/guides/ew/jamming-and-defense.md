# Jamming, Missile Defense & EW Tactics

## Why This Exists

In vanilla *Sea Power*, electronic warfare often feels blunt: jammers act like simple omnidirectional bubbles, Cold War dishes and modern AESA arrays react too similarly, and jammed missiles abruptly dive into the sea at a fixed 3 nmi threshold.

DynamicEW rebuilds radar and radio electronic warfare into a directional, era-aware tactical system that applies **100% symmetrically to both player and AI forces**.

<!-- Future screenshot: Tactical Map EW Overlay showing directional jamming corridors and escort bubble -->

## Directional Corridors & Era Separation

Real jamming is about pointing finite power in the right direction—and fighting against the era of the enemy radar:

- **Directional jamming corridors:** Offensive jammers project focused beams along a bearing. Enemy radars staring straight into your corridor suffer heavy range loss, while flanking radars outside the corridor stay largely unaffected.
- **Cold War vs. AESA burn-through:** Legacy Cold War dish radars suffer severe mainlobe degradation (~70–85% range loss) and sidelobe bleed on the flanks. Modern AESA radars resist jamming much better (~35–55% mainlobe loss) with strong sidelobe rejection.
- **Friendly EMI:** Jamming on the same frequency band as nearby friendly radars can degrade your own sensors too. Separate your bands, adjust ship positions, or let **Shot Caller** deconflict them.
- **Strict EMCON & auto-defensive ECM:** Strict EMCON blocks all jamming (including self-defense ECM) so you never accidentally give away your position. Outside EMCON, defensive ECM turns on automatically against inbound radar missiles and shuts off cleanly once the threat passes.

## Terminal Missile Defense & Escort Bubbles

- **Realistic soft-kills:** Jammed missiles no longer plummet into the ocean at a hard 3 nmi line. Instead, DynamicEW models continuous burn-through, vector steering errors (wide misses), and unified **[jammer + chaff seduction](../seeker/physical-chaff.md#6-unified-jammer--chaff-seduction--honest-home-on-jam-spearew)** that walks seeker gates into nearby physical chaff blooms and active decoys.
- **Escort bubbles & Jammer Surge:** Escort aircraft (like EA-6B or EA-18G) project a protective cover bubble around nearby strike aircraft. When you need extra power during a critical push, trigger **Jammer Surge** for a temporary boost—just watch the thermal cooldown afterward.
- **Datalink jamming & triangulation:** Jammers can disrupt enemy CEC peer links, while two or more friendly ships or AWACS receiving enemy jammer strobes automatically cross-triangulate a fuzzy track onto your tactical map.

## Airborne Power, 3D Geometry & Cooperative EW

Airborne electronic attack introduces real-world flight and power constraints:

- **Power & fuel trade-offs:** Ram-air turbine (RAT) pods generate more jamming power at higher airspeeds and add modest fuel drag—especially in Surge. Choose between **Auto Split**, **Full Corridor**, and **Eco Loiter** depending on your mission.
- **True 3D elevation cones:** Jamming respects 3D elevation geometry, including overhead cones of silence, gentle bank masking during hard turns, and the difference between 2D fan-beam and 3D pencil-beam radars. Modern AESA pods can even split into up to three simultaneous beams against separate threats.
- **Shot Caller & Racetrack Orbit:** Turn on **Shot Caller** to let flights or ship groups automatically divide threats and bands without overlapping or causing friendly EMI. Use **Racetrack Orbit** to keep standoff EW aircraft flying clean broadside orbits—and whenever you issue a manual order, **Player Priority** locks your choice immediately until you click **Return to Shot Caller**.

## Tactical Takeaways

- **Flank the jamming corridor:** If an enemy standoff jammer is blinding your lead destroyer, position an AWACS or picket ship off-axis so it looks past the jamming beam.
- **Combine chaff with ECM:** Against modern radar-guided anti-ship missiles, jamming alone may not break lock—pairing ECM with timely chaff clouds dramatically raises your soft-kill odds.
- **Keep EW escorts in formation:** Strike aircraft straying outside an escort jammer's cover bubble lose its screening protection immediately.

## In-Game Controls

- **Unit EW Controls:** Select a friendly unit → **Radio Routine → Electronic Warfare** for emitter power, Stealth/Balanced/Burn-Through posture, pod modes, and Shot Caller.
- **Map EW Overlay:** Click the bottom-right **EW** button (or press **Alt+E**) to visualize corridors, bubbles, and coverage.
- **Diagnostics:** Press **Ctrl+Shift+F12** (or **F10 → SPEAR → Diagnostics** beside EW) for global telemetry and settings.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (EW Overview & Phases)](../../internal/EW/Standalone/Task/OVERVIEW.md)
