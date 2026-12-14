using System;
using SPEAR.Core;

CheckCatalogIdentity();
CheckHookActivation();
CheckCatalogLookupAllocations();
CheckCrewSkillContract();
CheckCrewSkillAllocations();

static void CheckCatalogIdentity()
{
    var catalog = new SensorCatalog();
    var workshop = new GameDefinition("shared-id");
    var vanilla = new GameDefinition("shared-id");
    catalog.SetAntennaKind(workshop, AntennaKind.ElectronicallySteered);
    catalog.SetAntennaKind(vanilla, AntennaKind.Mechanical);

    Expect(workshop.Equals(vanilla), "Fixture definitions must have the same value identity.");
    Expect(catalog.GetAntennaKind(workshop) == AntennaKind.ElectronicallySteered, "Workshop lookup changed.");
    Expect(catalog.GetAntennaKind(vanilla) == AntennaKind.Mechanical, "Vanilla lookup changed.");
    Expect(catalog.GetAntennaKind(new GameDefinition("shared-id")) == AntennaKind.Unknown,
        "An uncatalogued definition inherited a classification.");
    Expect(catalog.GetAntennaKind(null) == AntennaKind.Unknown, "A missing definition must be unknown.");
    Expect(new SensorCatalog().GetAntennaKind(workshop) == AntennaKind.Unknown,
        "A replacement catalog inherited an earlier content set.");
    Console.WriteLine("PASS: definition identity and missing profiles");
}

static void CheckHookActivation()
{
    string[] observed = { "com.dynamicrcs.seapower", "com.dynamicew.seapower" };
    string[] conflicting = { "com.dynamicew.seapower" };
    string[] unrelated = { "com.dynamicir.seapower" };

    Expect(HookActivation.Evaluate(false, true, observed, conflicting).Status == HookStatus.Disabled,
        "A disabled pillar must skip its hook.");
    Expect(HookActivation.Evaluate(true, false, observed, conflicting).Status == HookStatus.TargetUnavailable,
        "A missing method must skip its hook.");
    Expect(HookActivation.Evaluate(true, true, observed, conflicting)
        == (HookStatus.ConflictingOwner, conflicting[0]), "An overlapping effect must report its current owner.");
    Expect(HookActivation.Evaluate(true, true, observed, unrelated) == (HookStatus.Ready, null),
        "A compatible patch on the same method must allow registration.");
    Expect(HookActivation.Evaluate(true, true, Array.Empty<string>(), conflicting).Status == HookStatus.Ready,
        "A conflict rule alone must allow registration when the conflicting owner is absent.");
    Console.WriteLine("PASS: disabled, missing, conflicting, and compatible hook decisions");
}

static void CheckCatalogLookupAllocations()
{
    var catalog = new SensorCatalog();
    var known = new object();
    var unknown = new object();
    catalog.SetAntennaKind(known, AntennaKind.ElectronicallySteered);
    const int iterations = 100_000;
    CountLookups();

    long before = GC.GetAllocatedBytesForCurrentThread();
    int matches = CountLookups();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(matches == iterations, "Repeated lookups must keep returning the expected classifications.");
    Expect(allocated == 0, $"Catalog lookups allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations * 2:N0} catalog lookups allocated {allocated} bytes");

    int CountLookups()
    {
        int hits = 0;
        for (int i = 0; i < iterations; i++)
        {
            if (catalog.GetAntennaKind(known) == AntennaKind.ElectronicallySteered
                && catalog.GetAntennaKind(unknown) == AntennaKind.Unknown)
                hits++;
        }

        return hits;
    }
}

