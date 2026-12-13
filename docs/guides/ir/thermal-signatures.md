# Thermal Signatures & Engines

## Why This Exists

In vanilla *Sea Power*, infrared (IR) signatures are mostly flat numbers that barely react to throttle settings, altitude, or battle damage. An aircraft slamming into full afterburner, a supersonic interceptor heating its nose at Mach 2, and a burning warship with raging deck fires all look far too uniform to infrared sensors.

DynamicIR replaces those flat values with a unified **dual-band thermal engine**:
- **MWIR (3–5 µm):** Dominated by extremely hot, localized sources—jet exhaust plumes, afterburners, rocket motors, and active ship fires.
- **LWIR (8–12 µm):** Captures cooler, broad-surface warmth—heated aircraft skins, warm warship hulls, and cooled stealth exhausts.

<!-- Future screenshot: DynamicIR inspector showing dry vs. afterburner thermal breakdown -->

## Aircraft, Afterburners & Thermal Inertia

How hot your aircraft looks depends on *how* you fly it, not just what type of jet it is:

- **Dry power vs. afterburner:** Lighting the afterburner causes a massive jump in infrared intensity, especially from behind—turning a fighter that was nearly invisible head-on into a beacon detectable tens of miles away.
- **Spool-up and cool-down lag:** Heat does not vanish the instant you pull the throttle back. Afterburner plumes take roughly **2.5 seconds** to spool up and **8–9 seconds** for hot nozzles and residual heat to cool back down to dry levels.
- **Supersonic skin heating:** Above **Mach 1.5**, air friction heats an aircraft's nosecone and leading edges so much that even a head-on sensor can pick up the thermal glow.
- **Stealth & cooled exhausts:** Modern 4.5-gen reduced-IR fighters, 5th/6th-gen stealth jets with S-ducts and cooled nozzles (like the F-35, F-22, and J-20), and dorsal-shielded flying wings (like the B-2) suppress their exhaust signatures dramatically compared to Cold War jets.

## Warships, Fires & Helicopters

Infrared physics applies across the entire naval battlespace, not just fighters:

- **Ship propulsion profiles:** Gas turbine destroyers, steam-powered cruisers, diesel vessels, and nuclear/electric hulls each radiate different heat signatures that rise and fall with engine telegraph and speed.
- **Compartment fires:** A damaged warship with active fires develops huge thermal blooms, turning a burning ship into a bright IR beacon against the cool ocean.
- **Helicopters:** Legacy ASW and utility helicopters run much hotter than modern helicopters equipped with Hover Infrared Suppressor Systems (HIRSS) that mix cool air into the exhaust.

## Tactical Takeaways

- **Manage your throttle before the merge:** Pulling out of afterburner early—giving your nozzles 8–9 seconds to cool—can slash enemy IRST detection range and make your flares far more effective.
- **Don't supercruise blindly into IRST cover:** Even in dry power, dashing past Mach 1.5 lights up your nose with aerodynamic friction heat.
- **Stealth still has a rear aspect:** Even a 5th-gen stealth jet becomes much easier to spot on IR if it lights afterburner or shows its tail to a modern dual-band IRST.

## In-Game Controls

- Press **Ctrl+Shift+F11** (or open **F10 → SPEAR → Diagnostics** beside IR) to inspect live thermal breakdowns and status tags (`HOT`, `FIRE`, `LD`, `SUN`) for any selected unit.

---

[← Back to DynamicIR Guide](../ir.md) · [Technical Reference (Thermal Physics)](../../internal/IR/Standalone/docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md)
