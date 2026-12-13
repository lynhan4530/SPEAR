# Missiles & Warships RCS

DynamicRCS applies realistic radar reflection rules to both incoming weapons and surface ships.

<!-- Future screenshot: Stealth warship bow-on vs. broadside RCS comparison -->

## Missiles & Rocket Plumes

- **Aspect matters:** Missiles present a tiny cross section nose-on and a larger return from the side.
- **Boost & sustainer plumes:** Actively burning rocket and ramjet motors create an ionized exhaust plume that boosts radar reflection from the side and rear.
- **Unpowered coast:** Once a booster burns out and a missile coasts (or cruises on a turbojet), its plume signature drops away.
- **Chaff clouds:** Chaff and decoys stay volumetric and do not thin out by aspect.

## Surface Ships & Stealth Hulls

- **True bow-vs-beam shaping:** Modern stealth warships present a much smaller radar signature bow-on than broadside, with realistic broadside specular flashes and slightly higher stern returns.
- **High-altitude look-down fix:** High-flying AWACS or fighters looking down at a bow-on ship no longer cause false broadside RCS spikes.
- **Battle damage & fires:** Structural hull damage, active fires, and listing degrade stealth shaping—making damaged stealth ships significantly easier to spot on radar.

---

[← Back to DynamicRCS Guide](../rcs.md) · [Technical Reference (Physics & Integration)](../../internal/RCS/INTEGRATION.md)
