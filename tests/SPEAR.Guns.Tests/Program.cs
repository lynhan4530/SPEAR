using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using SPEAR.Guns;

// Mono exposes these single-separator overloads. The .NET Framework fixture has array overloads.
public static class FixtureStringSplit
{
    public static string[] ByChar(string text, char separator, StringSplitOptions options) =>
        text.Split(new[] { separator }, options);
    public static string[] ByString(string text, string separator, StringSplitOptions options) =>
        text.Split(new[] { separator }, options);
}

internal static partial class Program
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        _checks++;
    }

    private static void Near(double actual, double expected, string name)
        => Check(Math.Abs(actual - expected) < 1e-8, name + " " + actual + " vs " + expected);

    private static int Main(string[] args)
    {
        try
        {
            // The CLR can read the real IL without Unity. Pinning ObjectBase for an actual Harmony
            // detour additionally runs its native profiler initializer. Isolate that test in a child.
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reference", "Seapower-Scripts.dll");
            bool harness = args.Length == 1 && args[0] == "--detours";
            var game = harness ? Fixture(path) : Assembly.LoadFrom(path);
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) => e.Name == game.FullName ? game : null;
            if (harness) Detours();
            else
            {
                Accounting();
                Arrivals();
                FireControlTests();
                TrackAndCueTests();
                ObservationAndFeedTests();
                ProjectileFuzeTests();
                CheckInstructions();
                using var child = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--detours")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                var output = child.StandardOutput.ReadToEndAsync();
                var error = child.StandardError.ReadToEndAsync();
                child.WaitForExit();
                Console.Write(output.Result);
                Console.Error.Write(error.Result);
                Check(child.ExitCode == 0, "Harmony fixture failed");
            }
            Console.WriteLine($"Guns {(harness ? "isolated detours" : "accounting and installed IL")} passed ({_checks} assertions)");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Arrivals()
    {
        var stream = new CiwsFlight();
        object a = new object(), b = new object();
        stream.Track(a, 1, 0, 1, 1, 1);
        stream.Track(a, 1, 0, 1, 1, 1);
        stream.Track(a, 2, .02, 1, .25, 1);
        stream.Track(a, 20, .4, .9, 1, 1);
        Near(stream.Take(a, 30, .999, 1), 0, "no early arrival");
        Near(stream.Take(b, 50, 1, 1), 0, "B cannot inherit A");
        Near(stream.Take(a, 50, 1, 1), 1, "prior full arrival");
        Near(stream.Take(a, 50, 1, 1), 0, "one resolution per tick");
        Near(stream.Take(a, 51, 1.02, 1), .25, "exhaustion fraction");
        Near(stream.Take(a, 52, 1.04, 1), 0, "gap has no sampler input");
        Near(stream.Take(a, 65, 1.31, 1), 1, "second interval");
        stream.Track(a, 66, 1.32, .1, 1, 1);
        Near(stream.Take(a, 66, 1.32, 1), 0, "no stale restart");
        stream.Track(b, 67, 1.34, 1, .5, 2.34);
        Near(stream.Take(a, 72, 1.44, 1), 0, "native slot replaced");
        Near(stream.Take(b, 120, 2.4, 1), .5, "B has only B's credit");
        stream.Clear();
        for (int i = 0; i < 601; i++) stream.Track(a, i * 2, i / 30d, 20, 1, 20);
        Check(!stream.Overflow && stream.Pending(a), "20 s alternating steps");
        for (int i = 0; i < 601; i++) Near(stream.Take(a, 1201 + i * 2, 20.01 + i / 30d, 1), 1, "drain");
        Check(!stream.Pending(a), "no residual fire");
    }

    private static Assembly Fixture(string path)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(AppDomain.CurrentDomain.BaseDirectory);
        using var module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
        // No game files are written. Keep every patch target intact. Omit native profiler, Burst
        // and engine-global initialization. Supply a running clock for the standalone mount fixture.
        foreach (string type in new[] { "ObjectBase", "GameTime", "Globals", "WeaponSystem", "WeaponSystemGun", "SensorSystem", "WeaponCollisionGate" })
        {
            var init = module.GetType("SeaPower." + type).Methods.Single(m => m.Name == ".cctor");
            init.Body = new Mono.Cecil.Cil.MethodBody(init);
            init.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        }
        // The native INI cache builds two Unity paths for controls/config at startup. Our in-memory
        // weapon section uses neither. Leave the actual INI readers and writers unchanged.
        var initIni = module.GetType("SeaPower.IniHandler").Methods.Single(m => m.Name == ".cctor").Body.Instructions;
        var store = initIni.Single(i => i.Operand is FieldReference f && f.Name == "specialIniFiles");
        while (store.Previous.OpCode != OpCodes.Newarr) initIni.Remove(store.Previous);
        // The blank vessel has no Unity instance ID. The base loader's null check would call
        // Unity's native Object initializer. Keep the WeaponSystem loader and all patch targets intact.
        // Offline fixture has no DynamicSky Unity singleton.
        var darkness = module.GetType("SeaPower.FireControl").Methods.Single(m => m.Name == "DarknessErrorFactor");
        darkness.Body = new Mono.Cecil.Cil.MethodBody(darkness);
        darkness.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_R4, 1f));
        darkness.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var baseLoad = module.GetType("SeaPower.BaseSystem").Methods.Single(m => m.Name == "LoadStateFromFile");
        var nullCheck = baseLoad.Body.Instructions.Single(i => i.Operand is MethodReference m &&
            m.DeclaringType.FullName == "UnityEngine.Object" && m.Name == "op_Equality");
        Check(nullCheck.Previous.OpCode == OpCodes.Ldnull, "base loader checks against null");
        nullCheck.OpCode = OpCodes.Ceq;
        nullCheck.Operand = null;
        // SensorSystem.get_CanProduceContacts and ReactionTime.CutOffFromLink check Unity null via
        // UnityEngine.Object operators. Replace with managed reference checks in the blank fixture.
        foreach (var (typeName, methodName) in new[]
        {
            ("SeaPower.SensorSystem", "get_CanProduceContacts"),
            ("SeaPower.ReactionTime", "CutOffFromLink"),
            ("SeaPower.ReactionTime", "SideFactor"),
            ("SeaPower.ObjectBase", "isAirTarget"),
            ("SeaPower.Vessel", "isSubmerged")
        })
        {
            var m = module.GetType(typeName).Methods.Single(x => x.Name == methodName);
            foreach (var ins in m.Body.Instructions)
            {
                if (ins.Operand is MethodReference mr && mr.DeclaringType.FullName == "UnityEngine.Object" &&
                    mr.Name == "op_Inequality" && ins.Previous.OpCode == OpCodes.Ldnull)
                {
                    ins.OpCode = OpCodes.Cgt_Un;
                    ins.Operand = null;
                }
                else if (ins.Operand is MethodReference mr2 && mr2.DeclaringType.FullName == "UnityEngine.Object" &&
                    mr2.Name == "op_Equality" && ins.Previous.OpCode == OpCodes.Ldnull)
                {
                    ins.OpCode = OpCodes.Ceq;
                    ins.Operand = null;
                }
            }
        }
        var ammoLoad = module.GetType("SeaPower.WeaponSystem").Methods.Single(m => m.Name == "LoadAmmoCountFromFile");
        foreach (var call in ammoLoad.Body.Instructions)
        {
            if (call.Operand is not MethodReference split || split.DeclaringType.FullName != "System.String" ||
                split.Name != "Split") continue;
            var adapter = split.Parameters[0].ParameterType.FullName switch
            {
                "System.Char" => nameof(FixtureStringSplit.ByChar),
                "System.String" => nameof(FixtureStringSplit.ByString),
                _ => throw new InvalidOperationException(split.FullName)
            };
            call.OpCode = OpCodes.Call;
            call.Operand = module.ImportReference(typeof(FixtureStringSplit).GetMethod(adapter));
        }
        var vesselSub = module.GetType("SeaPower.Vessel").Methods.Single(m => m.Name == "isSubmerged");
        vesselSub.Body = new Mono.Cecil.Cil.MethodBody(vesselSub);
        vesselSub.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        vesselSub.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var randFloat = module.GetType("SeaPower.Utils").Methods.Single(m => m.Name == "RandomFloat" && m.Parameters.Count == 2);
        randFloat.Body = new Mono.Cecil.Cil.MethodBody(randFloat);
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_1));
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Add));
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_R4, 0.5f));
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Mul));
        randFloat.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        var pause = module.GetType("SeaPower.GameTime").Methods.Single(m => m.Name == "IsPaused");
        pause.Body = new Mono.Cecil.Cil.MethodBody(pause);
        pause.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        pause.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        // C# 8 empty default interface method on IEnvironment is valid on Unity Mono but rejected by net48 CLR.
        // Removing that default method from IEnvironment leaves Projectile.MoveProjectile IL 100% unaltered.
        var iEnv = module.GetType("SeaPower.IEnvironment");
        if (iEnv != null)
        {
            for (int i = iEnv.Methods.Count - 1; i >= 0; i--)
            {
                if (!iEnv.Methods[i].IsAbstract && iEnv.Methods[i].HasBody)
                    iEnv.Methods.RemoveAt(i);
            }
        }
        using var stream = new MemoryStream();
        module.Write(stream);
        return Assembly.Load(stream.ToArray());
    }

    private static void Accounting()
    {
        // Vanilla timer and short-configured-burst comparison on the same active intervals.
        int Vanilla(double elapsed, double burst, bool stop)
        {
            int debit = Math.Max(1, (int)(50 * elapsed));
            return (elapsed > 0.2 ? debit : 0) + (stop && burst < 0.2 && elapsed > burst ? debit : 0);
        }
        Check(Vanilla(.1, 1, true) == 0 && Vanilla(.21, 1, false) + Vanilla(.11, 1, true) == 10 &&
            2 * Vanilla(.21, 1, false) + Vanilla(.06, 1, true) == 20 && 4 * Vanilla(.12, 1, true) == 0,
            "old missing charges");
        Check(Vanilla(.21, .1, true) == 20 && Vanilla(.12, .1, true) == 6, "old double and short charges");
        foreach (var (rpm, seconds, rounds, carry) in new[] {
            (3000,.1,5,0d), (3000,.2,10,0d), (3000,.21,10,.5), (3000,.32,16,0d), (3000,.48,24,0d),
            (4500,.48,36,0d), (2000,.3,10,0d), (250,.24,1,0d), (3000,.01,0,.5) })
        {
            var result = CiwsDischarge.Calculate(rpm, seconds, 2000, 0);
            Check(result.Debit == rounds, "published examples");
            Near(result.Carry, carry, "fraction");
        }
        var ledger = new DischargeLedger();
        int Split(int rpm, int n, double dt)
        {
            ledger.Reset("a");
            int count = 0;
            for (int i = 0; i < n; i++) count += ledger.Charge(rpm, dt, 2000 - count, 0, 0).Debit;
            return count;
        }
        Check(Split(3000, 6, 1d/60) == 5 && Split(3000, 4, .12) == 24 &&
            Split(3000, 2, .01) == 1 && Split(5000, 3, .10) == 25, "partitioning and thirds");
        Check(Split(3000, 3, .0333333f) == 4 && ledger.Carry > .99999, "real 30 Hz remainder");
        Check(Split(3000, 6, .0166667f) == 5 && ledger.Carry > 0, "real 60 Hz remainder");
        foreach (double diff in new[] { -2e-10, -5e-11, 0, 5e-11, 2e-10 })
        {
            var s = CiwsDischarge.Calculate(60, 1 + diff, 4, 0);
            Check(s.Debit == (diff < -1e-10 ? 0 : 1) && (s.Carry == 0) == (Math.Abs(diff) <= 1e-10), "noise");
        }
        foreach (double bad in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            Check(CiwsDischarge.Calculate(3000, bad, 4, .75).Grant == 0 && !ledger.Begin(9, false, bad), "bad time");
        }
        Check(CiwsDischarge.Calculate(-1, 1, 4, 0).Grant == 0 && CiwsDischarge.Calculate(50, 1, -1, 0).Grant == 0,
            "invalid rate and load");
        Check(!ledger.Begin(9, true, .02) && ledger.Begin(9, false, .02) && !ledger.Begin(9, false, .02) &&
            ledger.Begin(10, false, .02), "pause, duplicate, shared frame");
        ledger.Reset("a");
        Check(ledger.Begin(9, false, .02), "new generation");
        ledger.Charge(3000, .015, 3, 0, 0);
        string saved = ledger.Save("a");
        ledger.Reset("a", saved);
        Check(ledger.Carry == .75 && ledger.Begin(9, false, .02), "save tick not persisted");
        var other = new DischargeLedger();
        Check(ledger.Charge(3000, .01, 0, 0, 0).Carry == .75 && other.Carry == 0, "unload and divert");
        Check(ledger.Charge(3000, .005, 1, 0, 0).Debit == 1 && ledger.Carry == 0, "partial reload");
        ledger.Reset("a", saved);
        var last = ledger.Charge(3000, .04, 1, 249.75f, 250);
        Check(last.Grant == .25 && last.Debit == 1 && last.Carry == 0 && last.AtLimit, "depletion plus limit");
        foreach (string? invalid in new[] { null, "", "b|0.75", "a|NaN", "a|1", "a|-1", "a|0,75", "a|0.4|1" })
        {
            ledger.Reset("a", invalid);
            Check(ledger.Carry == 0, "invalid or replaced save");
        }
        foreach (int limit in new[] { 40, 100, 250, 375, 400 })
        foreach (double cycle in new[] { 39.9, 40, 60, limit - .1, limit + .5 })
        {
            var shot = CiwsDischarge.Calculate(5000, .02, 10, .4, cycle, limit);
            Near(shot.Grant, Math.Max(0, Math.Min(5d/3, limit - cycle)), "band allowance");
            Check(shot.AtLimit == (cycle + 5d/3 >= limit) && shot.Cycle >= cycle, "end transition");
        }
        var blocked = CiwsDischarge.Calculate(5000, .02, 1, .99999999999, 60, 40);
        Check(blocked.Debit == 0 && blocked.Carry == .99999999999 && blocked.AtLimit, "zero grant never rounds carry");
        Check(!CiwsFit.CoolingDue(true, false, .5) && CiwsFit.CoolingDue(true, false, .50001) &&
            !CiwsFit.CoolingDue(true, true, .51) && !CiwsFit.CoolingDue(false, false, .51), "cooling boundary");
        for (int flags = 0; flags < 64; flags++)
            Check(CiwsFit.Available((flags&1)>0, (flags&2)>0, (flags&4)>0, (flags&8)>0, (flags&16)>0,
                (flags&32)>0 ? 0 : 1) == (flags == 0), "availability");
        object a = new object(), b = new object();
        Check(CiwsFit.CanArrive(a, a, a) && CiwsFit.CanArrive(a, null, null) && !CiwsFit.CanArrive(null, a, a) &&
            !CiwsFit.CanArrive(a, b, a) && !CiwsFit.CanArrive(a, null, b), "arrival identity");
        var random = new Random(318);
        foreach (var rpm in new[] { 250, 2000, 3000, 4500, 5000 })
        {
            ledger.Reset("a");
            int debits = 0;
            decimal expected = 0;
            for (int i = 0; i < 10000; i++)
            {
                int microseconds = random.Next(1, 175000);
                expected += rpm * (decimal)microseconds;
                var result = ledger.Charge(rpm, microseconds / 1e6, 2000, 0, 0);
                debits += result.Debit;
                Check(debits == (int)(expected / 60000000) &&
                    Math.Abs(debits + result.Carry - (double)(expected / 60000000)) < 1e-8, "independent decimal oracle");
            }
        }
        Fits();
    }

    private static void Fits()
    {
        int mounts = 0;
        foreach (var (hull, start, end, system, ammo, feed, rpm, capacity, ranging, max, speed) in new[] {
            ("usn_cg_ticonderoga",9,10,"MK15","usn_cal_20mm_apds","WeaponMagazineCIWS",3000,989,0,250,1113),
            ("usn_cg_bunker_hill",9,10,"MK15_Blk1","usn_cal_20mm_apds","WeaponMagazineCIWS",4500,1550,0,375,1113),
            ("wp_bpk_udaloy",10,13,"AK630","wp_cal_30mm",null,5000,2000,40,400,900),
            ("wp_bpk_kara",14,17,"AK630","wp_cal_30mm","WeaponMagazineCIWS",5000,2000,40,400,900),
            ("wp_bpk_kanin",9,12,"AK230","wp_cal_30mm_ak230",null,2000,1000,0,100,1050),
            ("rn_ddg_bristol",4,5,"Oerlikon_20mm","usn_cal_20mm","WeaponMagazine20mm",250,60,0,0,1112) })
        {
            for (int i = start; i <= end; i++)
            {
                string section = "WeaponSystem" + i;
                Check(CiwsFit.Matches(hull,section,system,ammo,feed,rpm,capacity,ranging,max,speed), hull);
                Check(!CiwsFit.Matches(hull,section,system,ammo,"other",rpm,capacity,ranging,max,speed) &&
                    !CiwsFit.Matches(hull,section,system,ammo,feed,rpm+1,capacity,ranging,max,speed) &&
                    !CiwsFit.Matches(hull,section,system,"other",feed,rpm,capacity,ranging,max,speed) &&
                    !CiwsFit.Matches(hull,section+"Late",system,ammo,feed,rpm,capacity,ranging,max,speed) &&
                    !CiwsFit.Matches("mod",section,system,ammo,feed,rpm,capacity,ranging,max,speed), "unsupported");
                mounts++;
            }
        }
        Check(mounts == 18, "scope");
    }
}
