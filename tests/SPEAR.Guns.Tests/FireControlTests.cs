using System;
using System.Collections.Generic;
using System.Diagnostics;
using SPEAR.Guns;

internal static partial class Program
{
    private static void FireControlTests()
    {
        CheckCanonicalKeyOrdering();
        CheckJoinAndLeave();
        CheckSplitAndOrderIndependence();
        CheckMixedGunAndCiws();
        CheckMissileAndPreLaunchProtection();
        CheckOrphanNativeTargetPreserved();
        CheckPreviewPurity();
        CheckSingleWriterLock();
        CheckSplashLedgerIsolation();
        CheckLeaseAllocations();
    }

    private static void CheckCanonicalKeyOrdering()
    {
        var k4 = new DirectorConsumerKey("WeaponSystem4");
        var k5 = new DirectorConsumerKey("WeaponSystem5");
        var k10 = new DirectorConsumerKey("WeaponSystem10");
        var k11 = new DirectorConsumerKey("WeaponSystem11");
        Check(k4.CompareTo(k5) < 0, "WS4 sorts before WS5");
        Check(k5.CompareTo(k10) < 0, "WS5 sorts numerically before WS10");
        Check(k10.CompareTo(k11) < 0, "WS10 sorts before WS11");
    }

    private static void CheckJoinAndLeave()
    {
        // Udaloy WS10/WS11 sharing Bass Tilt 14 against target A.
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        object ws10 = new object(), ws11 = new object(), targetA = new object();
        var k10 = new DirectorConsumerKey("WeaponSystem10");
        var k11 = new DirectorConsumerKey("WeaponSystem11");

        Check(lease.Request(ws10, k10, targetA, false, true, false, null, 0, null, false), "WS10 acquires A");
        Check(lease.Request(ws11, k11, targetA, false, true, false, null, 0, null, false), "WS11 joins same target A");
        Check(lease.ActiveCount == 2 && ReferenceEquals(lease.ActiveTarget, targetA), "two mounts share one target");

        // Departing WS10 first preserves WS11.
        var r1 = lease.Release(ws10, 0, false, null, 0, null, null);
        Check(r1.WasLeased && r1.HasSurvivingUsers && !r1.SafeToClearGuiding, "WS10 release preserves WS11");
        Check(lease.ActiveCount == 1 && ReferenceEquals(lease.AuthorizedWriter, ws11), "WS11 becomes primary writer");

        // Repeated release by WS10 (return to rest) is a NO-OP.
        for (int i = 0; i < 20; i++)
        {
            var noop = lease.Release(ws10, 0, false, null, 0, null, null);
            Check(!noop.WasLeased && !noop.SafeToClearGuiding, "repeated release is a no-op");
        }
        Check(lease.ActiveCount == 1 && lease.HasActiveGrant(ws11, targetA, true), "WS11 still granted after 20 rest calls");

        // Departing WS11 clears cleanly.
        var r2 = lease.Release(ws11, 0, false, null, 0, null, null);
        Check(r2.WasLeased && !r2.HasSurvivingUsers && r2.SafeToClearGuiding, "last mount release clears safely");
        Check(lease.ActiveCount == 0, "director is idle");
    }

    private static void CheckSplitAndOrderIndependence()
    {
        // Tarantul WS4/WS5 on opposite beams for A and B; reverse order MUST pick identical winner.
        object ws4 = new object(), ws5 = new object(), targetA = new object(), targetB = new object();
        var k4 = new DirectorConsumerKey("WeaponSystem4");
        var k5 = new DirectorConsumerKey("WeaponSystem5");

        var forward = new DirectorLease { IsSingleTargetManaged = true };
        Check(!forward.Request(ws4, k4, targetA, false, true, false, null, 0, null, true), "defer WS4 when WS5 unvisited");
        Check(!forward.Request(ws5, k5, targetB, false, true, false, null, 0, null, false), "WS5 joins pending queue instead of stealing");
        Check(forward.ResolvePending(true, false, null, 0, null, out var earlyFwdWinner) && ReferenceEquals(earlyFwdWinner, targetA),
            "pending queue resolves canonical WS4 -> targetA");
        // Verify end-of-tick resolution picks canonical WS4 on targetA in reverse order.
        var reverse = new DirectorLease { IsSingleTargetManaged = true };
        Check(!reverse.Request(ws5, k5, targetB, false, true, false, null, 0, null, true), "reverse: defer WS5");
        Check(!reverse.Request(ws4, k4, targetA, false, true, false, null, 0, null, true), "reverse: defer WS4");
        Check(reverse.ResolvePending(true, false, null, 0, null, out var revWinner) && ReferenceEquals(revWinner, targetA),
            "reverse order resolves canonical WS4 -> targetA");
        Check(reverse.HasActiveGrant(ws4, targetA, true) && !reverse.HasActiveGrant(ws5, targetB, true),
            "only canonical winner gets grant in reverse order");

        var forward2 = new DirectorLease { IsSingleTargetManaged = true };
        Check(!forward2.Request(ws4, k4, targetA, false, true, false, null, 0, null, true), "forward: defer WS4");
        Check(!forward2.Request(ws5, k5, targetB, false, true, false, null, 0, null, true), "forward: defer WS5");
        Check(forward2.ResolvePending(true, false, null, 0, null, out var fwdWinner) && ReferenceEquals(fwdWinner, targetA),
            "forward order resolves identical canonical WS4 -> targetA");

        // Denied WS5 recovers after WS4 releases.
        var rel = forward2.Release(ws4, 0, false, null, 0, null, null);
        Check(rel.SafeToClearGuiding, "WS4 releases cleanly");
        Check(forward2.Request(ws5, k5, targetB, false, true, false, null, 0, null, false), "WS5 recovers when director freed");
    }

