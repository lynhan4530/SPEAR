# Auto-EW Crew manual verification

Use a reserved SPEAR session with standalone EW disabled. Record build, mission, unit ID, crew tier and mission time. Open **Radio Routine → Electronic Warfare** and **Ctrl+Shift+F12** diagnostics. Allow a full [review interval](EPIC_2_AUTO_EW_CREW.md#simulation-rules) before scoring. All cases are pending live verification.

| Case | Action | Expected evidence |
| --- | --- | --- |
| AE-01 | Select eligible and ineligible units. Change all three Fleet defaults. Inspect an unassigned AI unit. | Eligible player starts OFF. Ineligible unit has no toggle. AI starts automatically and its baseline stays Balanced / Wide / Auto. |
| AE-02 | Enable one member, hover and use Apply Grp. Repeat with OFF. | Amber ON, countdown and last action display without clipping. Only eligible player formation members follow. No added scrollbars. |
| AE-03 | Change each delegated control using the tab and HUD. Toggle a nose radar manually. Try Unlock, Reset to Fleet Policy and OFF → ON separately. | Only touched controls lock. Mode and focus lock together. Each release path clears locks. |
| AE-04 | Compare tiers 0 and 4. Pause, resume and introduce C2 disruption. | Countdown freezes on pause. Elite review is earlier. C2 flag appears and remaining wait grows. |
| AE-05 | Compare clear, contact, ≥25% jam loss, off-axis contact and capped fighter conditions. | Stealth → Balanced → Burn-Through. Off-axis contact or bus cap prevents Burn-Through. |
| AE-06 | Compare absent, unidentified and identified plotted tracks. Observe a probable ARM during Burn-Through and a Part A site cycling through silent phases. | No response to hidden tracks. Observable cues trigger urgent Balanced. No crew radar enable during Part A control. |
| AE-07 | Compare solo focus with a Shot Caller assignment. Observe RF inbound ranges of 25, 15 and 12 nm, then clear the track. Repeat in pure C2 Attack. | Solo switches to Seekers. Assigned member yields until ≤12 nm, then hands back. Pure C2 retains its bands. |
| AE-08 | Compare idle, screened and two-bearing airborne jamming with two pods. Bring hostile air within 15 nm or cease jamming. | Eco Loiter, Full Corridor and Auto Split appear in order. Fighter nose radars restore only from the crew snapshot. |
| AE-09 | Repeat Quiet Jamming with a previously off sensor, an inoperable sensor, a manual lock and strict EMCON. | No unauthorized enables. Crew orders do not create player locks or Part A manual overrides. |
| AE-10 | Observe Surge at 40%, midrange and 85% heat, then during cooldown. Destroy the unit and reload at an earlier mission time. | Starts only with radiation and need, holds in range, cuts at threshold and respects overheat. Counters and locks reset on rewind. Check steady-state tick allocations in the profiler. |
