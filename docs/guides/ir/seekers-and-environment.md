# IR Seekers, Sensors & Environment

DynamicIR upgrades infrared search-and-track (IRST) sensors, IR missiles, flares, and environmental effects.

<!-- Future screenshot: Chase-the-Sun seeker spoofing or IRST long-range detection -->

## IRST & FLIR Sensors

- **Realistic detection ranges:** Removes the vanilla 15 nmi cap on infrared sensors so high-altitude jets and afterburners can be detected at realistic long ranges.
- **All-aspect tracking:** Modern dual-band IRST systems can detect dry-power fighters head-on, while older sensors rely more on rear aspect or afterburner plumes.

## IR Missiles, Flares & DIRCM

- **Seeker generations:** Models early rear-aspect seekers, all-aspect cooled seekers, IRCCM seekers, and modern imaging infrared (IIR) seekers.
- **Dynamic flare resistance:** Afterburning targets are harder to spoof with flares; cutting throttle to dry/idle helps flares pull the seeker off.
- **DIRCM protection:** Aircraft equipped with Directional Infrared Countermeasures actively degrade incoming IR missiles.

## Weather, Sea Glint & Chase the Sun

- **Day vs. night:** Clear night skies improve infrared contrast and detection range.
- **Look-down clutter:** Sunlit ocean glare and cloud decks reduce look-down IR performance.
- **Chase the Sun:** Flying directly toward the sun can spoof older IR missiles into locking onto solar glare, while modern imaging seekers remain immune.

---

[← Back to DynamicIR Guide](../ir.md) · [Technical Reference (IR Reference & Calibration)](../../internal/IR/Standalone/README.md)