    private static void CheckMixedGunAndCiws()
    {
        // Grisha III WS6 (AK-725) and WS7 (AK-630) sharing Bass Tilt 6.
        object gun = new object(), ciws = new object(), targetA = new object(), targetB = new object();
        var kGun = new DirectorConsumerKey("WeaponSystem6");
        var kCiws = new DirectorConsumerKey("WeaponSystem7");

        var lease = new DirectorLease { IsSingleTargetManaged = true };
        Check(lease.Request(gun, kGun, targetA, true, true, false, null, 0, null, false), "gun claims A");
        lease.MarkInsertedNativeTarget(gun, true);
        Check(lease.Request(ciws, kCiws, targetA, false, true, false, null, 1, _ => targetA, false), "CIWS joins same target A");
        Check(!lease.Request(ciws, kCiws, targetB, false, true, false, null, 1, _ => targetA, false), "CIWS denied switching to B while gun holds A");

        // Gun leaves first: CIWS keeps lease, stale gun entry removed from _associatedTargets, no ClearGuiding.
        var gunOut = lease.Release(gun, 0, false, null, 1, _ => targetA, null);
        Check(gunOut.WasLeased && gunOut.HasSurvivingUsers && !gunOut.SafeToClearGuiding &&
            gunOut.RemoveNativeTarget && ReferenceEquals(gunOut.NativeTargetToRemove, targetA),
            "gun departure drops native target for Radar/EW while keeping CIWS alive");
        Check(lease.HasActiveGrant(ciws, targetA, true), "CIWS retains grant");

        // CIWS leaves last: ClearGuiding safe.
        var ciwsOut = lease.Release(ciws, 0, false, null, 0, null, null);
        Check(ciwsOut.SafeToClearGuiding, "last CIWS departure clears safely");
    }

    private static void CheckMissileAndPreLaunchProtection()
    {
        // Perry sensor 5 with active launcher pre-launch / missile guidance.
        object gun = new object(), ciws = new object(), missileTarget = new object(), otherTarget = new object();
        var kGun = new DirectorConsumerKey("WeaponSystem1");
        var kCiws = new DirectorConsumerKey("WeaponSystem4");

        var lease = new DirectorLease { IsSingleTargetManaged = true };
        // Refused against pre-launch target.
        Check(!lease.Request(gun, kGun, otherTarget, true, true, false, missileTarget, 0, null, false),
            "gun cannot displace launcher pre-launch");
        // Refused against live weapon.
        Check(!lease.Request(ciws, kCiws, otherTarget, false, true, true, null, 1, _ => missileTarget, false),
            "CIWS cannot displace live missile");
        // Refused gun calling release does not clear missile/pre-launch.
        var refusedRelease = lease.Release(gun, 0, true, missileTarget, 1, _ => missileTarget, _ => true);
        Check(!refusedRelease.WasLeased && !refusedRelease.SafeToClearGuiding,
            "refused gun release is a safe no-op");

        // Same-target join with live missile, then gun leaves first -> missile native entry untouched.
        Check(lease.Request(gun, kGun, missileTarget, true, true, true, null, 1, _ => missileTarget, false),
            "gun may share live missile's target");
        var gRel = lease.Release(gun, 0, true, null, 1, _ => missileTarget, t => ReferenceEquals(t, missileTarget));
        Check(gRel.WasLeased && !gRel.RemoveNativeTarget && !gRel.SafeToClearGuiding,
            "gun leaving shared missile target never removes missile target or clears guiding");
    }

    private static void CheckOrphanNativeTargetPreserved()
    {
        // Loaded save with an unattributed _associatedTargets entry.
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        object gun = new object(), orphan = new object();
        var k = new DirectorConsumerKey("WeaponSystem1");
        var native = new List<object> { orphan };

        Check(!lease.Request(gun, k, orphan, true, true, false, null, native.Count, i => native[i], false) == false,
            "gun can join matching native entry");
        // Because gun did NOT insert orphan, releasing gun must NOT remove orphan or clear guiding.
        var rel = lease.Release(gun, 0, false, null, native.Count, i => native[i], null);
        Check(rel.WasLeased && !rel.RemoveNativeTarget && !rel.SafeToClearGuiding,
            "unattributed loaded target is neither removed nor cleared");
    }

