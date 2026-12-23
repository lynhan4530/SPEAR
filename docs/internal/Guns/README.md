# Guns and CIWS

[Documentation index](../../README.md) · [Stage 3 scope](../../../SPEAR_VISION_AND_ARCHITECTURE.md#4-phased-rollout-roadmap) · [Crew and OODA contract](../Shared/CREW_SKILL.md)

**Discovery only.** SPEAR has no Guns implementation in this baseline.

1. [Vanilla engine and real-world comparison](GUNS_DISCOVERY_AND_ANALYSIS.md) covers the installed build, stock ship inventory, reference systems and evidence for each gap.
2. [Proposed roadmap and acceptance cases](GUNS_ROADMAP.md) identifies what to measure first and when to leave native behavior intact.
3. [Phase 0 verification plan](PHASE_0_VERIFICATION_PLAN.md) and [test sheet](../../../tests/manual/SPEAR-Guns-00-Verification.md) define the baseline comparison and evidence needed before a fix.
4. [First review mission guide](../../../tests/manual/SPEAR-Guns-00-First-Review.md) maps the ten initial cases to 14 original-content scenarios. [Vanilla screening results](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) cover all ten. SPEAR remains unrun.
5. [Phalanx ammunition accounting](CIWS_AMMUNITION_ACCOUNTING.md) traces the vanilla firing loop and shows why a short burst can leave ammunition uncharged.

Keep new Guns work independent of ExtendedGuidance. Check the installed build again before using the line references.