static void CheckCrewSkillContract()
{
    Expect((int)CrewSkillTier.Green == 0 && (int)CrewSkillTier.Ultra == 4, "CrewSkillTier enum bounds changed.");
    Expect(CrewSkillMath.Clamp(-3) == CrewSkillTier.Green, "Negative crew tier must clamp to Green.");
    Expect(CrewSkillMath.Clamp(99) == CrewSkillTier.Ultra, "High crew tier must clamp to Ultra.");
    Expect(CrewSkillMath.Clamp((CrewSkillTier)9) == CrewSkillTier.Ultra, "Out-of-range enum must clamp to Ultra.");
    Expect(CrewSkillMath.ClampIndex(-1) == 0 && CrewSkillMath.ClampIndex(7) == 4, "ClampIndex bounds failed.");

    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Green) == "Green", "Green display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Trained) == "Trained", "Trained display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Seasoned) == "Seasoned", "Seasoned display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Veterans) == "Veterans", "Veterans display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Ultra) == "Ultra", "Ultra display name mismatch.");

    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Green) == 0f, "Green normalized value must be 0.");
    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Seasoned) == 0.5f, "Seasoned normalized value must be 0.5.");
    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Ultra) == 1f, "Ultra normalized value must be 1.");
    Expect(Math.Abs(CrewSkillMath.Lerp(CrewSkillTier.Trained, 10f, 2f) - 8f) < 1e-6f, "Lerp mismatch.");

    CrewSnapshot def = CrewSnapshot.Default;
    Expect(def.Tier == CrewSkillTier.Trained && def.TierIndex == 1 && !def.HasCrewData && !def.OodaEnabled,
        "CrewSnapshot.Default must report Trained fallback with HasCrewData=false and OodaEnabled=false.");
    Expect(def.EsmIdSpeed == 1f && def.BurnThroughRangeReduction == 1f,
        "CrewSnapshot.Default float multipliers must default to 1.");

    var clamped = new CrewSnapshot((CrewSkillTier)42, 1.25f, 0.85f, oodaEnabled: false, hasCrewData: true);
    Expect(clamped.Tier == CrewSkillTier.Ultra && clamped.HasCrewData && !clamped.OodaEnabled,
        "CrewSnapshot must clamp Tier and report OodaEnabled neutrally.");

    Expect(CrewSkillMath.UnitVariance01(0) == 0f, "UnitVariance01(0) must map to 0.");
    Expect(CrewSkillMath.UnitVariance01(0x6D3B, 0x6D3B) == 0f, "Salted XOR zero seed must map to 0.");
    bool unitSpread = false;
    bool stepSpread = false;
    for (int i = 1; i <= 256; i++)
    {
        float u = CrewSkillMath.UnitVariance01(i);
        float s = CrewSkillMath.UnitVariance01(i, 0x51A7);
        float stepA = CrewSkillMath.StepVariance01(123, i);
        float stepB = CrewSkillMath.StepVariance01(123, i + 1);
        Expect(u >= 0f && u <= 1f && s >= 0f && s <= 1f, "UnitVariance01 out of [0, 1].");
        Expect(stepA >= 0f && stepA <= 1f, "StepVariance01 out of [0, 1].");
        Expect(u == CrewSkillMath.UnitVariance01(i), "UnitVariance01 must be deterministic.");
        unitSpread |= u != s;
        stepSpread |= stepA != stepB;
    }

    Expect(unitSpread && stepSpread, "Deterministic variance helpers must produce varied outputs.");
    Console.WriteLine("PASS: crew skill tiers, snapshot defaults, clamping, and deterministic variance");
}

static void CheckCrewSkillAllocations()
{
    const int iterations = 100_000;
    RunLoop();

    long before = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunLoop();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0f, "Allocation benchmark loop unexpectedly produced zero.");
    Expect(allocated == 0, $"CrewSkill operations allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations:N0} crew skill evaluations allocated {allocated} bytes");

    static float RunLoop()
    {
        float total = 0f;
        for (int i = 0; i < iterations; i++)
        {
            var snap = new CrewSnapshot(CrewSkillMath.Clamp(i % 5), 1.1f, 0.9f, (i & 1) == 0, hasCrewData: true);
            total += CrewSkillMath.Lerp(snap.Tier, 10f, 4f)
                + CrewSkillMath.UnitVariance01(i, 0x51A7)
                + CrewSkillMath.StepVariance01(i, i + 1);
        }

        return total;
    }
}

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed record GameDefinition(string Id);
