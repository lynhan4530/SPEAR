using System;
using System.IO;
using SPEAR.Core;

internal static class AirOpsSeaStateAndRastTests
{
    public static void RunAll()
    {
        AirOpsRastCatalog catalog = LoadCatalogFromRepo();

        CheckThreeTierSeaStateTable();
        CheckModderClampingAndLowerIniPreservation();
        CheckRastMismatchAndExclusion(catalog);
        CheckFullCatalogSweep(catalog);
        CheckSustainedListAndTurnHeelImmunity();
        CheckFireAndDamageLockouts();
        CheckCrewSkillAmberScalingAndAiEmergency();
        CheckZeroGcHotLoop(catalog);

        Console.WriteLine("PASS: AirOps RAST catalog, 3-tier sea-state, list/fire lockouts, full sweep, and 0 B GC");
    }

    private static AirOpsRastCatalog LoadCatalogFromRepo()
    {
        string path = FindRepoFile("data", "airops_tables", "rast_recovery_catalog.csv");
        using var reader = new StreamReader(path);
        return AirOpsRastCatalog.LoadFromReader(reader);
    }

    private static void CheckThreeTierSeaStateTable()
    {
        // Large CVN (>= 35,000 t): SS 0-6 Green, SS 7 Amber, SS 8+ Red
        var cvn6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Catobar, 97000f, false, 6, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var cvn7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Catobar, 97000f, false, 7, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var cvn8 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Catobar, 97000f, false, 8, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(cvn6.Tier == AirOpsSeaStateTier.Green && cvn7.Tier == AirOpsSeaStateTier.Amber && cvn8.Tier == AirOpsSeaStateTier.Red,
            "Large CVN 3-tier sea-state mismatch.");

        // STOVL/CVL (< 35,000 t): SS 0-5 Green, SS 6 Amber, SS 7+ Red
        var cvl5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 20000f, false, 5, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var cvl6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 20000f, false, 6, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var cvl7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 20000f, false, 7, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(cvl5.Tier == AirOpsSeaStateTier.Green && cvl6.Tier == AirOpsSeaStateTier.Amber && cvl7.Tier == AirOpsSeaStateTier.Red,
            "STOVL/CVL 3-tier sea-state mismatch.");

        // Large-deck unassisted helo (>= 15,000 t): SS 0-5 Green, SS 6 Amber, SS 7+ Red
        var lh5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 39000f, true, 5, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var lh6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 39000f, true, 6, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var lh7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Stovl, 39000f, true, 7, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(lh5.Tier == AirOpsSeaStateTier.Green && lh6.Tier == AirOpsSeaStateTier.Amber && lh7.Tier == AirOpsSeaStateTier.Red,
            "Large-deck unassisted helo sea-state mismatch.");

        // Escort unassisted helo (< 15,000 t): SS 0-4 Green, SS 5 Amber, SS 6+ Red
        var eh4 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 4, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var eh5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 5, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var eh6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 6, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(eh4.Tier == AirOpsSeaStateTier.Green && eh5.Tier == AirOpsSeaStateTier.Amber && eh6.Tier == AirOpsSeaStateTier.Red,
            "Escort unassisted helo sea-state mismatch.");

        // Escort Harpoon-Grid helo: SS 0-5 Green, SS 6 Amber, SS 7+ Red
        var hg5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 5, 12, 12, AirOpsRastSystemKind.HarpoonGrid, true, CrewSkillTier.Trained);
        var hg6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 6, 12, 12, AirOpsRastSystemKind.HarpoonGrid, true, CrewSkillTier.Trained);
        var hg7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 7, 12, 12, AirOpsRastSystemKind.HarpoonGrid, true, CrewSkillTier.Trained);
        Expect(hg5.Tier == AirOpsSeaStateTier.Green && hg6.Tier == AirOpsSeaStateTier.Amber && hg7.Tier == AirOpsSeaStateTier.Red,
            "Harpoon-Grid helo sea-state mismatch.");

        // Escort RAST/Beartrap/ASIST helo: SS 0-6 Green, SS 7+ Red (NO Amber at SS 7!)
        var r6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 6, 12, 12, AirOpsRastSystemKind.Rast, true, CrewSkillTier.Trained);
        var r7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 7, 12, 12, AirOpsRastSystemKind.Rast, true, CrewSkillTier.Trained);
        Expect(r6.Tier == AirOpsSeaStateTier.Green && r7.Tier == AirOpsSeaStateTier.Red && r6.AmberMaxSs == 6 && r6.HardRedMinSs == 7,
            "RAST helo must top out at SS 6 Green and go straight to Red at SS 7.");

        // LandAirbase always Green
        var land = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.LandAirbase, 0f, false, 12, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(land.Tier == AirOpsSeaStateTier.Green, "LandAirbase must always be Green.");
    }

    private static void CheckModderClampingAndLowerIniPreservation()
    {
        // Workshop plan_type_054a_p1 with iniAssistMaxSs=8 => clamped to 6 (Red at SS 7)
        var clamped6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4050f, true, 6, 5, 8, AirOpsRastSystemKind.Rast, true, CrewSkillTier.Trained);
        var clamped7 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4050f, true, 7, 5, 8, AirOpsRastSystemKind.Rast, true, CrewSkillTier.Trained);
        Expect(clamped6.Tier == AirOpsSeaStateTier.Green && clamped6.NominalGreenMaxSs == 6 && clamped7.Tier == AirOpsSeaStateTier.Red,
            "Modder SS 8 must clamp to SS 6 on RAST escort.");

        // Tiny patrol boat with lower INI max SS = 3 => Green <=3, Amber 4, Red 5+
        var low3 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 1200f, true, 3, 3, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var low4 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 1200f, true, 4, 3, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        var low5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 1200f, true, 5, 3, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Trained);
        Expect(low3.Tier == AirOpsSeaStateTier.Green && low4.Tier == AirOpsSeaStateTier.Amber && low5.Tier == AirOpsSeaStateTier.Red,
            "Lower INI max SS 3 must be honored (Green<=3, Amber 4, Red 5+).");
    }

    private static void CheckRastMismatchAndExclusion(AirOpsRastCatalog catalog)
    {
        bool ffgMatched = catalog.TryMatchShip("usn_ffg_oliver_hazard_perry_vls_refit", null, out AirOpsRastSystemKind ffgSys, out int ffgMax);
        Expect(ffgMatched && ffgSys == AirOpsRastSystemKind.Rast && ffgMax == 6, "FFG-7 VLS refit must match RAST SS 6.");

        bool sh60Compat = catalog.TryMatchHelo("usn_sh-60b", ffgSys, nativeHasMatchingAssist: false);
        bool sh2Compat = catalog.TryMatchHelo("usn_sh-2f", ffgSys, nativeHasMatchingAssist: false);
        Expect(sh60Compat, "SH-60B must be compatible with RAST.");
        Expect(!sh2Compat, "SH-2F must NOT be compatible with RAST.");

        var ffgSh2Ss5 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 5, 12, 12, ffgSys, sh2Compat, CrewSkillTier.Trained);
        var ffgSh2Ss6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 6, 12, 12, ffgSys, sh2Compat, CrewSkillTier.Trained);
        var ffgSh60Ss6 = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 6, 12, 12, ffgSys, sh60Compat, CrewSkillTier.Trained);
        Expect(ffgSh2Ss5.Tier == AirOpsSeaStateTier.Amber && ffgSh2Ss6.Tier == AirOpsSeaStateTier.Red,
            "FFG-7 + unassisted SH-2F must use unassisted limits (Amber SS 5, Red SS 6).");
        Expect(ffgSh60Ss6.Tier == AirOpsSeaStateTier.Green,
            "FFG-7 + RAST SH-60B must be Green at SS 6.");

        Expect(!catalog.TryMatchShip("usn_ff_knox", null, out _, out _), "Knox FF must NOT match RAST.");
        Expect(!catalog.TryMatchShip("wp_bpk_udaloy", null, out _, out _), "Udaloy BPK must NOT match RAST.");
        Expect(!catalog.TryMatchHelo("usn_sh-3h", AirOpsRastSystemKind.Rast, false), "SH-3 must NOT match RAST.");
        Expect(!catalog.TryMatchHelo("wp_ka-25", AirOpsRastSystemKind.Rast, false), "Ka-25 must NOT match RAST.");
        Expect(!catalog.TryMatchHelo("wp_ka-27", AirOpsRastSystemKind.Rast, false), "Ka-27 must NOT match RAST.");

        // Workshop separator variants discovered by 178-mod sweep
        Expect(catalog.TryMatchHelo("plan_ka_28", AirOpsRastSystemKind.Rast, false), "plan_ka_28 underscore variant must match RAST.");
        Expect(catalog.TryMatchHelo("plan_ka_28_mod", AirOpsRastSystemKind.Rast, false), "plan_ka_28_mod must match RAST.");
        Expect(catalog.TryMatchHelo("jmsdf_sh60j", AirOpsRastSystemKind.Rast, false), "jmsdf_sh60j must match RAST.");
        Expect(catalog.TryMatchHelo("rok_mh60", AirOpsRastSystemKind.Rast, false), "rok_mh60 must match RAST.");
        Expect(catalog.TryMatchHelo("plan_z-9d", AirOpsRastSystemKind.Rast, false), "plan_z-9d must match RAST.");
        Expect(catalog.TryMatchHelo("rcn_ch_124", AirOpsRastSystemKind.Beartrap, false), "rcn_ch_124 must match Beartrap.");
        Expect(catalog.TryMatchHelo("fr_as-565_sa", AirOpsRastSystemKind.Asist, false), "fr_as-565_sa must match ASIST.");

        // Native tag fallback when ship INI isn't in CSV
        bool nativeOk = catalog.TryMatchShip("custom_mod_frigate", "RAST", out AirOpsRastSystemKind nativeSys, out int nativeMax);
        Expect(nativeOk && nativeSys == AirOpsRastSystemKind.Rast && nativeMax == 6, "Native RAST tag must match even for custom ship.");
    }

    private static void CheckFullCatalogSweep(AirOpsRastCatalog catalog)
    {
        string shipsPath = FindRepoFile("data", "cec_tables", "03_Ships.csv");
        string acPath = FindRepoFile("data", "cec_tables", "04_Aircraft.csv");

        int shipRows = 0, shipMatched = 0;
        bool sawOhp = false, sawTico = false, sawKnox = false, sawUdaloy = false;
        using (var sr = new StreamReader(shipsPath))
        {
            sr.ReadLine(); // header
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                int comma = line.IndexOf(',');
                if (comma <= 0) continue;
                string id = line.Substring(0, comma);
                shipRows++;
                bool matched = catalog.TryMatchShip(id, null, out AirOpsRastSystemKind sys, out int maxSs);
                if (matched)
                {
                    shipMatched++;
                    Expect(maxSs >= 5 && maxSs <= 6, $"Ship {id} has out-of-range catalog max SS {maxSs}.");
                    Expect(sys != AirOpsRastSystemKind.None, $"Ship {id} matched None system.");
                }
                if (id.Contains("oliver_hazard_perry", StringComparison.OrdinalIgnoreCase))
                {
                    sawOhp = true;
                    Expect(matched, $"Expected OHP variant {id} to match RAST catalog.");
                }
                if (id.Contains("ticonderoga", StringComparison.OrdinalIgnoreCase))
                {
                    sawTico = true;
                    Expect(matched, $"Expected Ticonderoga variant {id} to match RAST catalog.");
                }
                if (id.Equals("usn_ff_knox", StringComparison.OrdinalIgnoreCase))
                {
                    sawKnox = true;
                    Expect(!matched, "usn_ff_knox must not match RAST catalog.");
                }
                if (id.Equals("wp_bpk_udaloy", StringComparison.OrdinalIgnoreCase))
                {
                    sawUdaloy = true;
                    Expect(!matched, "wp_bpk_udaloy must not match RAST catalog.");
                }
            }
        }

        int acRows = 0, heloMatched = 0;
        using (var sr = new StreamReader(acPath))
        {
            sr.ReadLine(); // header
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                int comma = line.IndexOf(',');
                if (comma <= 0) continue;
                string id = line.Substring(0, comma);
                acRows++;
                bool rastOk = catalog.TryMatchHelo(id, AirOpsRastSystemKind.Rast, false);
                if (rastOk) heloMatched++;
                if (id.Contains("sh-2f", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("sh-3", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("ka-25", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("ka-27", StringComparison.OrdinalIgnoreCase))
                {
                    Expect(!rastOk, $"Legacy unassisted helo {id} must NOT match RAST.");
                }
            }
        }

        Expect(shipRows > 50 && acRows > 50, $"Unexpectedly small catalogs: ships={shipRows}, ac={acRows}.");
        Expect(sawOhp || sawTico || sawKnox || sawUdaloy, "Expected to inspect real catalog ships.");
        Console.WriteLine($"  Full RAST sweep: {shipMatched}/{shipRows} ships matched, {heloMatched}/{acRows} aircraft matched RAST");
    }

    private static void CheckSustainedListAndTurnHeelImmunity()
    {
        // High rudder turn-heel (6.5° @ 3.0°/s, NO asymmetric flooding) for 2 seconds -> must stay < 5°
        float smoothed = 0f;
        float excess = 0f;
        float sustained = 0f;
        for (int i = 0; i < 20; i++)
        {
            sustained = AirOpsSeaStateAndRastMath.UpdateSustainedListDeg(6.5f, 3.0f, false, 0.1f, ref smoothed, ref excess);
        }
        Expect(Math.Abs(sustained) < 5.0f, $"Transient turn-heel must NOT lock out FW deck, got {sustained}°.");

        // Battle-damage list (6.0° with asymmetric flooding) -> locks out FW (>5°), keeps helo open (<=8°)
        smoothed = 0f;
        excess = 0f;
        for (int i = 0; i < 20; i++)
        {
            sustained = AirOpsSeaStateAndRastMath.UpdateSustainedListDeg(6.0f, 0.2f, true, 0.1f, ref smoothed, ref excess);
        }
        Expect(Math.Abs(sustained) > 5.0f && Math.Abs(sustained) <= 8.0f,
            $"Asymmetric flooding 6° list must lock FW and leave helo open, got {sustained}°.");

        // Static non-flooding roll 6.0° sustained for >= 4s -> locks out FW
        smoothed = 0f;
        excess = 0f;
        for (int i = 0; i < 60; i++)
        {
            sustained = AirOpsSeaStateAndRastMath.UpdateSustainedListDeg(6.0f, 0.0f, false, 0.1f, ref smoothed, ref excess);
        }
        Expect(Math.Abs(sustained) > 5.0f, $"Sustained 6s static roll 6° must report >5°, got {sustained}°.");

        // Decay recovery: once roll settles back to 0° for several seconds, sustained list clears below 5°.
        for (int i = 0; i < 50; i++)
        {
            sustained = AirOpsSeaStateAndRastMath.UpdateSustainedListDeg(0.0f, 0.0f, false, 0.1f, ref smoothed, ref excess);
        }
        Expect(Math.Abs(sustained) < 5.0f, $"Recovered ship roll must clear sustained list lockout, got {sustained}°.");
    }

    private static void CheckFireAndDamageLockouts()
    {
        // Severity 1 (SelfExtinguishing) => open
        var minor = new AirOpsDeckDamageState(0f, 0f, 1, false);
        Expect(!AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in minor, false, out _, out bool minorFire) && !minorFire,
            "SelfExtinguishing fire (1) must NOT lock deck.");

        // Severity 2 (Moderate) & 3 (Severe) => both FW & helo locked
        var mod = new AirOpsDeckDamageState(0f, 0f, 2, false);
        Expect(AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in mod, false, out _, out bool modFireFw) && modFireFw, "Moderate fire must lock FW.");
        Expect(AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in mod, true, out _, out bool modFireHelo) && modFireHelo, "Moderate fire must lock Helo.");

        // 8.5° list => both FW & helo locked
        var heavyList = new AirOpsDeckDamageState(8.5f, 0f, 0, false);
        Expect(AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in heavyList, false, out bool listFw, out _) && listFw, "8.5° list must lock FW.");
        Expect(AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in heavyList, true, out bool listHelo, out _) && listHelo, "8.5° list must lock Helo.");
    }

    private static void CheckCrewSkillAmberScalingAndAiEmergency()
    {
        var green = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Catobar, 97000f, false, 7, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Green);
        var ultra = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.Catobar, 97000f, false, 7, 12, 12, AirOpsRastSystemKind.None, false, CrewSkillTier.Ultra);
        Expect(green.CadenceMultiplier > ultra.CadenceMultiplier && ultra.CadenceMultiplier >= 1.5f,
            $"Amber crew scaling mismatch: green={green.CadenceMultiplier}, ultra={ultra.CadenceMultiplier}.");

        Expect(!AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(false, false, 150f, 80f, false), "No threat must hold routine Amber AI launch.");
        Expect(AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(true, false, 200f, 200f, false), "Inbound weapon must authorize Amber emergency.");
        Expect(AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(false, true, 200f, 200f, false), "Recent hit must authorize Amber emergency.");
        Expect(AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(false, false, 85f, 200f, false), "Hostile air <= 90 nmi must authorize Amber emergency.");
        Expect(AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(false, false, 200f, 30f, false), "Hostile warship <= 35 nmi must authorize Amber emergency.");
        Expect(AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(false, false, 200f, 200f, true), "Major HVU <= 300 nmi must authorize Amber emergency.");
    }

    private static void CheckZeroGcHotLoop(AirOpsRastCatalog catalog)
    {
        var dmg = new AirOpsDeckDamageState(2.5f, 0.5f, 0, false);
        RunLoop();

        long before = GC.GetAllocatedBytesForCurrentThread();
        float sink = RunLoop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Expect(sink != 0f, "Zero-GC benchmark unexpectedly returned 0.");
        Expect(allocated == 0, $"AirOps deck-physics hot loop allocated {allocated} bytes.");
        Console.WriteLine($"  PASS: 1,000 AirOps deck-physics hot-loop evaluations allocated {allocated} bytes");

        float RunLoop()
        {
            float acc = 0f;
            for (int i = 0; i < 1000; i++)
            {
                bool sOk = catalog.TryMatchShip("usn_ffg_oliver_hazard_perry_vls_refit", null, out AirOpsRastSystemKind sys, out _);
                bool hOk = catalog.TryMatchHelo("usn_sh-60b", sys, false);
                var ss = AirOpsSeaStateAndRastMath.EvaluateSeaState(AirOpsDeckKind.HeloOnly, 4100f, true, 5, 12, 12, sOk ? sys : AirOpsRastSystemKind.None, hOk, CrewSkillTier.Trained);
                bool locked = AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in dmg, true, out _, out _);
                var rel = AirOpsWodAndWeatherMath.ComputeRelativeWind(225f, 18f, 210f, 19f, 0f);
                acc += rel.HeadwindKt + ss.CadenceMultiplier + (locked ? 1f : 0f);
            }
            return acc;
        }
    }

    private static string FindRepoFile(params string[] parts)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string candidate = Path.Combine(JoinParts(dir, parts));
            if (File.Exists(candidate))
                return candidate;
            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent == null) break;
            dir = parent.FullName;
        }
        throw new FileNotFoundException("Could not locate repo file: " + string.Join("/", parts));
    }

    private static string[] JoinParts(string root, string[] parts)
    {
        var arr = new string[parts.Length + 1];
        arr[0] = root;
        Array.Copy(parts, 0, arr, 1, parts.Length);
        return arr;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new Exception("AirOpsSeaStateAndRastTests FAIL: " + message);
    }
}
