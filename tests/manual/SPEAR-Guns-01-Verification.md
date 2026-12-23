# CIWS firing and ammunition · Candidate review

**Gameplay pending.** The offline checks below use code and isolated fixtures. This candidate has never been run in Sea Power during this review. The [earlier vanilla observations](SPEAR-Guns-00-Vanilla-Results.md) remain separate.

Use the [original 14 missions](SPEAR-Guns-00-First-Review.md) unchanged. Where the table says **setup needed**, use the named card in the [full case sheet](SPEAR-Guns-00-Verification.md) when live testing is authorized. No new mission or observation tools are included.

Keep the same game version and difficulty across stock, pre-Guns SPEAR and the candidate. Run at 1× first. Use fresh starts except in B05. Check the actual armament and the candidate log for a qualified mount. After the setup trial, collect three valid repeats per condition. Allow at least 20 mission seconds for shots to settle. Exclude competing defenses. See the [comparison rules](../../docs/internal/Guns/PHASE_0_VERIFICATION_PLAN.md).

| Test case | How to test | Condition | Expected result | Status |
| --- | --- | --- | --- | --- |
| Q01–02, A01 · Ticonderoga | Run 01, then 02. Compare the port gun, reserve and Weapon Report before and after. | Quiet ship for 30 s, then one Block 0 firing. | No idle change. Expect 50 rounds per second of confirmed firing. | Offline verified (rate and report arithmetic). Live pending |
| A02–03 · Short bursts | Compare 03–05 with matching measured firing times. | One continuous burst and repeated interruptions. | At exactly 0.48 s of active fire, expect 24 rounds either way. A hostile window alone cannot prove this. | Offline verified (split and continuous). Live pending |
| A04–05 · Bunker Hill | Use 13 and compare with 12. Establish one mount’s firing timeline separately. | Block 1 at 75 rounds/s, Block 0 at 50. | At 0.48 s expect 36 versus 24. Full volleys of 375 and 250 each require 10 s cooling. | Offline verified (math). Live pending |
| A06 · Udaloy and Kanin | Use 07–08 on Udaloy. Repeat with Kanin under the Air card. | Follow the approach through 1,600 m and back out. Kanin setup needed. | AK-630 ranging stops at 40, volley at 400. AK-230 uses 100 without AK-630 ranging. No stalled or negative cycle. | Offline verified (limits). Live pending |
| B01, I02 · Clock | Pause during fire in 02 and cooling in 06. Repeat at effective 5×. | Two samples ten real seconds apart. Verify actual time scale. | Frozen while paused. Resume without a repeated charge. A compressed run forced to 1× stays unverified. | Offline verified (tick and duration cases). Live pending |
| B02–03 · Bristol | Use the Surface card. Force a partial reload, divert the reserve to the other Oerlikon, then replenish. | Setup needed. Check one shared magazine, 60 ready per mount. | Transfers do not count as fire. The first gun retains its fractional progress. No negative reserve. | Offline verified (native transfer fixture). Live pending |
| B04 · Availability | Disable an aligned gun and repeat with damage, then restore. Try automatic and ordered fire. | Setup needed. Check the actual mount state. | No fresh fire while unavailable. Earlier shots may still arrive. Verify reacquisition and cooldown. | Offline verified (guards). Live pending |
| B05 · Save | Save after partial firing and during reload. Compare restored, uninterrupted and fresh starts. | Setup needed. Include onboard Udaloy and magazine-fed Kara. | A mount with 1,900 left contributes 1,900 to the restored total. No replay of a prior debit. | Offline verified (INI fields and rebuild). Live save pending |
| B06 · Target switch | Use 09–10 and an A-only control. Follow the same mount from A to B before the first arrival. | Need distinct target IDs, firing and arrival times, and kill credit. | A cannot stop B or give B its hits. Record any lost A tail. | **Open** (one native flight target). Live pending |
| C01–02 · Velocity | Compare Udaloy with Kara on the Surface and Air cards. Check Kanin separately. | Setup needed. Stationary shooter first, then moving. | Both AK-630 paths use 900 m/s relative to the mount. Kanin uses 1,050 m/s. Check collider, blast point and repeat hits separately. Air calculation unchanged. | Offline verified (input and code paths). Live pending |
| D01–E03, G01, H02, I01 · Controls | Reuse 07–14 and remaining setups in the full case sheet. | Director sharing, Mk 45, fuzes and 20 eligible inbound trials per profile. | Report interference, changes to attempts, wrecks and outcomes. No kill quota. | Pending |

In **Pause menu → Weapon Report → Our Weapons → By Combat Units → Values**, record the fired count separately from attempts in parentheses. Count a shared reserve once. Use actual firing steps as the independent measure. If only flashes, triggers or inventory changes are observable, mark the timing comparison inconclusive.

Keep this build unmerged until the release checks and manual review are complete.
