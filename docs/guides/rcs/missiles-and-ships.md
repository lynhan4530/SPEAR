# Missiles & Warships RCS

## Why This Exists

Vanilla *Sea Power* treats missiles and ships with simplified radar shortcuts. Rocket motors burning brightly during boost add zero radar reflection, stealth warships often inherit generic 50% bow-to-beam ratios, and a warship burning with heavy topside battle damage keeps the exact same pristine stealth signature it had before the battle began.

DynamicRCS brings realistic radar scattering to both incoming weapons and surface combatants.

<!-- Future screenshot: Stealth warship bow-on vs. broadside RCS comparison in RCS Diagnostics -->

## Missiles, Rocket Plumes & Chaff

A missile's radar signature changes dramatically across its flight profile:

- **Nose-on vs. beam aspect:** Approaching head-on, a missile presents only its tiny nosecone. Viewed from the side, its cylindrical body and stabilizing fins reflect much more radar energy.
- **Boost & sustainer plumes:** While a solid-rocket, ramjet, or hypersonic motor is actively burning, its ionized exhaust plume acts like a radar reflector—multiplying side and rear RCS by roughly **2.8×–3.5× during boost** and **1.7×–2.2× during sustainer burn**. From straight ahead, the missile body shields most of the plume.
- **Unpowered coast & stealth cruise:** Once the booster burns out, the plume signature disappears. Subsonic turbojet and stealth cruise missiles (such as Harpoon, Tomahawk, LRASM, or JSM) only show a brief boost plume if surface-launched with a solid booster, then cruise cleanly without a plume.
- **Chaff clouds:** Chaff and decoys represent volumetric dipole clouds and intentionally do **not** shrink with aspect angle — and because SPEAR models physical chaff blooms against your unit's live aspect RCS, turning bow-on directly helps chaff outshine your hull (see [Physical Expanding Chaff & Active RF Decoys](../seeker/physical-chaff.md#3-direct-synergy-with-live-radar-signatures-spearrcs)).

## Surface Ships & Stealth Hulls

DynamicRCS fixes how radars see surface ships at every altitude and heading:

- **True bow-vs-beam shaping:** Modern stealth warships are shaped to present a fraction of their broadside signature when pointed bow-on (roughly 10%–22% of broadside), with sharp specular flashes when viewed dead broadside and slightly elevated returns from the stern/transom.
- **Horizontal-plane fix for AWACS:** Ship aspect is evaluated strictly in the horizontal plane so high-altitude AWACS or fighters looking down at a bow-on ship no longer trigger false broadside spikes.
- **Battle damage & active fires:** Structural hull damage, raging compartment fires, and heavy listing ruin angled stealth panels and turn jagged metal into corner reflectors. Under heavy damage and fires, stealth hulls degrade the most (up to **3.8×–5.0×** RCS), reduced-LO hulls degrade moderately (**2.1×–3.0×**), and conventional ships degrade mildly (**1.3×**).

## Tactical Takeaways

- **Point your bow at the threat:** Keeping a stealth frigate or destroyer angled bow-on toward enemy maritime patrol aircraft or hostile radar pickets buys meaningful reaction time before detection.
- **Spot launches during boost:** Enemy missiles are easiest to detect from off-axis sensors while their rocket boosters are still burning—flanking AWACS or picket ships can catch boost plumes earlier than a ship staring straight down the missile's nose.
- **Damaged stealth ships lose their cloak:** Once a stealth warship takes hits and catches fire, assume enemy radars can see it much farther out until fires are controlled.

## In-Game Controls

- Press **Ctrl+Shift+F9** (or open **F10 → SPEAR → Diagnostics** beside RCS) and select any ship or missile to inspect its live RCS breakdown.

---

[← Back to DynamicRCS Guide](../rcs.md) · [Technical Reference (Physics & Integration)](../../internal/RCS/INTEGRATION.md)
