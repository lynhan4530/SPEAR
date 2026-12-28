using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx.Logging;
using HarmonyLib;
using SeaPower;
using SPEAR.Guns;
using UniRx;

internal static partial class Program
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckInstructions()
    {
        Check(typeof(WeaponSystemCIWS).Assembly.Location.Length > 0, "unaltered installed reference");
        CiwsMountState.VerifyBindings();
        CiwsTrackCoordinator.VerifyBindings();
        ProjectileCoordinator.VerifyBindings();
        var stock = new Dictionary<string, string> { ["FireRate"] = "5000", ["Effect"] = "tracer" };
        var resolved = new Dictionary<string, string>(stock);
        Check(StockMount.SameSection(stock, resolved), "unrelated virtual sections do not affect a stock gun");
        resolved["Effect"] = "other";
        Check(!StockMount.SameSection(stock, resolved), "changed effect");
        resolved["Effect"] = "tracer";
        resolved.Add("Unknown", "1");
        Check(!StockMount.SameSection(stock, resolved) && !StockMount.SameSection(stock, null),
            "extended or missing section");
        foreach (string name in new[] { "FireAtTarget", "OnFixedUpdate", "UpdateAmmoCount" })
        {
            var method = AccessTools.Method(name == "UpdateAmmoCount" ? typeof(ObjectBase) : typeof(WeaponSystemCIWS), name);
            var code = PatchProcessor.GetOriginalInstructions(method, out var gen);
            var patched = (name switch
            {
                "FireAtTarget" => AimPermission.Transpiler(code, method, gen),
                "OnFixedUpdate" => FiringLoop.Transpiler(code, method, gen),
                _ => OnboardTotal.Transpiler(code, method)
            }).ToList();
            Check(patched.Count > 0, name);
            if (name == "FireAtTarget")
            {
                int canFire = patched.FindIndex(x => x.operand is MethodInfo m && m.Name == "CanFireOnTarget");
                int beginEng = patched.FindIndex(x => x.operand is MethodInfo m && m.Name == "BeginEngagement");
                Check(canFire > 0 && beginEng > canFire, "FireAtTarget gates BeginEngagement on CanFireOnTarget");
                var mutatedFire = PatchProcessor.GetOriginalInstructions(method, out var fireGen);
                mutatedFire.RemoveAt(0);
                bool rejectedFire = false;
                try { AimPermission.Transpiler(mutatedFire, method, fireGen).ToList(); }
                catch (InvalidOperationException) { rejectedFire = true; }
                Check(rejectedFire, "FireAtTarget rejects modified body");
                continue;
            }
            if (name != "OnFixedUpdate") continue;
            int Call(string site) => patched.FindIndex(x => x.operand is MethodInfo m && m.Name == site);
            Check(Call("Admit") < Call("ResolveFireTick") && Call("Finish") > Call("ResolveFireTick"), "kill order");
            Check(patched.Count(x => x.operand is MethodInfo m && m.Name == "ResolveFireTick") == 2 &&
                Call("AllowArrival") > Call("Finish"), "fresh and arrival calls retained");
            int quota = Call("FireQuotaSpent");
            int continuation = patched.FindIndex(i => i.opcode == OpCodes.Brtrue &&
                patched[quota - 5].labels.Contains((Label)i.operand));
            Check(continuation > Call("ResolveFireTick") && continuation < Call("Finish") &&
                patched[continuation - 1].LoadsField(AccessTools.Field(typeof(WeaponSystemCIWS), "_overkillActive")),
                "post-kill accounting skips both native debits and reaches the native timeout and quota");
            foreach (var mutate in new Action<List<CodeInstruction>>[] {
                b => b.RemoveAt(0), b => b.Add(b[0]), b => b[0].opcode = OpCodes.Nop,
                b => b.First(x => x.operand is Label).operand = b.Last(x => x.operand is Label).operand,
                b => b.First(x => x.blocks.Count != 0).blocks.Clear(),
                b => b.First(x => x.operand is MethodInfo m && m.Name == "RecordCiwsRoundsFired").operand = method })
            {
                var changed = PatchProcessor.GetOriginalInstructions(method, out var generator);
                mutate(changed);
                bool rejected = false;
                try { FiringLoop.Transpiler(changed, method, generator); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "modified body rejected");
            }
        }
        var native = PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(WeaponSystemCIWS), "ResolveFireTick"));
        Check(native.Count(i => i.StoresField(AccessTools.Field(typeof(WeaponSystemCIWS), "_roundsInFlightTarget"))) == 1 &&
            !native.Any(i => i.operand is MethodInfo m && m.Name == "getLoadedAmmoCount"), "one native flight slot, no load test");
        var resolver = AccessTools.Method(typeof(WeaponSystemCIWS), "ResolveFireTick");
        var guarded = ArrivalGuards.Transpiler(PatchProcessor.GetOriginalInstructions(resolver, out var il), resolver, il).ToList();
        int Index(string site) => guarded.FindIndex(i => i.operand is MethodInfo m && m.Name == site);
        Check(Index("TrackFire") < Index("ArrivalAmount") && Index("ArrivalAmount") < Index("ExpectedHitsForBurstHeld") &&
            guarded.Count(i => i.operand is MethodInfo m && m.Name == "SamplePoisson") == 1, "one sampler after arrival gate");
        Check(guarded.Count(i => i.operand is MethodInfo m && m.Name == "ObserveIncrement") == 1 &&
            Index("ObserveIncrement") > Index("ArrivalAmount") &&
            Index("ObserveIncrement") < Index("ExpectedHitsForBurstHeld"), "manual walk-on observation gated");
        {
            var mutatedArr = PatchProcessor.GetOriginalInstructions(resolver, out var arrGen);
            mutatedArr.RemoveAt(0);
            bool rejectedArr = false;
            try { ArrivalGuards.Transpiler(mutatedArr, resolver, arrGen).ToList(); }
            catch (InvalidOperationException) { rejectedArr = true; }
            Check(rejectedArr, "ResolveFireTick rejects modified body");
        }
        Check(guarded.Count(i => i.operand is MethodInfo m && m.Name == "Detached") == 1 &&
            guarded.Count(i => i.operand is MethodInfo m && m.Name == "PriorAge") == 1 &&
            guarded.Count(i => i.operand is MethodInfo m && m.Name == "PriorAmount") == 1, "single detached arrival hooks");
        Check(Index("Detached") == 1 && Index("PriorAge") < Index("PriorAmount") &&
            Index("PriorAmount") < Index("ArrivalAmount") &&
            Index("ArrivalAmount") < Index("ExpectedHitsForBurstHeld"), "detached precedes live clock and arrival gate");
        int held = Index("ExpectedHitsForBurstHeld");
        Check(guarded[held - 1].LoadsField(AccessTools.Field(typeof(WeaponSystemCIWS), "_streamHeldDraw")) &&
            guarded[held - 4].LoadsField(AccessTools.Field(typeof(CiwsFlight), "HeldDraw")) &&
            guarded[held].labels.Contains((Label)guarded[held - 3].operand), "detached A bypasses B's held draw");
        int priorBgt = Index("PriorAmount") + 4;
        Check(guarded[priorBgt].opcode == OpCodes.Bgt &&
            guarded.FindIndex(i => i.labels.Contains((Label)guarded[priorBgt].operand)) > Index("ArrivalAmount") &&
            guarded.FindIndex(i => i.labels.Contains((Label)guarded[priorBgt].operand)) < Index("ExpectedHitsForBurstHeld"),
            "detached jumps past ArrivalAmount straight to ExpectedHitsForBurstHeld");
        Check(guarded.Count(i => i.operand is MethodInfo m && m.Name == "FlushFireLog") == 4, "all fire log calls preserved");
        var speed = AccessTools.Field(typeof(AmmunitionParameters), "_muzzleVelocityInUnity");
        Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(WeaponSystemCIWS), "init"))
            .Any(i => i.LoadsField(speed)), "magazine speed");
        Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(CIWS), "CtrateTraces"))
            .Any(i => i.LoadsField(AccessTools.Field(typeof(CIWS), "_muzzleVelocityInUnity"))), "collision tracer speed");

        // Verify all new director release/control transpilers against installed IL and reject mutations.
        VerifyDirectorTranspiler(typeof(WeaponSystem), nameof(WeaponSystem.EndEngageTask),
            (c, m, _) => EndEngagePreLaunchGuard.Transpiler(c, m), "ClearPreLaunchIfOwned");
        VerifyDirectorTranspiler(typeof(WeaponSystem), nameof(WeaponSystem.ClearEngageTask),
            (c, m, _) => ClearEngageDirectorGuard.Transpiler(c, m), "ReleaseDirector");
        VerifyDirectorTranspiler(typeof(WeaponSystemCIWS), "StopEngage",
            (c, m, _) => CiwsStopEngageDirectorGuard.Transpiler(c, m), "ReleaseDirector");
        VerifyDirectorTranspiler(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.StopFire),
            (c, m, _) => CiwsStopFireDirectorGuard.Transpiler(c, m), "ReleaseDirector");
        VerifyDirectorTranspiler(typeof(WeaponSystemGun), nameof(WeaponSystemGun.FreeSensors),
            (c, m, _) => GunFreeSensorsDirectorGuard.Transpiler(c, m), "ReleaseDirector");
        VerifyDirectorTranspiler(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.alignToTarget),
            (c, m, g) => CiwsDirectorAlignPatch.Transpiler(c, m, g), "CanSteerDirector",
            new[] { typeof(UnityEngine.Vector3), typeof(bool), typeof(int), typeof(bool) });
        VerifyDirectorTranspiler(typeof(WeaponSystemGun), nameof(WeaponSystemGun.activatePreLaunchGuidance),
            (c, m, _) => GunActivateDirectorsPatch.Transpiler(c, m), "ActivateGunDirectors");
        VerifyDirectorTranspiler(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate),
            (c, m, g) => GunFixedUpdateDirectorPatch.Transpiler(c, m, g), "RefreshGunNavalSolution");
        VerifyDirectorTranspiler(typeof(WeaponSystemGun), nameof(WeaponSystemGun.fire),
            (c, m, _) => GunRecordSplashPatch.Transpiler(c, m), "RecordGunSplash");
        VerifyDirectorTranspiler(typeof(SensorSystem), nameof(SensorSystem.OnUpdate),
            (c, m, _) => SensorNavalSolutionPatch.Transpiler(c, m), "StepSensorNavalSolution");

        // Regression guard: OnGunTargetChanged and RecordGunSplash MUST stay inside their
        // guarded branches (0 labels on the inserted ldarg.0/call; branch-out label remains on the following instruction).
        {
            var onUpdate = AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate));
            var patchedUpdate = GunFixedUpdateDirectorPatch.Transpiler(
                PatchProcessor.GetOriginalInstructions(onUpdate, out var ugen), onUpdate, ugen).ToList();
            int onChange = patchedUpdate.FindIndex(i => i.operand is MethodInfo mi && mi.Name == "OnGunTargetChanged");
            Check(onChange > 1 && patchedUpdate[onChange - 1].labels.Count == 0 &&
                patchedUpdate[onChange].labels.Count == 0 && patchedUpdate[onChange + 1].labels.Count > 0,
                "OnGunTargetChanged stays inside target-changed branch (does not steal brfalse label)");

            var fireMethod = AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.fire));
            var patchedFire = GunRecordSplashPatch.Transpiler(
                PatchProcessor.GetOriginalInstructions(fireMethod, out _), fireMethod).ToList();
            int recSplash = patchedFire.FindIndex(i => i.operand is MethodInfo mi && mi.Name == "RecordGunSplash");
            Check(recSplash > 1 && patchedFire[recSplash - 1].labels.Count == 0 &&
                patchedFire[recSplash].labels.Count == 0 && patchedFire[recSplash + 1].labels.Count > 0,
                "RecordGunSplash stays inside Naval shooting-mode branch (does not steal skip label)");
            Check(!patchedFire.Any(i => i.StoresField(AccessTools.Field(typeof(WeaponSystemGun), "_canFireSpotShotTime"))),
                "H01 premature _canFireSpotShotTime write removed from WeaponSystemGun.fire");

            var sensorUpdate = AccessTools.Method(typeof(SensorSystem), nameof(SensorSystem.OnUpdate));
            var patchedSensor = SensorNavalSolutionPatch.Transpiler(
                PatchProcessor.GetOriginalInstructions(sensorUpdate, out _), sensorUpdate).ToList();
            Check(!patchedSensor.Any(i => i.operand is MethodInfo mi && mi.Name == "BuildSolution"),
                "H01 SensorSystem.OnUpdate no longer calls BuildSolution directly");
        }
    }

    private static void VerifyDirectorTranspiler(
        Type type,
        string methodName,
        Func<IEnumerable<CodeInstruction>, MethodBase, ILGenerator, IEnumerable<CodeInstruction>> transpiler,
        string expectedHook,
        Type[]? paramTypes = null)
    {
        var method = paramTypes == null ? AccessTools.Method(type, methodName) : AccessTools.Method(type, methodName, paramTypes);
        Check(method != null, "found " + type.Name + "." + methodName);
        var code = PatchProcessor.GetOriginalInstructions(method!, out var gen);
        var patched = transpiler(code, method!, gen).ToList();
        Check(patched.Any(i => i.operand is MethodInfo mi && mi.Name == expectedHook),
            type.Name + "." + methodName + " calls " + expectedHook);

        var mutated = PatchProcessor.GetOriginalInstructions(method, out var mgen);
        mutated.RemoveAt(0);
        bool rejected = false;
        try { transpiler(mutated, method!, mgen).ToList(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, type.Name + "." + methodName + " rejects modified body");
    }

    private static IEnumerable<CodeInstruction> Conflict(IEnumerable<CodeInstruction> instructions)
    {
        yield return new CodeInstruction(OpCodes.Nop);
        foreach (var ins in instructions) yield return ins;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Detours()
    {
        Check(typeof(WeaponSystemCIWS).Assembly.Location.Length == 0, "in-memory only");
        // H01: Projectile.MoveProjectile IL guard + mutation rejection (runs on fixture where IEnvironment loads on net48; MoveProjectile IL is 100% unaltered).
        VerifyDirectorTranspiler(typeof(Projectile), nameof(Projectile.MoveProjectile),
            (c, m, _) => ProjectileMoveCollisionPatch.Transpiler(c, m), "ResolveFlightCollisionStep");
        {
            var moveProj = AccessTools.Method(typeof(Projectile), nameof(Projectile.MoveProjectile));
            var patchedProj = ProjectileMoveCollisionPatch.Transpiler(
                PatchProcessor.GetOriginalInstructions(moveProj, out _), moveProj).ToList();
            Check(!patchedProj.Any(i => i.operand is MethodInfo mi && (mi.Name == "SphereCastNonAlloc" || mi.Name == "RaycastNonAlloc")),
                "H01 Projectile.MoveProjectile routes all collision sweeps through ResolveFlightCollisionStep");
            Check(patchedProj.Count(i => i.operand is MethodInfo mi && mi.Name == "ResolveFlightCollisionStep") == 1,
                "H01 Projectile.MoveProjectile calls ResolveFlightCollisionStep exactly once");
        }
        const string owner = "com.spear.seapower.guns";
        var log = new ManualLogSource("Guns offline");
        var errors = new List<string>();
        log.LogEvent += (_, e) => errors.Add(e.Data.ToString());
        Check(GunsPlugin.Initialize(log), string.Join("\n", errors));
        Check(new Harmony(owner).GetPatchedMethods().Count() == 48, "all hooks present");
        Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(WeaponSystemCIWS), "ResolveFireTick"))
            .Transpilers.Single().owner == owner, "single guarded native resolver");
        MountFixture();
        DirectorFixture();
        TrackAndCueDetours();
        ObservationAndFeedFixture();
        ProjectileFuzeFixture();
        GunsPlugin.Shutdown();
        Check(!Harmony.HasAnyPatches(owner), "clean shutdown");
        var foreign = new Harmony("spear.tests.conflict");
        var method = AccessTools.Method(typeof(WeaponSystemCIWS), "OnFixedUpdate");
        foreign.Patch(method, transpiler: new HarmonyMethod(typeof(Program), nameof(Conflict)));
        Check(!GunsPlugin.Initialize(log), "reject conflicting firing loop");
        Check(!GunsPlugin.Active && !Harmony.HasAnyPatches(owner) && Harmony.HasAnyPatches(foreign.Id),
            "owner-only rollback");
        foreign.UnpatchSelf();
        Check(GunsPlugin.Initialize(log), "reinstall after rollback");
        GunsPlugin.Shutdown();
    }

    private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
    private static void Set(object target, string field, object value) =>
        AccessTools.Field(target.GetType(), field).SetValue(target, value);

    private static void MountFixture()
    {
        var ship = Blank<Vessel>();
        ship._obp = Blank<ObjectBaseParameters>();
        ship._obp._systems = new List<BaseSystem>();
        Set(ship, "<AmmunitionAmountDictionary>k__BackingField", new ReactiveDictionary<string, int>());
        var force = Blank<Taskforce>();
        Set(ship, "_innerTaskforceValue", force);
        ship._campaignTag = "test";
        string id = "unit:" + ship._type + ":test";
        var unit = new WeaponReportUnitData { WasIdentified = true };
        force._weaponReport = new TaskforceWeaponReport();
        force._weaponReport.UnitsByReportId[id] = unit;
        force._weaponsSpent = new Dictionary<string, WeaponsSpent>();
        const string ammo = "wp_cal_30mm";
        var row = unit.Ammo[ammo] = new WeaponReportAmmoData();
        var legacy = force._weaponsSpent[ammo] = new WeaponsSpent();
        var gun = Blank<WeaponSystemCIWS>();
        gun._vwp = Blank<WeaponParameters>();
        gun._vwp._internalAmmoCount = 2000;
        gun._baseObject = ship;
        gun._fireRatePerMinute = 5000;
        gun._ammoForEngage = Blank<Ammunition>();
        gun._ammoForEngage._ap = Blank<AmmunitionParameters>();
        gun._ammoForEngage._ap._ammunitionFileName = ammo;
        gun.setOnWeaponAmmunition(gun._ammoForEngage);
        gun._loadedAmmunitionCount = new Dictionary<string, int> { [ammo] = 1900 };
        Set(gun, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
        ship._obp._systems.Add(gun);
        ship.UpdateAmmoCount();
        Check(ship.AmmunitionAmountDictionary[ammo] == 3900, "unsupported reconstruction untouched");
        var state = (CiwsMountState)Activator.CreateInstance(typeof(CiwsMountState),
            BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { gun }, null);
        var mounts = (ConditionalWeakTable<WeaponSystemCIWS, CiwsMountState>)
            AccessTools.Field(typeof(CiwsMountState), "_mounts").GetValue(null);
        mounts.Add(gun, state);
        foreach (int n in new[] { 2000, 1900, 0, 1 })
        {
            gun._loadedAmmunitionCount[ammo] = n;
            ship.UpdateAmmoCount();
            ship.UpdateAmmoCount();
            Check(ship.AmmunitionAmountDictionary[ammo] == n && gun._vwp._internalAmmoCount == 2000, "onboard rebuild");
        }
        gun.StartFire();
        Check(!gun._isFiring, "direct start without fresh authorization");
        gun._isOffline = true;
        gun.StartFire();
        Check(!gun._isFiring, "direct offline start");
        gun._isOffline = false;
        gun._isReloading = true;
        gun.StartFire();
        Check(!gun._isFiring, "direct reloading start");
        gun._isReloading = false;
        gun.Inoperable.Value = true;
        gun.StartFire();
        Check(!gun._isFiring, "direct damaged start");
        gun.Inoperable.Value = false;
        foreach (var damage in new[] { DamageValues.DamageType.Light, DamageValues.DamageType.Medium,
            DamageValues.DamageType.Severe })
        {
            Set(gun, "_currentDamageType", damage);
            Check(CiwsMountState.CanEngage(gun), "operable light or DC-repaired mount stays available");
        }
        Set(gun, "_currentDamageType", DamageValues.DamageType.Destroyed);
        Check(!CiwsMountState.CanEngage(gun), "destroyed mount");
        Set(gun, "_currentDamageType", DamageValues.DamageType.No);
        Check(CiwsMountState.CanEngage(gun), "repaired mount");
        AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, .024f);
        gun._currentClosestTarget = Blank<Aircraft>();
        Set(gun, "_burstTarget", gun._currentClosestTarget);
        Check(CiwsMountState.AllowArrival(gun), "same target");
        gun._targetObject = Blank<Aircraft>();
        gun._executingEngageTask = true;
        Check(!CiwsMountState.AllowArrival(gun), "stale arrival after new order");
        var oldTarget = gun._currentClosestTarget;
        gun._currentClosestTarget = gun._targetObject;
        Set(gun, "_roundsInFlightTarget", oldTarget);
        // Native flight time and mission time can diverge. Track the game's actual clustering draw.
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 50.0);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 0.0);
        Set(gun, "_roundsOnTargetTime", 1.0);
        Set(gun, "_streamHeldDraw", 0.375f);
        Set(state, "_grant", 0.25);
        CiwsMountState.TrackFire(gun, false, 1);
        Check(state.Flight.Due(1) && !state.Flight.Due(.99), "simulation clock schedules A");
        Near(CiwsMountState.ArrivalAmount(gun, 1), 0, "mission time cannot deliver A early");
        Check(CiwsMountState.AllowArrival(gun), "old burst may arrive while acquiring B");
        Check(!CiwsMountState.CanEndEngagement(gun, oldTarget), "A cannot clean up B");
        Set(gun, "_engagementTarget", gun._currentClosestTarget);
        Check(!CiwsMountState.AllowArrival(gun), "no replay after B owns the engagement");
        Check(CiwsMountState.CanEndEngagement(gun, gun._currentClosestTarget), "B cleanup remains native");
        Set(gun, "_engagementTarget", null!);
        var prior = state.Flight;
        prior.Observed = 12;
        prior.TrackStart = -2;
        state.PreserveFlight(gun._currentClosestTarget);
        var next = state.Flight;
        next.Track(gun._currentClosestTarget, 2, .1, .8, 1.5, .9);
        next.HeldDraw = 0.875f;
        Check(prior.HeldDraw == 0.375f && next.HeldDraw == 0.875f, "B does not replace A's held draw");
        Check(prior != next && !prior.Due(.99) && next.Due(.99), "independent clocks");
        Check(prior.TrackStart == -2 && prior.Observed == 12 && next.Observed == 0, "separate observations");
        Near(prior.Take(oldTarget, 60, 1, 1), .25, "A survives slot replacement");
        Near(prior.Take(oldTarget, 61, 1.01, 1), 0, "no repeated A");
        Near(next.Take(gun._currentClosestTarget, 60, 1, 1), 1, "B retains own first interval");
        state.PreserveFlight(oldTarget);
        state.Flight.Track(oldTarget, 61, 1, .5, .75, 1.5);
        Check(next.Due(1) && !state.Flight.Due(1), "third engagement is independent");
        state.ClearFlights();
        Check(prior.HeldDraw == 0 && next.HeldDraw == 0, "restore clears clustering draws");
        Check(!prior.Active && !next.Active && !state.Flight.Active, "restore clears every stream");
        // Detached helpers & Settle guard checks (active tail target != null uses Unity Object.op_Inequality)
        var tailsField = AccessTools.Field(typeof(CiwsMountState), "_tails");
        var pendingField = AccessTools.Field(typeof(CiwsMountState), "_pending");
        var resolvingField = AccessTools.Field(typeof(CiwsMountState), "_resolving");
        var secondsField = AccessTools.Field(typeof(CiwsMountState), "_seconds");
        var completedField = AccessTools.Field(typeof(CiwsMountState), "_completed");
        var tails = (CiwsFlight[])tailsField.GetValue(state);
        secondsField.SetValue(state, 0.024);
        completedField.SetValue(state, null);
        // Expired 20 s tail is evicted without invoking Unity Object.op_Inequality or ResolveFireTick
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 12L);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 22.0);
        tails[0].Track(oldTarget, 1, 1.0, 1.0, 0.5, 2.0);
        pendingField.SetValue(state, 1);
        CiwsMountState.Settle(gun);
        Check((int)pendingField.GetValue(state) == 0 && !tails[0].Active, "Settle evicts expired 20 s tail");
        // Duplicate tick guard leaves state untouched
        tails[0].Track(oldTarget, 1, 1.0, 1.0, 0.5, 2.0);
        pendingField.SetValue(state, 1);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 30.0);
        CiwsMountState.Settle(gun);
        Check((int)pendingField.GetValue(state) == 1 && tails[0].Active, "Settle skips duplicate tick");
        state.ClearFlights();
        // Null _burstTarget keeps an in-flight stream in state.Flight instead of detaching into _tails
        Set(gun, "_burstTarget", null!);
        state.Flight.Track(oldTarget, 10, 10.0, 1.0, 0.5, 11.0);
        completedField.SetValue(state, null);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 14L);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 10.5);
        CiwsMountState.Settle(gun);
        Check((int)pendingField.GetValue(state) == 0 && state.Flight.Active, "null burst keeps stream in Flight");
        // Eight interrupted bursts on the same target and clock fit inside Flight with zero _tails detachment
        for (int b = 1; b < 8; b++)
        {
            state.Flight.Track(oldTarget, 10 + b * 2, 10.0 + b * 0.05, 1.0, 0.5, 11.0);
            completedField.SetValue(state, null);
            AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 11L + b * 2);
            AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 10.02 + b * 0.05);
            CiwsMountState.Settle(gun);
            Check((int)pendingField.GetValue(state) == 0 && state.Flight.Active && !state.Flight.Overflow,
                "interrupted same-target burst stays in Flight");
        }
        // Expired active Flight with null _burstTarget clears in place without detaching
        completedField.SetValue(state, null);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 99L);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 35.0);
        CiwsMountState.Settle(gun);
        Check((int)pendingField.GetValue(state) == 0 && !state.Flight.Active, "expired null-burst Flight clears in place");
        Set(gun, "_burstTarget", oldTarget);
        state.ClearFlights();
        // PriorAge / PriorAmount contract checks on a detached slot
        state.Flight.Track(oldTarget, 10, 1.0, 0.5, 1.0, 1.5);
        state.Flight.TrackStart = 0.25;
        state.Flight.Observed = 3.5f;
        var moved = state.Flight;
        state.PreserveFlight(gun._currentClosestTarget);
        Check((int)pendingField.GetValue(state) == 1 && !state.Flight.Active && moved.Active, "PreserveFlight detaches switched stream");
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 11L);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 1.1);
        Near(CiwsMountState.PriorAge(moved), 0.85f, "PriorAge uses detached track start");
        Near(CiwsMountState.PriorAmount(gun, moved, 0.5f), 0, "PriorAmount rejects non-resolving slot");
        resolvingField.SetValue(state, moved);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 1.4);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 80.0);
        Near(CiwsMountState.PriorAmount(gun, moved, 0.01f), 0, "detached A waits for simulation time");
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 1.6);
        Near(CiwsMountState.PriorAmount(gun, moved, 0.01f), 1.0, "PriorAmount consumes detached interval");
        Near(moved.Observed, 23.5, "PriorAmount clamps closing factor denominator to 0.05");
        Near(CiwsMountState.PriorAmount(gun, moved, 0.5f), 0, "PriorAmount blocks duplicate tick");
        resolvingField.SetValue(state, null);
        // Zero/paused guards
        completedField.SetValue(state, null);
        secondsField.SetValue(state, 0.0);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 13L);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 31.0);
        CiwsMountState.Settle(gun);
        Check((int)pendingField.GetValue(state) == 1, "Settle skips when dt is zero");
        state.ClearFlights();
        // Same-target native clock reset (>0.5 s gap) preserves the prior outbound stream instead of clearing it
        state.Flight.Track(oldTarget, 20, 1.0, 1.2, 0.8, 2.2);
        state.Flight.TrackStart = 0.5;
        state.Flight.Observed = 7.25f;
        var gapPrior = state.Flight;
        state.PreserveFlight(oldTarget, 2.2);
        Check(state.Flight == gapPrior && (int)pendingField.GetValue(state) == 0, "same clock keeps active stream");
        state.PreserveFlight(oldTarget, 3.4);
        Check(state.Flight != gapPrior && (int)pendingField.GetValue(state) == 1 && gapPrior.Active,
            "same-target clock reset detaches prior stream");
        state.Flight.Track(oldTarget, 60, 2.0, 1.4, 0.6, 3.4);
        Near(gapPrior.Observed, 7.25, "detached same-target stream retains observed count");
        Near(gapPrior.Take(oldTarget, 61, 2.2, 1.0), 0.8, "detached same-target burst still arrives");
        Check(state.Flight.Active && !gapPrior.Active, "new same-target burst remains intact");
        state.ClearFlights();
        // Overlap capacity holds six detached streams plus one active stream without loss
        for (int s = 0; s < 6; s++)
        {
            state.Flight.Track(oldTarget, 100 + s, 10.0 + s, 1.0, 0.5, 11.0 + s);
            state.PreserveFlight(oldTarget, 12.0 + s);
        }
        state.Flight.Track(oldTarget, 110, 16.0, 1.0, 0.5, 17.0);
        Check((int)pendingField.GetValue(state) == 6 && state.Flight.Active, "six detached streams plus active stream fit");
        for (int s = 0; s < 6; s++)
            Check(tails[s].Active && tails[s].Clock == 11.0 + s, "each detached stream retained its clock");
        state.PreserveFlight(oldTarget, 18.0);
        Check((int)pendingField.GetValue(state) == 6 && !state.Flight.Active, "overflow clears newest slot without losing prior six");
        state.ClearFlights();
        Set(gun, "_roundsObservedAtTarget", 0f);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 0L);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 0.0);
        gun._currentClosestTarget = oldTarget;
        gun._executingEngageTask = false;
        Set(gun, "_volleyActive", true);
        Check(!CiwsMountState.CanResetRanging(gun), "ranging cannot erase an active volley");
        Set(gun, "_volleyActive", false);
        Check(CiwsMountState.CanResetRanging(gun), "free ranging cycle");
        gun._isFiring = true;
        gun._volleyMaxRounds = 400;
        gun._volleyCooldown = 30;
        Set(gun, "_cycleRoundsFired", 399.75f);
        state.Ledger.Reset(ammo, ammo + "|0.75");
        Check(CiwsMountState.Begin(gun) && !CiwsMountState.Begin(gun), "one update");
        Check(CiwsMountState.Aligned(gun) && CiwsMountState.Admit(gun, out bool owned) && owned, "authorized");
        gun._isFiring = false; // model terminal callback between the actual admission and finish adapters
        gun._currentClosestTarget = null;
        Set(gun, "_burstTarget", null!);
        CiwsMountState.Finish(gun);
        CiwsMountState.Finish(gun);
        Check(gun.getLoadedAmmoCount(ammo) == 0 && ship.AmmunitionAmountDictionary[ammo] == 0 &&
            row.CiwsRoundsFired == 1 && row.ProjectileFired == 1 && legacy._number == 1, "last shot conserved once");
        Near((double)AccessTools.Field(typeof(WeaponSystemCIWS), "_volleyCooldownUntil").GetValue(gun), 30, "cooling");
        Check(!CiwsMountState.CanEngage(gun), "depleted");
        Check(!CiwsMountState.CanProcess(gun), "empty mount cannot acquire");
        gun._executingEngageTask = true;
        Check(CiwsMountState.CanProcess(gun) && !CiwsMountState.CanStart(gun), "dry order can terminate");
        gun._executingEngageTask = false;
        Check(!CiwsMountState.Begin(gun), "duplicate after depletion");
        var equivalent = Blank<Ammunition>();
        equivalent._ap = gun._ammoForEngage._ap;
        gun._ammoForEngage = equivalent;
        Check(CiwsMountState.Find(gun) == state, "manual order sharing ammunition ID");
        // Stable clears the engagement before the existing cycle finishes firing at a destroyed target.
        gun._loadedAmmunitionCount[ammo] = 10;
        ship.UpdateAmmoCount();
        gun._isFiring = true;
        gun._isEmpty = false;
        gun._rangingBurstRounds = 40;
        Set(gun, "_overkillActive", true);
        Check(!CiwsMountState.CanEndEngagement(gun, oldTarget),
            "late kill on A cannot restart B's post-kill timer after both target fields clear");
        Set(gun, "_cycleRoundsFired", 38.75f);
        state.Ledger.Reset(ammo);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 1L);
        Check(CiwsMountState.Begin(gun) && CiwsMountState.Admit(gun, out owned) && owned,
            "native follow-through continues without a new target");
        Near((float)AccessTools.Field(typeof(WeaponSystemCIWS), "_cycleRoundsFired").GetValue(gun), 40,
            "follow-through stays inside the existing ranging quota");
        Check(gun.getLoadedAmmoCount(ammo) == 9 && row.CiwsRoundsFired == 2 && legacy._number == 2 &&
            state.Ledger.Carry == .25, "follow-through conserves ammunition and reports once");
        Check(!CiwsMountState.Begin(gun), "same post-kill tick cannot debit twice");
        gun._isFiring = false;
        Set(gun, "_overkillActive", false);
        Set(gun, "_volleyActive", true);
        Set(gun, "_firePauseSimTime", 1.5);
        AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 100.0);
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 2.0);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 2L);
        Check(CiwsMountState.Begin(gun) && !CiwsMountState.CanResetRanging(gun), "exact half second holds volley");
        AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 2.01);
        AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 3L);
        Check(CiwsMountState.Begin(gun) && CiwsMountState.CanResetRanging(gun), "simulation gap triggers cooling");
        Near((double)AccessTools.Field(typeof(WeaponSystemCIWS), "_volleyCooldownUntil").GetValue(gun), 103,
            "cooling deadline uses mission time");
        Measure(gun, row, legacy, ammo);
        ReloadFixture(ship, mounts);
        Check(CiwsFit.CorrectSpeed(true, 16.369032f, 900 * .0148809375f) &&
            !CiwsFit.CorrectSpeed(false, 16.369032f, 900 * .0148809375f) &&
            !CiwsFit.CorrectSpeed(true, 5, 5) && !CiwsFit.CorrectSpeed(true, 5, float.NaN) &&
            !CiwsFit.CorrectSpeed(true, 5, float.PositiveInfinity), "velocity ownership");
        gun._ammoForEngage = null;
        gun.StartFire();
        Check(!gun._isFiring && CiwsMountState.Find(gun) == state, "temporarily missing round");
        gun._ammoForEngage = Blank<Ammunition>();
        gun._ammoForEngage._ap = Blank<AmmunitionParameters>();
        gun._ammoForEngage._ap._ammunitionFileName = "replacement";
        Check(CiwsMountState.Find(gun) == null, "replacement discarded");
    }

    private static void ReloadFixture(Vessel ship, ConditionalWeakTable<WeaponSystemCIWS, CiwsMountState> mounts)
    {
        const string id = "usn_cal_20mm";
        var ammo = Blank<Ammunition>();
        ammo._ap = Blank<AmmunitionParameters>();
        ammo._ap._ammunitionFileName = id;
        ammo._ap._magazineAmmoCount = 3;
        var feed = Blank<WeaponMagazineSystem>();
        feed._baseObject = ship;
        feed._ammunitionDictionary = new Dictionary<string, Ammunition> { [id] = ammo };
        feed._ammunitionList = new List<Ammunition> { ammo };
        WeaponSystemCIWS MakeGun(int loaded)
        {
            var mount = Blank<WeaponSystemCIWS>();
            mount._vwp = Blank<WeaponParameters>();
            mount._vwp._sharesReloadWithSystems = new List<WeaponSystem>();
            mount._vwp._maxAmmoCount = 60;
            mount._vwp._associatedMagazine = feed;
            mount._baseObject = ship;
            mount._fireRatePerMinute = 250;
            mount._ammoForEngage = ammo;
            mount._loadedAmmunitionCount = new Dictionary<string, int> { [id] = loaded };
            Set(mount, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
            Set(mount, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
            mounts.Add(mount, (CiwsMountState)Activator.CreateInstance(typeof(CiwsMountState),
                BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { mount }, null));
            return mount;
        }
        var a = MakeGun(10);
        var b = MakeGun(0);
        var ledger = CiwsMountState.Find(a)!.Ledger;
        ledger.Reset(id, id + "|0.75");
        ship.AmmunitionAmountDictionary[id] = 13;
        a._vwp._magazineReloadTime = 5;
        a.ForceReload();
        var edge = new IniHandler("guns-reload.ini");
        a.SaveStateToFile(edge, "Port");
        Check(edge.readValue("Port", "RemainingReloadTime", 0f) == 5, "same-tick reload save");
        int savedReserve = ammo._ap._magazineAmmoCount;
        ammo._ap._magazineAmmoCount = 0;
        a.SaveStateToFile(edge, "EmptyMag");
        Check(edge.readValue("EmptyMag", "RemainingReloadTime", -1f, false) == -1f, "no reload timer saved when magazine empty");
        ammo._ap._magazineAmmoCount = savedReserve;
        a._remainingReloadTime = 2.75f;
        a.SaveStateToFile(edge, "Mid");
        Check(edge.readValue("Mid", "RemainingReloadTime", 0f) == 2.75f, "native partial reload timer");
        foreach (var savedReload in new[] { ("Port", 5f), ("Mid", 2.75f) })
        {
            var restored = MakeGun(1);
            restored._containers = new();
            restored._vwp._magazineReloadTime = 5;
            restored.damageSummary = new();
            // Spell out the omitted false defaults to avoid the Unity missing-key logger.
            edge.writeValue(savedReload.Item1, "Inoperable", false);
            edge.writeValue(savedReload.Item1, "IsOffline", false);
            restored.LoadStateFromFile(edge, savedReload.Item1);
            Check(restored._isReloading && restored._remainingReloadTime == savedReload.Item2 &&
                !CiwsMountState.CanEngage(restored), "native reload restore " + savedReload.Item1);
            Check(restored.getLoadedAmmoCount(id) == 0 && feed.getAmmunitionCount(id) == 13 &&
                CiwsMountState.Find(restored)!.Ledger.Carry == .75, "restoring does not transfer or reset carry");
        }
        a._remainingReloadTime = 0;
        a.SaveStateToFile(edge, "Campaign", true);
        Check(edge.readValue("Campaign", "RemainingReloadTime", -1f, false) == -1f, "no campaign reload field");
        Check(a._isReloading && !b._isReloading && a.getLoadedAmmoCount(id) == 0 &&
            feed.getAmmunitionCount(id) == 13 && !CiwsMountState.CanEngage(a), "forced return");
        b.FinishReload();
        a.FinishReload();
        Check(b.getLoadedAmmoCount(id) == 13 && a.getLoadedAmmoCount(id) == 0 &&
            feed.getAmmunitionCount(id) == 0 && ship.AmmunitionAmountDictionary[id] == 13 &&
            ledger.Carry == .75 && CiwsMountState.Find(b)!.Ledger.Carry == 0, "shared partial reserve");
        feed.increaseAmmunitionCount(id, 2);
        a._vwp._sharesReloadWithSystems.Add(b);
        a.StartReload();
        Check(b._isReloading && !CiwsMountState.CanEngage(b), "linked reload");
        a.FinishReload();
        Check(a.getLoadedAmmoCount(id) == 2 && feed.getAmmunitionCount(id) == 0 &&
            ship.AmmunitionAmountDictionary[id] == 15, "limited resupply transfer");
        var ini = new IniHandler("guns-test.ini");
        a.SaveStateToFile(ini, "A");
        string saved = ini.readValue("A", SaveProgress.Key, "");
        Check(saved == id + "|0.75", "native INI writer");
        ledger.Reset(id);
        AccessTools.Method(typeof(RestoreProgress), "Postfix").Invoke(null, new object[] { a, ini, "A", false });
        Check(ledger.Charge(250, .06, 2, 0, 0).Debit == 1 && ledger.Carry == 0, "post-restore first debit");
        ledger.Reset(id, saved);
        AccessTools.Method(typeof(RestoreProgress), "Postfix").Invoke(null, new object[] { a, ini, "A", true });
        Check(ledger.Carry == 0, "campaign reset");
        Check(ledger.Begin(17, false, .01), "new load");
        ledger.Refill();
        Check(!ledger.Begin(17, false, .01), "refill does not admit twice");
    }

    private static void Measure(WeaponSystemCIWS gun, WeaponReportAmmoData row, WeaponsSpent legacy, string ammo)
    {
        var ledgers = Enumerable.Range(0, 8).Select(_ => new DischargeLedger()).ToArray();
        var report = new CiwsReport();
        int Fire(int steps)
        {
            int rounds = 0;
            for (int i = 0; i < steps; i++)
                foreach (var ledger in ledgers)
                {
                    var s = ledger.Charge(5000, .0166667f, 2000, 0, 0);
                    report.Record(gun, ammo, s.Debit);
                    rounds += s.Debit;
                }
            return rounds;
        }
        Fire(100);
        int before = row.CiwsRoundsFired;
        var watch = Stopwatch.StartNew();
        long start = GC.GetAllocatedBytesForCurrentThread();
        int total = Fire(10000);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        watch.Stop();
        Check(row.CiwsRoundsFired == before + total && row.ProjectileFired == legacy._number &&
            row.CiwsRoundsFired == legacy._number, "shared report");
        Console.WriteLine($"8 ledgers, 80,000 charges with warm report rows: {bytes} B, {watch.ElapsedMilliseconds} ms");
        Check(bytes == 0, "steady state allocations");
    }
}
