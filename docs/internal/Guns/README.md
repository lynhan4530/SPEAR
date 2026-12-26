# Guns and CIWS

[Documentation index](../../README.md) · [Stage 3 scope](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#4-phased-rollout-roadmap) · [Crew and OODA contract](../Shared/CREW_SKILL.md)

**Shipped on `main` (`0.30.0.0`, `[stable]` beta — Phase 1 CIWS discharge accounting + Phase 2 shared fire-control director ownership).** See [CIWS firing and lifecycle](CIWS_FIRING.md) and [Shared fire-control director ownership](DIRECTOR_OWNERSHIP.md) for the implementation, supported fits, offline/live test evidence, and remaining roadmap. [Live verification](../../../tests/manual/SPEAR-Guns-01-Verification.md) covers interrupted bursts, switching, reloads, damage, save restoration, and tracer speed. The sheet separates the Steam `[stable]` results from earlier builds.

1. [Vanilla engine and real-world comparison](GUNS_DISCOVERY_AND_ANALYSIS.md) covers the installed build, stock ship inventory, reference systems and evidence for each gap.
2. [Proposed roadmap and acceptance cases](GUNS_ROADMAP.md) identifies what to measure first and when to leave native behavior intact.
3. [Phase 0 verification plan](PHASE_0_VERIFICATION_PLAN.md) and [test sheet](../../../tests/manual/SPEAR-Guns-00-Verification.md) define the baseline comparison and evidence needed before a fix.
4. [First review mission guide](../../../tests/manual/SPEAR-Guns-00-First-Review.md) maps the ten initial cases to 14 original-content scenarios. [Vanilla screening results](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) cover all ten. The live candidate results are recorded separately above.
5. [Phalanx ammunition accounting](CIWS_AMMUNITION_ACCOUNTING.md) traces the vanilla firing loop and shows why a short burst can leave ammunition uncharged.
6. [Shared fire-control radar](SHARED_FIRE_CONTROL.md) shows how two targets can receive one radar's help and why ending a gun task can disrupt other users.
7. [Source review of the remaining gaps](GUNS_SOURCE_REVIEW.md) covers surface collisions, disabled mounts, pending rounds, target knowledge, aim corrections, loading, fuzes and wrecks.
8. [Phase 1 implementation plan](PHASE_1_IMPLEMENTATION_PLAN.md) proposes the firing, availability and velocity changes, worked examples, delivery order and release checks.
9. [Phase 1 logic review](PHASE_1_LOGIC_REVIEW.md) identifies eleven failure modes, their source evidence and the checks required before release.
10. [Phase 2 implementation plan](PHASE_2_IMPLEMENTATION_PLAN.md) separates safe release, single-target radar assistance and mixed weapons. It adds the stock fit breakdown and verification cases.

Keep new Guns work independent of ExtendedGuidance. Check the installed build again before using the line references.
