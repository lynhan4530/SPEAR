using System;
using SPEAR.Core;

CheckCatalogIdentity();
CheckHookActivation();
CheckCatalogLookupAllocations();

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

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed record GameDefinition(string Id);
