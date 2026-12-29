#nullable disable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DynamicEwMod;
using DynamicEwMod.Data;
using DynamicIrMod;
using DynamicIrMod.Thermal;
using DynamicRcsMod;
using DynamicRcsMod.Core;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.CEC;
using SPEAR.CIC;
using SPEAR.Core;
using SPEAR.Radar;
using SPEAR.Radar.State;
using SPEAR.Seeker;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Game.UnitReference
{
    internal static class UnitReferencePatchHelpers
    {
        private sealed class CacheState
        {
            public int Generation;
            public string Loadout = string.Empty;
        }

        private static readonly ConditionalWeakTable<MuseumObjectEntry, CacheState> ObjectStates =
            new ConditionalWeakTable<MuseumObjectEntry, CacheState>();
        private static readonly ConditionalWeakTable<MuseumSensorEntry, CacheState> SensorStates =
            new ConditionalWeakTable<MuseumSensorEntry, CacheState>();

        private static readonly FieldInfo ObjectDetailFactsField =
            AccessTools.Field(typeof(MuseumObjectEntry), "_detailFacts");
        private static readonly FieldInfo SensorDetailFactsField =
            AccessTools.Field(typeof(MuseumSensorEntry), "_detailFacts");
        private static readonly MethodInfo NotifyPropertyChangedMethod =
            AccessTools.Method(typeof(MuseumEntry), "NotifyPropertyChanged", new[] { typeof(string) });
        private static readonly MethodInfo InfoTextSetter =
            AccessTools.Property(typeof(SensorInfoTabViewModel), nameof(SensorInfoTabViewModel.InfoText))
                ?.GetSetMethod(nonPublic: true);

        internal static void EnsureObjectFresh(MuseumObjectEntry entry)
        {
            if (entry == null)
                return;

            string loadout = entry.ActiveWeaponSystemLoadout ?? string.Empty;
            int gen = UnitReferencePlugin.Generation;
            CacheState state = ObjectStates.GetValue(entry, _ => new CacheState { Generation = -1, Loadout = string.Empty });
            if (state.Generation != gen || !string.Equals(state.Loadout, loadout, StringComparison.Ordinal))
            {
                state.Generation = gen;
                state.Loadout = loadout;
                ObjectDetailFactsField?.SetValue(entry, null);
            }
        }

        internal static void NotifyObjectDetailFacts(MuseumObjectEntry entry)
        {
            if (entry == null)
                return;

            ObjectDetailFactsField?.SetValue(entry, null);
            if (ObjectStates.TryGetValue(entry, out CacheState state))
                state.Generation = -1;
            NotifyPropertyChangedMethod?.Invoke(entry, new object[] { "DetailFacts" });
        }

        internal static void EnsureSensorFresh(MuseumSensorEntry entry)
        {
            if (entry == null)
                return;

            int gen = UnitReferencePlugin.Generation;
            CacheState state = SensorStates.GetValue(entry, _ => new CacheState { Generation = -1 });
            if (state.Generation != gen)
            {
                state.Generation = gen;
                SensorDetailFactsField?.SetValue(entry, null);
            }
        }

        internal static void SetSensorInfoText(SensorInfoTabViewModel vm, string text)
        {
            InfoTextSetter?.Invoke(vm, new object[] { text });
        }

        internal static List<MuseumDetailFact> ToMuseumFacts(
            List<UnitReferenceFact> facts,
            List<MuseumDetailFact> baseline = null)
        {
            var result = new List<MuseumDetailFact>(facts.Count);
            for (int i = 0; i < facts.Count; i++)
            {
                string label = facts[i].Label;
                string value = facts[i].Value;
                bool isSpear = baseline != null && !ContainsMatchingVanillaFact(baseline, label, value);
                result.Add(isSpear
                    ? new SpearMuseumDetailFact(label, value)
                    : new MuseumDetailFact { Label = label, Value = value });
            }
            return result;
        }

        private static bool ContainsMatchingVanillaFact(
            List<MuseumDetailFact> baseline,
            string label,
            string value)
        {
            for (int i = 0; i < baseline.Count; i++)
            {
                MuseumDetailFact b = baseline[i];
                if (b == null)
                    continue;
                if (string.Equals(b.Label?.Trim(), label?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(b.Value?.Trim(), value?.Trim(), StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        internal static List<UnitReferenceFact> FromMuseumFacts(List<MuseumDetailFact> facts)
        {
            var result = new List<UnitReferenceFact>(facts != null ? facts.Count + 8 : 8);
            if (facts != null)
            {
                for (int i = 0; i < facts.Count; i++)
                {
                    if (facts[i] != null)
                        result.Add(new UnitReferenceFact(facts[i].Label, facts[i].Value));
                }
            }
            return result;
        }

        internal static RfBand ParseFrequencyRaw(string freqRaw)
        {
            if (string.IsNullOrWhiteSpace(freqRaw))
                return RfBand.Unknown;
            string s = freqRaw.Trim().ToLowerInvariant().Replace('-', '_').Replace(" ", "");
            if (s.Contains("ka_band") || s == "ka") return RfBand.Ka;
            if (s.Contains("ku_band") || s == "ku") return RfBand.Ku;
            if (s.Contains("k_band") || s == "k") return RfBand.K;
            if (s.Contains("x_band") || s == "x") return RfBand.X;
            if (s.Contains("c_band") || s == "c") return RfBand.C;
            if (s.Contains("s_band") || s == "s") return RfBand.S;
            if (s.Contains("l_band") || s == "l") return RfBand.L;
            if (s.Contains("uhf")) return RfBand.Uhf;
            if (s.Contains("vhf")) return RfBand.Vhf;
            return RfBand.Unknown;
        }

        internal static float WavelengthForBand(RfBand band) => band switch
        {
            RfBand.Vhf => 1.50f,
            RfBand.Uhf => 0.65f,
            RfBand.L => 0.23f,
            RfBand.S => 0.10f,
            RfBand.C => 0.055f,
            RfBand.X => 0.032f,
            RfBand.Ku => 0.020f,
            RfBand.K => 0.013f,
            RfBand.Ka => 0.009f,
            _ => 0.032f
        };

        internal static string FormatDatalinks(DatalinkStandard dl)
        {
            if (dl == DatalinkStandard.None)
                return string.Empty;

            var parts = new List<string>(6);
            if ((dl & DatalinkStandard.Usg2Cec) != 0) parts.Add("CEC (USG-2/3)");
            if ((dl & DatalinkStandard.Ttnt) != 0) parts.Add("TTNT");
            if ((dl & DatalinkStandard.Madl) != 0) parts.Add("MADL");
            if ((dl & DatalinkStandard.Ifdl) != 0) parts.Add("IFDL");
            if ((dl & DatalinkStandard.Link16) != 0) parts.Add("Link 16");
            if ((dl & DatalinkStandard.Link11) != 0) parts.Add("Link 11");
            if ((dl & DatalinkStandard.Jsidls) != 0) parts.Add("JSIDLS");
            if ((dl & DatalinkStandard.Hn900) != 0) parts.Add("HN-900");
            if ((dl & DatalinkStandard.RuFortTvm) != 0) parts.Add("Fort-TVM");
            if ((dl & DatalinkStandard.Tks2Apd518) != 0) parts.Add("TKS-2/APD-518");
            if ((dl & DatalinkStandard.RuNavalTactical) != 0) parts.Add("RuNaval C4I");
            if ((dl & DatalinkStandard.SatcomUplink) != 0) parts.Add("SATCOM");
            return string.Join(", ", parts);
        }

        internal static string FormatCecTier(CecTier tier) => tier switch
        {
            CecTier.Tier1 => "Tier 1 (Full CEC)",
            CecTier.Tier2 => "Tier 2 (Midcourse / Cue)",
            CecTier.Tier3 => "Tier 3 (Track Relay)",
            _ => "None (Standalone)"
        };

        internal static string FormatSarhFamily(SarhIllumFamily family) => family switch
        {
            SarhIllumFamily.UsNatoXBandCw => "US/NATO X-Band CW",
            SarhIllumFamily.RuFortTvm => "Russian Fort-TVM",
            SarhIllumFamily.RuShtilCw => "Russian Shtil CW",
            SarhIllumFamily.PlanHhq9 => "PLAN HHQ-9",
            SarhIllumFamily.PlanHhq16 => "PLAN HHQ-16",
            SarhIllumFamily.RuZaslonPesa => "Zaslon PESA",
            _ => string.Empty
        };

        internal static string FormatEccmTier(RadarEccmTier tier) => tier switch
        {
            RadarEccmTier.LPI => "LPI / Low-Intercept",
            RadarEccmTier.AESA => "AESA (Very High ECCM)",
            RadarEccmTier.PESA => "PESA (High ECCM)",
            RadarEccmTier.Monopulse => "Monopulse (Moderate ECCM)",
            _ => "Legacy Mechanical (Low ECCM)"
        };

        internal static string FormatSeekerEccmTier(SeekerEccmTier tier) => tier switch
        {
            SeekerEccmTier.AESA_Imaging => "Very High (AESA / Imaging)",
            SeekerEccmTier.ModernMonopulse => "High (Modern Monopulse)",
            SeekerEccmTier.EarlyMonopulse => "Moderate (Early Monopulse)",
            _ => "Low (Conical Scan)"
        };

        internal static string FormatEcmArchitecture(EcmArchitecture arch) => arch switch
        {
            EcmArchitecture.MultiBeamAESA => "Multi-Beam AESA",
            EcmArchitecture.Deceptive => "Deceptive (DRFM/RGPO/VGPO)",
            EcmArchitecture.Spot => "Spot Noise",
            _ => "Barrage Noise"
        };

        internal static string FormatReceiverTier(ReceiverTier tier) => tier switch
        {
            ReceiverTier.Wideband => "Wideband Digital ELINT",
            ReceiverTier.EarlyDigital => "Early Digital ESM",
            _ => "Analog RWR / ESM"
        };

        internal static string FormatIrStealthLabel(IrStealthTier tier) => tier switch
        {
            IrStealthTier.FlyingWingDorsal => "Ultra-Low (Dorsal Shielded)",
            IrStealthTier.Stealth5thGen => "Low (5th-Gen Suppressed)",
            IrStealthTier.ReducedIr45Gen => "Reduced (4.5-Gen)",
            IrStealthTier.TurbopropOrPiston => "Low Heat (Turboprop/Piston)",
            IrStealthTier.HelicopterHirss => "Suppressed (HIRSS Exhaust)",
            IrStealthTier.HelicopterStandard => "Standard Rotorcraft",
            IrStealthTier.VesselStealthIr => "Reduced (IR-Suppressed Hull)",
            IrStealthTier.VesselNuclear => "Low Exhaust (Nuclear/Electric)",
            IrStealthTier.SubmarineSurfaced => "Surfaced Diesel/Sail",
            _ => "Standard"
        };

        internal static string FormatIrBandClass(IrSensorBandClass band) => band switch
        {
            IrSensorBandClass.ModernDualBand => "Modern Dual-Band (MWIR/LWIR)",
            IrSensorBandClass.MidGenBalanced => "Mid-Gen Balanced (MWIR/LWIR)",
            _ => "Early MWIR"
        };

        internal static bool IsOpticalWeapon(MuseumWeaponEntry w)
        {
            return w != null && (w.GuidanceType == AmmunitionParameters.GuidanceType.TVHoming ||
                w.GuidanceType == AmmunitionParameters.GuidanceType.LaserHoming);
        }

        internal static bool IsRfGuidedWeapon(MuseumWeaponEntry w)
        {
            if (w == null)
                return false;
            return w.GuidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                w.GuidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming ||
                w.GuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                (w.MidCourseCorrection != null && w.MidCourseCorrection.IsRadioCommand);
        }

        internal static void BuildRadarCard(
            MuseumRadarEntry entry,
            List<UnitReferenceFact> facts,
            out string header,
            out bool dropVanillaLookDown)
        {
            header = UnitReferenceFormat.HeaderRadarSearch;
            dropVanillaLookDown = false;
            if (entry == null)
                return;

            string id = entry.IniRef ?? string.Empty;
            RadarIniMeta rMeta = UnitReferenceMetadataCache.GetRadarMeta(id);
            bool isTargeting = rMeta != null
                ? rMeta.IsTargeting
                : (entry.Type != null && entry.Type.IndexOf("Targeting", StringComparison.OrdinalIgnoreCase) >= 0);
            bool isDir = rMeta != null && rMeta.IsDirectedSearch;
            float jamRes = rMeta != null
                ? rMeta.JamResistance
                : EwDbCompat.JamResistanceDbToLegacy(entry.JamResistanceDb);

            if (RadarPlugin.IsActive)
            {
                RfBand band = ParseFrequencyRaw(entry.Frequency);
                float wavelength = WavelengthForBand(band);
                float maxRangeKm = rMeta != null && rMeta.MaxRangeKm > 0f
                    ? rMeta.MaxRangeKm
                    : entry.MaxRange.InKilometres;
                bool isAirborne = UnitReferenceMetadataCache.IsAirborneRadarRef(id);

                SPEAR.Core.RadarProfile rp = RadarStateManager.Catalog.Classify(
                    id, band, wavelength, isTargeting, isDir, entry.CanDetectAir,
                    rMeta != null && rMeta.CanDetectPeriscope, jamRes,
                    rMeta != null ? rMeta.LookDownMult : 1f,
                    rMeta != null ? rMeta.BeamWidthDeg : 0f,
                    maxRangeKm, isAirborne);

                bool isPd = rp.SignalClass == RadarSignalClass.EarlyPulseDoppler ||
                    rp.SignalClass == RadarSignalClass.ModernDigitalPd;
                dropVanillaLookDown = !isPd;

                if (rp.IsSlavedIlluminator)
                {
                    header = UnitReferenceFormat.HeaderRadarIlluminator;
                    UnitReferenceFormat.UpsertFact(facts, "Mode", "Slaved Terminal CW Illuminator");
                    string bandName = UnitReferenceFormat.FormatBand(rp.Band);
                    if (!string.IsNullOrEmpty(bandName))
                        UnitReferenceFormat.UpsertFact(facts, "Band", bandName);
                    UnitReferenceFormat.UpsertFact(facts, "Elevation", UnitReferenceFormat.FormatRadarElevation(in rp));
                }
                else
                {
                    header = rp.IsAwacs
                        ? UnitReferenceFormat.HeaderRadarAwacs
                        : isTargeting
                            ? UnitReferenceFormat.HeaderRadarFcr
                            : UnitReferenceFormat.HeaderRadarSearch;

                    string classVal = $"{UnitReferenceFormat.FormatAntennaKind(rp.Antenna)} · {UnitReferenceFormat.FormatSignalClass(rp.SignalClass)}";
                    UnitReferenceFormat.UpsertFact(facts, "Class", classVal);
                    UnitReferenceFormat.UpsertFact(facts, "Array", UnitReferenceFormat.FormatRadarTopology(rp.ArrayTopology, rp.FaceCantDeg));

                    if (isTargeting)
                    {
                        UnitReferenceFormat.UpsertFact(facts, "Coast Memory", $"{rp.FcrCoastSeconds:F1} s");
                    }
                    else
                    {
                        float period = rp.NominalSweepPeriodSec > 0.01f ? rp.NominalSweepPeriodSec : 4.0f;
                        bool twoSweep = rp.ConfirmMode == RadarConfirmMode.TwoSweep ||
                            (rp.ConfirmMode == RadarConfirmMode.Default && !isDir);
                        UnitReferenceFormat.UpsertFact(facts, "Scan", $"{period:F1} s · {(twoSweep ? "2-sweep" : "1-sweep")} confirm");
                    }

                    UnitReferenceFormat.UpsertFact(facts, "Elevation", UnitReferenceFormat.FormatRadarElevation(in rp));
                    UnitReferenceFormat.UpsertFact(facts, "Capabilities", UnitReferenceFormat.FormatRadarTraits(in rp, isTargeting));
                }
            }

            if (EwPlugin.IsActive)
            {
                EwExternalProfileLoader.EnsureLoaded();
                RadarEwProfile ew = EwTableDatabase.GetRadarProfile(id, jamRes, isTargeting);
                UnitReferenceFormat.UpsertFact(facts, "ECCM", FormatEccmTier(ew.Tier));
            }

            if (CecPlugin.IsActive)
            {
                string key = CecCapability.NormalizeRadarKey(id);
                if (CecExternalProfileLoader.TryGetRadarProfile(key, out SPEAR.CEC.RadarProfile cr) &&
                    cr != null && cr != SPEAR.CEC.RadarProfile.DefaultTier3)
                {
                    if (cr.IsPureCwIlluminator && cr.SarhIllumFamily != SarhIllumFamily.None)
                    {
                        UnitReferenceFormat.UpsertFact(facts, "SARH Family", FormatSarhFamily(cr.SarhIllumFamily));
                    }
                    else
                    {
                        string dl = FormatDatalinks(cr.Datalinks);
                        if (!string.IsNullOrEmpty(dl) || cr.IsAwacs || cr.IsMfr)
                        {
                            string role = cr.IsAwacs ? "AWACS Sensor"
                                : cr.IsMfr ? "Multi-Function Radar"
                                : FormatCecTier(cr.CecTier);
                            UnitReferenceFormat.UpsertFact(facts, "CEC Role",
                                string.IsNullOrEmpty(dl) ? role : $"{role} · {dl}");
                        }
                    }
                }
            }
        }

        internal static void BuildEcmCard(MuseumEcmEntry entry, List<UnitReferenceFact> facts)
        {
            if (entry == null || !EwPlugin.IsActive)
                return;

            EwExternalProfileLoader.EnsureLoaded();
            string id = entry.IniRef ?? string.Empty;
            EcmIniMeta meta = UnitReferenceMetadataCache.GetEcmMeta(id);
            bool isDefOnly = meta != null
                ? meta.IsDefensiveOnly
                : (entry.Type != null && entry.Type.IndexOf("Offensive", StringComparison.OrdinalIgnoreCase) < 0);
            EcmEwProfile profile = EwTableDatabase.GetEcmProfile(id, isDefOnly);

            UnitReferenceFormat.UpsertFact(facts, "Role",
                (meta != null && meta.IsOffensive) ? "Offensive / Escort / Standoff" : "Self-Screen / Defensive");
            UnitReferenceFormat.UpsertFact(facts, "Architecture", FormatEcmArchitecture(profile.Architecture));
            UnitReferenceFormat.UpsertFact(facts, "Simultaneous Bands", profile.SimultaneousBands.ToString());
            if (meta != null && meta.IsOffensive)
            {
                float cover = EcmEwProfile.ResolveEffectiveCoverRangeNm(meta.DefaultCoverRangeNm, in profile, true);
                if (cover > 0f)
                    UnitReferenceFormat.UpsertFact(facts, "Cover Radius", $"{cover:0.#} nm");
            }
            if (profile.IsC2AttackCapable)
                UnitReferenceFormat.UpsertFact(facts, "Capabilities", "Radar EA · Comms/C2 Attack");
        }

        internal static void BuildEsmCard(MuseumEsmEntry entry, List<UnitReferenceFact> facts)
        {
            if (entry == null || !EwPlugin.IsActive)
                return;

            EwExternalProfileLoader.EnsureLoaded();
            ReceiverTier tier = EwTableDatabase.ReceiverProfile(entry.IniRef ?? string.Empty);
            UnitReferenceFormat.UpsertFact(facts, "Receiver Tier", FormatReceiverTier(tier));
            UnitReferenceFormat.UpsertFact(facts, "Role", "Passive Intercept · Bearing DF / Triangulation");
        }

        internal static bool BuildVisualCard(MuseumVisualEntry entry, List<UnitReferenceFact> facts)
        {
            if (entry == null || !DynamicIrPlugin.IsActive)
                return false;

            string id = entry.IniRef ?? string.Empty;
            if (!ThermalProfileCatalog.IsKnownInfraredSystemName(id, entry.UseIRValues))
                return false;

            ThermalProfileCatalog.ClassifyIrSensorSpecs(
                id, entry.MaxRangeMultiplier, entry.LookDownMultiplier,
                out IrSensorBandClass band, out _, out _, out _, out bool isMaws);

            UnitReferenceFormat.UpsertFact(facts, "Sensor Class",
                isMaws ? "MAWS / Launch Warning IR" : FormatIrBandClass(band));
            UnitReferenceFormat.UpsertFact(facts, "EW Immunity", "Passive · Immune to RF Jamming");
            UnitReferenceFormat.UpsertFact(facts, "Weather", "Attenuated by clouds, rain & fog");
            return true;
        }

        internal static bool BuildLaserPodCard(MuseumLaserDesignatorEntry entry, List<UnitReferenceFact> facts)
        {
            if (entry == null || !SeekerPlugin.IsActive)
                return false;

            bool realNight = SeekerStateManager.OpticalClassifier.ResolveLaserPodNightCapable(
                entry.IniRef, entry.NightCapable);
            UnitReferenceFormat.UpsertFact(facts, "Pod Mode",
                realNight ? "FLIR Night-Capable" : "Daylight TV / Laser Only");
            UnitReferenceFormat.UpsertFact(facts, "Weather", "Blocked by overcast · Rain/smoke loss");
            return realNight;
        }

        internal static string FormatCecMissileLine(SPEAR.CEC.MissileProfile mp)
        {
            if (mp == null || mp == SPEAR.CEC.MissileProfile.DefaultTier3)
                return string.Empty;

            var parts = new List<string>(3);
            if (mp.AllowLaunchOnRemote) parts.Add("Launch-on-Remote");
            if (mp.AllowMidCourseHandoff) parts.Add("Midcourse Handoff");
            if (mp.RequiredSarhFamily != SarhIllumFamily.None)
                parts.Add(FormatSarhFamily(mp.RequiredSarhFamily));
            return parts.Count > 0 ? string.Join(" · ", parts) : FormatCecTier(mp.CecTier);
        }
    }

    [HarmonyPatch(typeof(MuseumObjectEntry), nameof(MuseumObjectEntry.DetailFacts), MethodType.Getter)]
    internal static class MuseumObjectDetailFactsGetterPatch
    {
        [HarmonyPrefix]
        private static void Prefix(MuseumObjectEntry __instance)
        {
            if (__instance != null)
                UnitReferencePatchHelpers.EnsureObjectFresh(__instance);
        }
    }

    [HarmonyPatch(typeof(MuseumObjectEntry), nameof(MuseumObjectEntry.RefreshSensorEntries))]
    internal static class MuseumObjectRefreshSensorsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumObjectEntry __instance)
        {
            UnitReferencePatchHelpers.NotifyObjectDetailFacts(__instance);
        }
    }

    [HarmonyPatch(typeof(MuseumObjectEntry), nameof(MuseumObjectEntry.RefreshWeaponSystemEntries))]
    internal static class MuseumObjectRefreshWeaponsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumObjectEntry __instance)
        {
            UnitReferencePatchHelpers.NotifyObjectDetailFacts(__instance);
        }
    }

    [HarmonyPatch(typeof(MuseumObjectEntry), "BuildDetailFacts")]
    internal static class MuseumObjectBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumObjectEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || __instance == null || __result == null)
                return;

            string iniRef = __instance.IniRef;
            if (string.IsNullOrEmpty(iniRef))
                return;

            UnitMeta meta = UnitReferenceMetadataCache.GetUnitMeta(iniRef);
            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);

            bool isAir = meta != null && meta.ObjectType == ObjectBase.ObjectType.Aircraft;
            bool isHelo = meta != null && meta.ObjectType == ObjectBase.ObjectType.Helicopter;
            bool isVessel = meta != null && meta.ObjectType == ObjectBase.ObjectType.Vessel;
            bool isSub = meta != null && meta.ObjectType == ObjectBase.ObjectType.Submarine;

            // 1. RCS (loadout-reactive for aircraft)
            if (DynamicRcsPlugin.IsActive && meta != null && (isAir || isHelo || isVessel || isSub))
            {
                if (isAir)
                {
                    float baseMin = meta.MinRcs > 0f ? meta.MinRcs : 1.0f;
                    float baseMax = meta.MaxRcs > 0f ? meta.MaxRcs : Math.Max(baseMin, 3.0f);
                    bool isStealth = false;
                    float cleanNose = baseMin;
                    float cleanBeam = baseMax;

                    if (RcsTables.TryResolveAircraftBaseline(iniRef, out AircraftBaselineRule rule))
                    {
                        bool preserveStealthIni = rule.IsStealthAirframe && baseMax <= 0.05f;
                        cleanNose = preserveStealthIni ? baseMin : rule.CleanNoseRcs;
                        cleanBeam = preserveStealthIni ? baseMax : rule.CleanBroadsideRcs;
                        isStealth = rule.IsStealthAirframe;
                    }

                    string activeLoadout = __instance.ActiveWeaponSystemLoadout;
                    float storeNose = 0f;
                    float storeBeam = 0f;
                    int storeCount = 0;
                    if (!string.IsNullOrEmpty(activeLoadout) &&
                        !string.Equals(activeLoadout, "None", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(activeLoadout, "Default", StringComparison.OrdinalIgnoreCase) &&
                        meta.LoadoutStores.TryGetValue(activeLoadout, out var stores))
                    {
                        // Internal bays keep stealth aircraft clean in nose/beam unless heavy non-stealth externals exist.
                        for (int i = 0; i < stores.Count; i++)
                        {
                            string storeName = stores[i].Key;
                            int qty = stores[i].Value;
                            if (RcsTables.TryResolveStoreProfile(storeName, out StoreProfileRule sRule))
                            {
                                if (isStealth && sRule.Category != null &&
                                    (sRule.Category.IndexOf("Tank", StringComparison.OrdinalIgnoreCase) < 0 &&
                                     sRule.Category.IndexOf("Pod", StringComparison.OrdinalIgnoreCase) < 0))
                                {
                                    // Avoid assuming internal bay ordnance is mounted externally for VLO airframes.
                                    continue;
                                }
                                storeNose += Math.Max(0f, sRule.NoseRcs) * qty;
                                storeBeam += Math.Max(0f, sRule.BroadsideRcs) * qty;
                                storeCount += qty;
                            }
                        }
                    }

                    string rcsText = UnitReferenceFormat.FormatAircraftRcsValue(
                        cleanNose, cleanBeam, isStealth, activeLoadout,
                        storeNose, storeBeam, storeCount, storeCount > 0);
                    UnitReferenceFormat.UpsertFact(facts, "RCS Class", rcsText);
                }
                else if (isVessel || isSub)
                {
                    float broadside = meta.MaxRcs > 0f ? meta.MaxRcs : 0f;
                    float minRcs = meta.MinRcs > 0f ? meta.MinRcs : broadside;
                    VesselStealthTier vTier = VesselStealthTier.Conventional;
                    float bowRatio = 0.22f;
                    if (RcsTables.TryResolveVesselProfile(iniRef, out VesselProfileRule vRule))
                    {
                        vTier = vRule.StealthTier;
                        bowRatio = vRule.BowToBeamRatio;
                    }
                    else if (broadside > 0f && broadside <= 150f && meta.Displacement >= 500f)
                    {
                        vTier = VesselStealthTier.Stealth;
                        bowRatio = 0.14f;
                    }
                    else if (broadside > 0f && broadside <= 1500f && meta.Displacement >= 3000f)
                    {
                        vTier = VesselStealthTier.ReducedLO;
                        bowRatio = 0.18f;
                    }

                    bool missingAreas = meta.FrontalAreaM2 <= 0f || meta.SideAreaM2 <= 0f;
                    float bow = broadside > 0f && (missingAreas || minRcs >= broadside * 0.45f)
                        ? Math.Min(minRcs, Math.Max(1e-4f, broadside * bowRatio))
                        : minRcs;
                    string tierName = vTier == VesselStealthTier.Stealth ? "Low-Observable"
                        : vTier == VesselStealthTier.ReducedLO ? "Reduced RCS" : "Conventional";
                    UnitReferenceFormat.UpsertFact(facts, "RCS Class",
                        UnitReferenceFormat.FormatVesselRcsValue(tierName, bow, broadside));
                }
            }

            // 2. IR signature & DIRCM
            if (DynamicIrPlugin.IsActive && meta != null && (isAir || isHelo || isVessel || isSub))
            {
                IrStealthTier irTier = isAir
                    ? ThermalProfileCatalog.ClassifyAircraftTier(meta.IniName, meta.ClassName, meta.ObjectName, meta.IsTurboprop)
                    : isHelo
                        ? ThermalProfileCatalog.ClassifyHelicopterTier(meta.IniName, meta.ClassName, meta.ObjectName)
                        : ThermalProfileCatalog.ClassifyVesselTier(meta.IniName, meta.ClassName, meta.ObjectName, isSub, MapPlant(meta.MainPlant));
                string irLabel = UnitReferencePatchHelpers.FormatIrStealthLabel(irTier);
                string dircm = DircmEquipmentCatalog.GetSuiteName(iniRef);
                if (!string.IsNullOrEmpty(dircm))
                    irLabel += " · DIRCM: " + dircm;
                UnitReferenceFormat.UpsertFact(facts, "IR Signature", irLabel);
            }

            // 3. CEC / Datalink
            if (CecPlugin.IsActive)
            {
                string key = CecCapability.NormalizeRadarKey(iniRef);
                if (CecExternalProfileLoader.TryGetPlatformProfile(key, out SPEAR.CEC.PlatformProfile cp) &&
                    cp != null && cp != SPEAR.CEC.PlatformProfile.DefaultTier3)
                {
                    string dl = UnitReferencePatchHelpers.FormatDatalinks(cp.Datalinks);
                    string text = string.IsNullOrEmpty(dl)
                        ? UnitReferencePatchHelpers.FormatCecTier(cp.CecTier)
                        : $"{UnitReferencePatchHelpers.FormatCecTier(cp.CecTier)} · {dl}";
                    if (cp.IsGateway)
                        text += " · Gateway";
                    UnitReferenceFormat.UpsertFact(facts, "Datalink", text);
                }
            }

            // 4. EW suite & airframe bus
            if (EwPlugin.IsActive)
            {
                var ewParts = new List<string>(3);
                if (EwTableDatabase.TryGetAirframeProfile(iniRef, out AirframeEwProfile af))
                {
                    if (af.BusClass == AirframeEwBusClass.HeavyApuBus)
                        ewParts.Add("Heavy EA Power Bus");
                    else if (af.BusClass == AirframeEwBusClass.TacticalFighterBus)
                        ewParts.Add("Tactical EA Bus");
                    if ((af.Capabilities & EcmCapabilities.C2Attack) != 0)
                        ewParts.Add("C2/Comms Attack");
                }
                if (DynamicIrPlugin.IsActive && DircmEquipmentCatalog.GetSuiteName(iniRef) != null)
                    ewParts.Add("MAWS/DIRCM Cue");
                else if (meta != null)
                {
                    for (int i = 0; i < meta.SensorSystemNames.Count; i++)
                    {
                        string s = meta.SensorSystemNames[i];
                        if (s.IndexOf("AAR-54", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            s.IndexOf("MAWS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            s.IndexOf("EODAS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            s.IndexOf("AAQ-37", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            ewParts.Add("MAWS / Launch Warning");
                            break;
                        }
                    }
                }
                if (ewParts.Count > 0)
                    UnitReferenceFormat.UpsertFact(facts, "EW Suite", string.Join(" · ", ewParts));
            }

            // 5. CIC command datalink tier
            if (CicPlugin.IsActive && meta != null && (isVessel || isSub || isAir || isHelo))
            {
                int cecTierInt = 0;
                bool hasCec = false;
                if (CecPlugin.IsActive)
                {
                    string key = CecCapability.NormalizeRadarKey(iniRef);
                    hasCec = CecExternalProfileLoader.TryGetPlatformProfile(key, out SPEAR.CEC.PlatformProfile cp) &&
                        cp != null && cp != SPEAR.CEC.PlatformProfile.DefaultTier3;
                    if (hasCec)
                        cecTierInt = (int)cp.CecTier;
                }

                CicDatalinkDecision decision = CicDatalinkMath.Resolve(
                    hasCec,
                    cecTierInt,
                    availabilityOffline: false,
                    availabilityReduced: false,
                    availabilityDelaySeconds: 0,
                    meta.AuthoredDatalinkTier,
                    meta.ServiceEntryYear > 0 ? meta.ServiceEntryYear : __instance.ServiceEntryDate);
                UnitReferenceFormat.UpsertFact(facts, "CIC Link", UnitReferenceFormat.FormatCicRole(decision.Role, decision.ReactionTier));
            }

            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }

        private static VesselPlantClass MapPlant(BaseSystem.PowerplantType plant) => plant switch
        {
            BaseSystem.PowerplantType.GasTurbine => VesselPlantClass.GasTurbine,
            BaseSystem.PowerplantType.Steam => VesselPlantClass.Steam,
            BaseSystem.PowerplantType.Diesel => VesselPlantClass.Diesel,
            BaseSystem.PowerplantType.Nuclear => VesselPlantClass.NuclearOrElectric,
            _ => VesselPlantClass.Unknown
        };
    }

    [HarmonyPatch(typeof(MuseumSensorEntry), nameof(MuseumSensorEntry.DetailFacts), MethodType.Getter)]
    internal static class MuseumSensorDetailFactsGetterPatch
    {
        [HarmonyPrefix]
        private static void Prefix(MuseumSensorEntry __instance)
        {
            if (__instance != null)
                UnitReferencePatchHelpers.EnsureSensorFresh(__instance);
        }
    }

    [HarmonyPatch(typeof(MuseumRadarEntry), "BuildDetailFacts")]
    internal static class MuseumRadarBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumRadarEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || __instance == null || __result == null)
                return;

            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);
            UnitReferencePatchHelpers.BuildRadarCard(__instance, facts, out _, out bool dropLookDown);
            if (dropLookDown)
            {
                string lookDownLabel = Singleton<LanguageResourceHandler>.InstanceExists()
                    ? Singleton<LanguageResourceHandler>.Instance.getText("UnitReference", "FactLookDown")
                    : "Look-Down";
                UnitReferenceFormat.RemoveFactByLabel(facts, lookDownLabel, "Look-Down", "Look-down range");
            }
            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }
    }

    [HarmonyPatch(typeof(MuseumEcmEntry), "BuildDetailFacts")]
    internal static class MuseumEcmBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumEcmEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || !EwPlugin.IsActive || __instance == null || __result == null)
                return;

            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);
            string jamChanceLabel = Singleton<LanguageResourceHandler>.InstanceExists()
                ? Singleton<LanguageResourceHandler>.Instance.getText("UnitReference", "FactJamChance")
                : "Jam Chance";
            UnitReferenceFormat.RemoveFactByLabel(facts, jamChanceLabel, "Jam Chance", "Jam chance");
            UnitReferencePatchHelpers.BuildEcmCard(__instance, facts);
            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }
    }

    [HarmonyPatch(typeof(MuseumEsmEntry), "BuildDetailFacts")]
    internal static class MuseumEsmBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumEsmEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || !EwPlugin.IsActive || __instance == null || __result == null)
                return;

            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);
            UnitReferencePatchHelpers.BuildEsmCard(__instance, facts);
            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }
    }

    [HarmonyPatch(typeof(MuseumVisualEntry), "BuildDetailFacts")]
    internal static class MuseumVisualBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumVisualEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || !DynamicIrPlugin.IsActive || __instance == null || __result == null)
                return;

            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);
            if (!UnitReferencePatchHelpers.BuildVisualCard(__instance, facts))
                return;
            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }
    }

    [HarmonyPatch(typeof(MuseumLaserDesignatorEntry), "BuildDetailFacts")]
    internal static class MuseumLaserDesignatorBuildDetailFactsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumLaserDesignatorEntry __instance, ref List<MuseumDetailFact> __result)
        {
            if (!UnitReferencePlugin.IsActive || !SeekerPlugin.IsActive || __instance == null || __result == null)
                return;

            var facts = UnitReferencePatchHelpers.FromMuseumFacts(__result);
            bool realNight = UnitReferencePatchHelpers.BuildLaserPodCard(__instance, facts);
            if (!realNight)
            {
                string nightLabel = Singleton<LanguageResourceHandler>.InstanceExists()
                    ? Singleton<LanguageResourceHandler>.Instance.getText("UnitReference", "FactNightCapable")
                    : "Night Capable";
                UnitReferenceFormat.RemoveFactByLabel(facts, nightLabel, "Night Capable", "Night-capable");
            }
            __result = UnitReferencePatchHelpers.ToMuseumFacts(facts, __result);
        }
    }

    [HarmonyPatch(typeof(MuseumWeaponEntry), nameof(MuseumWeaponEntry.GuidanceTypeText), MethodType.Getter)]
    internal static class MuseumWeaponGuidanceTextPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumWeaponEntry __instance, ref string __result)
        {
            if (!UnitReferencePlugin.IsActive || !SeekerPlugin.IsActive || __instance == null)
                return;

            AmmunitionParameters ap = __instance.Ap;
            if (ap == null)
                return;

            if (__instance.GuidanceType == AmmunitionParameters.GuidanceType.LaserHoming &&
                OpticalSeekerClassifier.IsBeamRiderAmmoId(ap._ammunitionFileName))
            {
                __result = "Laser Beam-Rider";
            }
            else if (__instance.GuidanceType == AmmunitionParameters.GuidanceType.IRHoming)
            {
                SPEAR.Core.IrSeekerProfile ir = SeekerStateManager.ResolveIrProfile(ap);
                __result = UnitReferenceFormat.FormatIrGeneration(ir.Generation);
            }
        }
    }

    [HarmonyPatch(typeof(MuseumWeaponEntry), nameof(MuseumWeaponEntry.JamResistanceText), MethodType.Getter)]
    internal static class MuseumWeaponJamResistancePatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumWeaponEntry __instance, ref string __result)
        {
            if (!UnitReferencePlugin.IsActive || __instance == null)
                return;

            if (__instance.GuidanceType == AmmunitionParameters.GuidanceType.IRHoming ||
                UnitReferencePatchHelpers.IsOpticalWeapon(__instance))
            {
                __result = "RF Jam Immune";
                return;
            }

            if (EwPlugin.IsActive && UnitReferencePatchHelpers.IsRfGuidedWeapon(__instance))
            {
                bool isArm = __instance.GuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                MissileEwProfile ew = EwTableDatabase.ResolveMissileProfile(__instance.IniRef, isArm);
                __result = UnitReferencePatchHelpers.FormatSeekerEccmTier(ew.Tier);
            }
        }
    }

    [HarmonyPatch(typeof(MuseumWeaponEntry), nameof(MuseumWeaponEntry.ChaffResistanceText), MethodType.Getter)]
    internal static class MuseumWeaponChaffResistancePatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumWeaponEntry __instance, ref string __result)
        {
            if (!UnitReferencePlugin.IsActive || !SeekerPlugin.IsActive || __instance == null || __instance.Ap == null)
                return;

            AmmunitionParameters ap = __instance.Ap;
            if (__instance.GuidanceType == AmmunitionParameters.GuidanceType.IRHoming)
            {
                SPEAR.Core.IrSeekerProfile ir = SeekerStateManager.ResolveIrProfile(ap);
                __result = UnitReferenceFormat.FormatIrCcmTier(ir.CcmTier);
            }
            else if (__instance.GuidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                __instance.GuidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming ||
                (__instance.GuidanceType == AmmunitionParameters.GuidanceType.None &&
                 __instance.MidCourseCorrection != null && __instance.MidCourseCorrection.IsRadioCommand))
            {
                RfSeekerProfile rf = SeekerStateManager.ResolveProfile(ap);
                __result = UnitReferenceFormat.FormatChaffResistanceLabel(rf.ChaffRejectionScale);
            }
        }
    }

    [HarmonyPatch(typeof(MuseumWeaponEntry), nameof(MuseumWeaponEntry.DecoySpoofChanceText), MethodType.Getter)]
    internal static class MuseumWeaponDecoySpoofPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumWeaponEntry __instance, ref string __result)
        {
            if (!UnitReferencePlugin.IsActive || !SeekerPlugin.IsActive || __instance == null)
                return;

            if (__instance.Type == Ammunition.Type.Chaff)
                __result = "Physical Bloom (RCS / Doppler)";
        }
    }

    [HarmonyPatch(typeof(MuseumEntry), nameof(MuseumEntry.Description), MethodType.Getter)]
    internal static class MuseumEntryDescriptionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MuseumEntry __instance, ref string __result)
        {
            if (!UnitReferencePlugin.IsActive || __instance == null)
                return;

            if (__instance is MuseumWeaponEntry weapon)
            {
                AppendWeaponTemplate(weapon, ref __result);
            }
            else if (__instance is MuseumRadarEntry radar)
            {
                var lines = new List<UnitReferenceFact>(8);
                UnitReferencePatchHelpers.BuildRadarCard(radar, lines, out string header, out _);
                if (lines.Count > 0)
                    __result = UnitReferenceFormat.FormatSectionBlock(__result, header, lines);
            }
            else if (__instance is MuseumEcmEntry ecm)
            {
                var lines = new List<UnitReferenceFact>(6);
                UnitReferencePatchHelpers.BuildEcmCard(ecm, lines);
                if (lines.Count > 0)
                    __result = UnitReferenceFormat.FormatSectionBlock(__result, UnitReferenceFormat.HeaderEcm, lines);
            }
            else if (__instance is MuseumEsmEntry esm)
            {
                var lines = new List<UnitReferenceFact>(4);
                UnitReferencePatchHelpers.BuildEsmCard(esm, lines);
                if (lines.Count > 0)
                    __result = UnitReferenceFormat.FormatSectionBlock(__result, UnitReferenceFormat.HeaderEsm, lines);
            }
            else if (__instance is MuseumVisualEntry visual)
            {
                var lines = new List<UnitReferenceFact>(4);
                if (UnitReferencePatchHelpers.BuildVisualCard(visual, lines) && lines.Count > 0)
                    __result = UnitReferenceFormat.FormatSectionBlock(__result, UnitReferenceFormat.HeaderIrSensor, lines);
            }
            else if (__instance is MuseumLaserDesignatorEntry pod)
            {
                var lines = new List<UnitReferenceFact>(4);
                UnitReferencePatchHelpers.BuildLaserPodCard(pod, lines);
                if (lines.Count > 0)
                    __result = UnitReferenceFormat.FormatSectionBlock(__result, UnitReferenceFormat.HeaderLaserPod, lines);
            }
        }

        private static void AppendWeaponTemplate(MuseumWeaponEntry weapon, ref string __result)
        {
            var lines = new List<UnitReferenceFact>(8);
            AmmunitionParameters ap = weapon.Ap;
            string ammoId = weapon.IniRef ?? ap?._ammunitionFileName ?? string.Empty;
            var guidance = weapon.GuidanceType;
            bool isPureRadioCmd = guidance == AmmunitionParameters.GuidanceType.None &&
                weapon.MidCourseCorrection != null && weapon.MidCourseCorrection.IsRadioCommand;
            bool isBeamRider = guidance == AmmunitionParameters.GuidanceType.LaserHoming &&
                OpticalSeekerClassifier.IsBeamRiderAmmoId(ammoId);

            if (weapon.Type == Ammunition.Type.Chaff && SeekerPlugin.IsActive)
            {
                lines.Add(new UnitReferenceFact("Effect", "Physical Expanding Bloom (RCS / Doppler)"));
                __result = UnitReferenceFormat.FormatSectionBlock(__result, UnitReferenceFormat.HeaderChaff, lines);
                return;
            }

            string header = guidance switch
            {
                AmmunitionParameters.GuidanceType.ActiveRadarHoming => UnitReferenceFormat.HeaderArh,
                AmmunitionParameters.GuidanceType.SemiActiveRadarHoming => UnitReferenceFormat.HeaderSarh,
                AmmunitionParameters.GuidanceType.AntiRadiationHoming => UnitReferenceFormat.HeaderArm,
                AmmunitionParameters.GuidanceType.IRHoming => UnitReferenceFormat.HeaderIr,
                AmmunitionParameters.GuidanceType.TVHoming => UnitReferenceFormat.HeaderTv,
                AmmunitionParameters.GuidanceType.LaserHoming => isBeamRider
                    ? UnitReferenceFormat.HeaderLaserBeamRider
                    : UnitReferenceFormat.HeaderLaserSalh,
                _ when isPureRadioCmd => UnitReferenceFormat.HeaderRadioCommand,
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(header))
                return;

            SPEAR.CEC.MissileProfile mp = null;
            if (CecPlugin.IsActive && !string.IsNullOrEmpty(ammoId))
            {
                string key = CecCapability.NormalizeRadarKey(ammoId);
                if (CecExternalProfileLoader.TryGetMissileProfile(key, out SPEAR.CEC.MissileProfile found) &&
                    found != null && found != SPEAR.CEC.MissileProfile.DefaultTier3)
                    mp = found;
            }

            if (guidance == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
            {
                if (SeekerPlugin.IsActive && ap != null)
                {
                    RfSeekerProfile rf = SeekerStateManager.ResolveProfile(ap);
                    string band = UnitReferenceFormat.FormatBand(rf.Band);
                    string gen = UnitReferenceFormat.FormatRfGeneration(rf.Generation);
                    lines.Add(new UnitReferenceFact("Seeker", string.IsNullOrEmpty(band) ? gen : $"{gen} · {band}"));
                    lines.Add(new UnitReferenceFact("Gimbal", $"±{rf.EffectiveGimbalHalfDeg:F0}°"));
                    if (rf.HasDoppler)
                        lines.Add(new UnitReferenceFact("Doppler", "Look-Down / Velocity Notch"));
                    lines.Add(new UnitReferenceFact("Post-Pitbull DL", UnitReferenceFormat.FormatPostPitbullDatalink(rf.PostPitbullDatalink)));
                    lines.Add(new UnitReferenceFact("Chaff Reject", UnitReferenceFormat.FormatChaffResistanceLabel(rf.ChaffRejectionScale)));
                }
                if (EwPlugin.IsActive)
                {
                    MissileEwProfile ew = EwTableDatabase.ResolveMissileProfile(ammoId, isAntiRadiation: false);
                    lines.Add(new UnitReferenceFact("ECCM", UnitReferencePatchHelpers.FormatSeekerEccmTier(ew.Tier)));
                }
                if (mp != null)
                {
                    string cecLine = UnitReferencePatchHelpers.FormatCecMissileLine(mp);
                    if (!string.IsNullOrEmpty(cecLine))
                        lines.Add(new UnitReferenceFact("CEC / Link", cecLine));
                }
            }
            else if (guidance == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
            {
                bool hasMidCourse = (ap?._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance) ||
                    (mp != null && mp.AllowMidCourseHandoff);
                lines.Add(new UnitReferenceFact("Guidance", hasMidCourse
                    ? "Midcourse Datalink + Terminal Illum."
                    : "Home-All-The-Way (Continuous Illum.)"));
                if (SeekerPlugin.IsActive && ap != null)
                {
                    RfSeekerProfile rf = SeekerStateManager.ResolveProfile(ap);
                    string band = UnitReferenceFormat.FormatBand(rf.Band);
                    string gen = UnitReferenceFormat.FormatRfGeneration(rf.Generation);
                    lines.Add(new UnitReferenceFact("Seeker", string.IsNullOrEmpty(band) ? gen : $"{gen} · {band}"));
                    lines.Add(new UnitReferenceFact("Gimbal", $"±{rf.EffectiveGimbalHalfDeg:F0}°"));
                    if (rf.HasDoppler)
                        lines.Add(new UnitReferenceFact("Doppler", "Look-Down / Velocity Notch"));
                    lines.Add(new UnitReferenceFact("Chaff Reject", UnitReferenceFormat.FormatChaffResistanceLabel(rf.ChaffRejectionScale)));
                }
                if (mp != null && mp.RequiredSarhFamily != SarhIllumFamily.None)
                    lines.Add(new UnitReferenceFact("Illuminator", UnitReferencePatchHelpers.FormatSarhFamily(mp.RequiredSarhFamily)));
                if (EwPlugin.IsActive)
                {
                    MissileEwProfile ew = EwTableDatabase.ResolveMissileProfile(ammoId, isAntiRadiation: false);
                    lines.Add(new UnitReferenceFact("ECCM", UnitReferencePatchHelpers.FormatSeekerEccmTier(ew.Tier)));
                }
                if (mp != null)
                {
                    string cecLine = UnitReferencePatchHelpers.FormatCecMissileLine(mp);
                    if (!string.IsNullOrEmpty(cecLine))
                        lines.Add(new UnitReferenceFact("CEC / Link", cecLine));
                }
            }
            else if (isPureRadioCmd)
            {
                lines.Add(new UnitReferenceFact("Guidance", "Launcher Radar Tracking + Radio Uplink"));
                if (EwPlugin.IsActive)
                {
                    MissileEwProfile ew = EwTableDatabase.ResolveMissileProfile(ammoId, isAntiRadiation: false);
                    lines.Add(new UnitReferenceFact("Link ECCM", UnitReferencePatchHelpers.FormatSeekerEccmTier(ew.Tier)));
                }
                if (SeekerPlugin.IsActive && ap != null)
                {
                    RfSeekerProfile rf = SeekerStateManager.ResolveProfile(ap);
                    lines.Add(new UnitReferenceFact("Chaff Reject", UnitReferenceFormat.FormatChaffResistanceLabel(rf.ChaffRejectionScale)));
                }
            }
            else if (guidance == AmmunitionParameters.GuidanceType.AntiRadiationHoming)
            {
                if (SeekerPlugin.IsActive && ap != null)
                {
                    RfSeekerProfile rf = SeekerStateManager.ResolveProfile(ap);
                    string band = UnitReferenceFormat.FormatBand(rf.Band);
                    lines.Add(new UnitReferenceFact("Seeker", string.IsNullOrEmpty(band) ? "Passive RF Receiver" : $"Passive RF Receiver · {band}"));
                    lines.Add(new UnitReferenceFact("Gimbal", $"±{rf.EffectiveGimbalHalfDeg:F0}°"));
                }
                if (EwPlugin.IsActive)
                {
                    MissileEwProfile ew = EwTableDatabase.ResolveMissileProfile(ammoId, isAntiRadiation: true);
                    lines.Add(new UnitReferenceFact("ECCM", UnitReferencePatchHelpers.FormatSeekerEccmTier(ew.Tier)));
                }
            }
            else if (guidance == AmmunitionParameters.GuidanceType.IRHoming && SeekerPlugin.IsActive && ap != null)
            {
                SPEAR.Core.IrSeekerProfile ir = SeekerStateManager.ResolveIrProfile(ap);
                lines.Add(new UnitReferenceFact("Seeker", UnitReferenceFormat.FormatIrGeneration(ir.Generation)));
                lines.Add(new UnitReferenceFact("Flare CCM", UnitReferenceFormat.FormatIrCcmTier(ir.CcmTier)));
                lines.Add(new UnitReferenceFact("Gimbal", $"±{ir.EffectiveGimbalHalfDeg:F0}°"));
                if (ir.HasPassiveRfMode)
                    lines.Add(new UnitReferenceFact("Dual Mode", "Passive RF Cue + IR"));
                lines.Add(new UnitReferenceFact("EW / Weather", "RF Jam Immune · Cloud/DIRCM sensitive"));
            }
            else if (guidance == AmmunitionParameters.GuidanceType.TVHoming && SeekerPlugin.IsActive && ap != null)
            {
                OpticalSeekerProfile tv = SeekerStateManager.ResolveTvProfile(ap);
                lines.Add(new UnitReferenceFact("Seeker", OpticalSeekerProfile.ToShortBadge(in tv)));
                lines.Add(new UnitReferenceFact("Gimbal", $"±{tv.EffectiveGimbalHalfDeg:F0}°"));
                lines.Add(new UnitReferenceFact("Conditions", weapon.HasDayOnlySeeker
                    ? "Daylight Only · Dusk/Glare/Cloud Sensitive"
                    : "Night-Capable · Cloud/Glare Sensitive"));
                lines.Add(new UnitReferenceFact("EW", "RF Jam Immune"));
            }
            else if (guidance == AmmunitionParameters.GuidanceType.LaserHoming && SeekerPlugin.IsActive && ap != null)
            {
                OpticalSeekerProfile laser = SeekerStateManager.ResolveLaserProfile(ap);
                lines.Add(new UnitReferenceFact("Seeker", isBeamRider
                    ? "Beam-Rider (Rides Launcher Beam)"
                    : OpticalSeekerProfile.ToShortBadge(in laser)));
                lines.Add(new UnitReferenceFact("Weather", "Blocked by overcast · Rain/smoke loss"));
                lines.Add(new UnitReferenceFact("EW", "RF Jam Immune"));
            }

            if (DynamicRcsPlugin.IsActive && !string.IsNullOrEmpty(ammoId) &&
                RcsTables.TryResolveMissileProfile(ammoId, out MissileProfileRule mr) &&
                mr.PropulsionClass == MissilePropulsionClass.StealthTurbojetCruise)
            {
                lines.Add(new UnitReferenceFact("RCS Signature", "Low-Observable Cruise Airframe"));
            }

            if (lines.Count > 0)
                __result = UnitReferenceFormat.FormatSectionBlock(__result, header, lines);
        }
    }

    [HarmonyPatch(typeof(SensorInfoTabViewModel), nameof(SensorInfoTabViewModel.RebuildInfo))]
    internal static class SensorInfoTabSpearParityPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SensorInfoTabViewModel __instance)
        {
            if (!UnitReferencePlugin.IsActive || __instance == null || __instance.System == null)
                return;

            if (__instance.Kind == SensorInfoTabViewModel.TabKind.Visual &&
                DynamicIrPlugin.IsActive &&
                __instance.System is SensorSystemVisual ssv)
            {
                if (!ThermalProfileCatalog.IsKnownInfraredSystem(ssv))
                    return;

                ThermalProfileCatalog.ClassifyIrSensorSpecs(
                    ssv._systemName,
                    ssv._maxRangeMultiplier,
                    ssv._lookDownMultiplier,
                    out IrSensorBandClass band,
                    out _,
                    out _,
                    out _,
                    out bool isMaws);

                var sb = new StringBuilder(256);
                if (!string.IsNullOrEmpty(__instance.InfoText))
                    sb.AppendLine(__instance.InfoText);
                sb.AppendLine("─────────────────────────");
                sb.AppendLine("Class: " + (isMaws ? "MAWS / Launch Warning IR" : UnitReferencePatchHelpers.FormatIrBandClass(band)));
                sb.AppendLine("EW: Passive · Immune to RF Jamming");
                sb.Append("Weather: Attenuated by clouds, rain & fog");
                UnitReferencePatchHelpers.SetSensorInfoText(__instance, sb.ToString());
            }
            else if (__instance.Kind == SensorInfoTabViewModel.TabKind.Esm &&
                EwPlugin.IsActive &&
                __instance.System is SensorSystemESM esm)
            {
                string hostName = esm._baseObject?._obp?._objectIniName;
                ReceiverTier tier = EwTableDatabase.ReceiverProfile(esm._systemName, hostName);
                var sb = new StringBuilder(256);
                if (!string.IsNullOrEmpty(__instance.InfoText))
                    sb.AppendLine(__instance.InfoText);
                sb.AppendLine("─────────────────────────");
                sb.AppendLine("Receiver: " + UnitReferencePatchHelpers.FormatReceiverTier(tier));
                sb.Append("Role: Passive ESM · Bearing DF / Triangulation");
                UnitReferencePatchHelpers.SetSensorInfoText(__instance, sb.ToString());
            }
        }
    }
}