    private static void CheckPreviewPurity()
    {
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        object ws4 = new object(), ws5 = new object(), targetA = new object(), targetB = new object();
        var k4 = new DirectorConsumerKey("WeaponSystem4");

        Check(lease.CanAssistReadOnly(ws4, targetA, true, false, null, 0, null), "idle preview sees radar available");
        Check(lease.ActiveCount == 0 && lease.AuthorizedWriter == null, "preview does not mutate lease or writer");

        lease.Request(ws4, k4, targetA, false, true, false, null, 0, null, false);
        Check(lease.CanAssistReadOnly(ws4, targetA, true, false, null, 0, null), "owner preview sees grant");
        Check(lease.CanAssistReadOnly(ws5, targetA, true, false, null, 0, null), "same-target preview sees shared radar");
        Check(!lease.CanAssistReadOnly(ws5, targetB, true, false, null, 0, null), "conflicting-target preview sees busy radar");
        Check(lease.ActiveCount == 1 && ReferenceEquals(lease.ActiveTarget, targetA), "previews leave lease unchanged");
    }

    private static void CheckSingleWriterLock()
    {
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        object ws10 = new object(), ws11 = new object(), targetA = new object();
        lease.Request(ws10, new DirectorConsumerKey("WeaponSystem10"), targetA, false, true, false, null, 0, null, false);
        lease.Request(ws11, new DirectorConsumerKey("WeaponSystem11"), targetA, false, true, false, null, 0, null, false);
        Check(lease.CanWriteDirector(ws10, 42, true), "primary WS10 owns tick 42 write");
        Check(!lease.CanWriteDirector(ws11, 42, true), "WS11 cannot overwrite WS10 on tick 42");
        Check(lease.CanWriteDirector(ws10, 42, true), "WS10 remains sole writer on tick 42");
    }

    private static void CheckSplashLedgerIsolation()
    {
        var ledger = new GunSplashLedger(8);
        object targetA = new object(), targetB = new object(), dir = new object();

        // Normal A splash.
        ledger.Enqueue(targetA, dir, true);
        Check(ledger.TryDequeueValid(targetA, out var outDir, out bool rt) &&
            ReferenceEquals(outDir, dir) && rt, "matching target and generation delivers credit");

        // A -> B target switch drops pending A splash.
        ledger.Enqueue(targetA, dir, true);
        ledger.BumpGeneration();
        Check(!ledger.TryDequeueValid(targetB, out _, out _), "A splash rejected on B");

        // A -> B -> A round-trip MUST reject stale A splash from previous generation.
        ledger.Enqueue(targetA, dir, true);
        ledger.BumpGeneration(); // switched to B
        ledger.BumpGeneration(); // switched back to A
        Check(!ledger.TryDequeueValid(targetA, out _, out _), "A->B->A rejects stale A splash from prior generation");

        // Clear bumps generation and drops pending entries.
        ledger.Enqueue(targetA, dir, true);
        int genBefore = ledger.Generation;
        ledger.Clear();
        Check(ledger.Count == 0 && ledger.Generation > genBefore, "Clear empties ring and bumps generation");
    }

    private static void CheckLeaseAllocations()
    {
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        var ledger = new GunSplashLedger(16);
        object ws10 = new object(), ws11 = new object(), targetA = new object(), dir = new object();
        var k10 = new DirectorConsumerKey("WeaponSystem10");
        var k11 = new DirectorConsumerKey("WeaponSystem11");

        // Warm up.
        for (int i = 0; i < 10; i++)
        {
            lease.Request(ws10, k10, targetA, false, true, false, null, 0, null, false);
            lease.Request(ws11, k11, targetA, false, true, false, null, 0, null, false);
            lease.CanWriteDirector(ws10, i, true);
            lease.Release(ws11, 0, false, null, 0, null, null);
            lease.Release(ws10, 0, false, null, 0, null, null);
            ledger.Enqueue(targetA, dir, true);
            ledger.TryDequeueValid(targetA, out _, out _);
        }

        var watch = Stopwatch.StartNew();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 10; i < 10010; i++)
        {
            lease.Request(ws10, k10, targetA, false, true, false, null, 0, null, false);
            lease.Request(ws11, k11, targetA, false, true, false, null, 0, null, false);
            lease.CanWriteDirector(ws10, i, true);
            lease.Release(ws11, 0, false, null, 0, null, null);
            lease.Release(ws10, 0, false, null, 0, null, null);
            ledger.Enqueue(targetA, dir, true);
            ledger.TryDequeueValid(targetA, out _, out _);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        watch.Stop();
        Console.WriteLine($"DirectorLease + GunSplashLedger, 10,000 cycles: {bytes} B, {watch.ElapsedMilliseconds} ms");
        Check(bytes == 0, "zero steady-state allocations");
    }
}
