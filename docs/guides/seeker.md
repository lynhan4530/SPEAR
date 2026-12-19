# SPEAR Seeker

Realistic missile seeker physics across active radar (`ARH`), semi-active radar (`SARH`), and radio-command (`CMD`) guidance — replacing vanilla dice rolls and live-position cheats with real-world clutter, kinematics, blind INS coasting, and physical countermeasures.

## Feature Guides

- **[Physical Expanding Chaff & Active RF Decoys](seeker/physical-chaff.md)** — Zero-dice physical chaff blooms, wind drift, aerodynamic drag, Doppler velocity filtering, aspect-RCS synergy, active ship-Doppler repeaters (`Nulka`), EW jammer-to-chaff seduction, and smooth centroid pull into blind INS reacquire.
- **RF Propagation (Look-Down, Doppler Notch & Sea-Skimmer Multipath)** — Sea/land look-down clutter, monostatic & bistatic Doppler notching, Rayleigh sea-skimmer multipath fading, and Sea State 3+ wave-crest shadowing. *(Full player guide coming soon.)*
- **Antenna Kinematics, Blind 3D INS Coast & BOL Salvo Spread** — True mechanical vs. AESA aperture scan loss, cited gimbal limits, zero-cheat blind 3D INS extrapolation with IMU drift, post-pitbull datalink cueing (`[DL CUE]`), and launch-time Bearing-Only salvo sector staggering. *(Full player guide coming soon.)*

## Quick Controls

| Control / Panel | What It Shows |
| --- | --- |
| **Native Missile Seeker Panel** | Click any in-flight RF missile to see its seeker tier (`Adv Digital`, `AESA`, etc.) and live tags: `[CHAFF]`, `[DECOY]`, `[JAM+CHAFF]`, `[CENTROID]`, `[GIMBAL LIMIT]`, `[DL CUE]`, `[COASTING]`, `[NOTCH]`, `[MULTIPATH]`, `[LOOK-DOWN]`, `[BOL GATE]`. |
| **`Ctrl+Shift+F7`** | Opens **SPEAR Seeker Diagnostics** with live sea state, wind speed, active physical chaff clouds, seduction/coast/gimbal counters, **`BALLISTIC`** abort state, live airborne radial velocity vs. notch gate (`Vr/gate`), and external profile reload. |
| **Optional Modder Overrides** | Drop a `seeker_profiles.ini` (or `seeker/*.ini`) into a mod folder using the template to add custom RF seekers or countermeasures. |

---

[← Back to SPEAR Documentation](../README.md) · [Technical Reference (Internal Seeker Specs & Test Sheets)](../internal/Seeker/README.md)
