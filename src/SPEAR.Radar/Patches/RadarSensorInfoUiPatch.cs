#nullable disable
using System;
using System.Text;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Radar.State;
using UnityEngine;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Upgrades Sea Power's native in-mission Sensor Info window (text spec block + 251-point
    /// Signal Excess range graph) with live SPEAR radar physics. Vanilla Unit Reference
    /// encyclopedia stat cards (MuseumRadarEntry) are intentionally deferred to a future pass.
    /// </summary>
    [HarmonyPatch(typeof(SensorInfoTabViewModel), nameof(SensorInfoTabViewModel.RebuildInfo))]
    internal static class RadarSensorInfoTextPatch
    {
        private delegate void SetInfoTextDelegate(SensorInfoTabViewModel instance, string value);
        private static readonly SetInfoTextDelegate SetInfoText = BuildInfoTextSetter();

        private static SetInfoTextDelegate BuildInfoTextSetter()
        {
            var prop = AccessTools.Property(typeof(SensorInfoTabViewModel), nameof(SensorInfoTabViewModel.InfoText));
            var setter = prop?.GetSetMethod(nonPublic: true);
            return setter != null ? AccessTools.MethodDelegate<SetInfoTextDelegate>(setter) : null;
        }

        [HarmonyPostfix]
        private static void Postfix(SensorInfoTabViewModel __instance)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.EnableSensorInfoPanel || SetInfoText == null ||
                __instance == null || __instance.Kind != SensorInfoTabViewModel.TabKind.Radar ||
                !(__instance.System is SensorSystemRadar ssr) || ssr._radar?._rp == null)
            {
                return;
            }

            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            // Pitfall #78: Allow slaved CW illuminators (e.g. AN/SPG-62) to display their illuminator spec block.
            if (!profile.IsSlavedIlluminator && RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                return;

            bool isFcr = ssr._type == SensorSystemRadar.RadarType.Targeting;
            bool isDir = ssr._type == SensorSystemRadar.RadarType.DirectedSearch;
            ObjectBase host = ssr._baseObject;
            bool obs = host != null && ReactionTime.ObserveActive(host);
            float scale = obs ? ReactionTime.ScaleFor(host) : 1f;

            var sb = new StringBuilder(256);
            string baseText = __instance.InfoText;
            if (!string.IsNullOrEmpty(baseText))
                sb.AppendLine(baseText);

            sb.AppendLine("─────────────────────────");
            sb.Append("Class: ").Append(FormatAntenna(profile.Antenna)).Append(" · ").Append(FormatSignal(profile.SignalClass));
            if (ssr._radar._rp._frequency == Globals.Frequency.Undefined && profile.Band != RfBand.Unknown)
                sb.Append(" · ").Append(FormatBand(profile.Band));
            sb.AppendLine();

            string topo = FormatTopology(profile.ArrayTopology);
            if (profile.FaceCantDeg > 0.5f && profile.ArrayTopology != RadarArrayTopology.None)
                sb.Append("Array: ").Append(topo).Append($" (cant {profile.FaceCantDeg:F0}°)").AppendLine();
            else
                sb.Append("Array: ").AppendLine(topo);

            if (isFcr)
            {
                sb.AppendLine(profile.IsSlavedIlluminator
                    ? "Mode: Slaved Illuminator"
                    : $"FCR Coast: {profile.FcrCoastSeconds:F1} s");
            }
            else
            {
                float period = RadarConfig.EnableAntennaScanCadence
                    ? RadarAntennaMath.ResolveEffectiveSweepPeriod(in profile, isDir, ssr.ScanPeriodSeconds, obs, scale)
                    : (ssr.ScanPeriodSeconds > 0.01f ? ssr.ScanPeriodSeconds : 4.0f);
                bool twoSweep = RadarConfig.EnableAntennaScanCadence
                    ? RadarAntennaMath.RequiresTwoSweepConfirm(in profile, isDir, obs)
                    : !isDir;
                sb.AppendLine($"Scan: {period:F1} s · {(twoSweep ? "2-sweep" : "1-sweep")} confirm");
            }

            bool isAwacsCone = profile.IsAwacs && !profile.IsMaritimePeriscopeOptimized;
            sb.AppendLine(isAwacsCone
                ? $"Max Elevation: ±{profile.MaxElevationDeg:F0}° (zenith & nadir cone)"
                : $"Max Elevation: {profile.MaxElevationDeg:F0}° (blind > {profile.MaxElevationDeg:F0}°)");

            sb.Append("Traits: ");
            sb.Append((isFcr || profile.Is3D) ? "3D Altitude" : "2D Only (No Altitude)");
            if (profile.SignalClass == RadarSignalClass.EarlyPulseDoppler || profile.SignalClass == RadarSignalClass.ModernDigitalPd)
                sb.Append(" · Look-Down");
            if (profile.IsMaritimePeriscopeOptimized)
                sb.Append(" · Periscope");
            if (profile.IsAwacs)
                sb.Append(" · AWACS");
            if (profile.IsSlavedIlluminator)
                sb.Append(" · Illuminator");
            if (DynamicEwMod.EwPlugin.IsActive && ssr._radar?._rp != null)
            {
                DynamicEwMod.Data.EwExternalProfileLoader.EnsureLoaded();
                float legacyJamRes = SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(ssr._radar._rp._jamResistanceDb);
                var ewProfile = DynamicEwMod.Data.EwTableDatabase.GetRadarProfile(
                    ssr._radar._rp._systemName, legacyJamRes, isFcr);
                sb.AppendLine();
                sb.Append("ECCM: ").Append(ewProfile.Tier switch
                {
                    DynamicEwMod.Data.RadarEccmTier.LPI => "LPI / Low-Intercept",
                    DynamicEwMod.Data.RadarEccmTier.AESA => "AESA (Very High)",
                    DynamicEwMod.Data.RadarEccmTier.PESA => "PESA (High)",
                    DynamicEwMod.Data.RadarEccmTier.Monopulse => "Monopulse (Moderate)",
                    _ => "Legacy Mechanical (Low)"
                });
            }

            SetInfoText(__instance, sb.ToString());
        }

        private static string FormatBand(RfBand band) => band switch
        {
            RfBand.Vhf => "VHF-Band",
            RfBand.Uhf => "UHF-Band",
            RfBand.L => "L-Band",
            RfBand.S => "S-Band",
            RfBand.C => "C-Band",
            RfBand.X => "X-Band",
            RfBand.Ku => "Ku-Band",
            RfBand.K => "K-Band",
            RfBand.Ka => "Ka-Band",
            _ => string.Empty
        };

        private static string FormatAntenna(RadarAntennaKind kind) => kind switch
        {
            RadarAntennaKind.Aesa => "AESA",
            RadarAntennaKind.Pesa => "PESA",
            RadarAntennaKind.Mechanical3D => "Mechanical 3D",
            _ => "Mechanical 2D"
        };

        private static string FormatSignal(RadarSignalClass sig) => sig switch
        {
            RadarSignalClass.ModernDigitalPd => "Modern Digital PD",
            RadarSignalClass.EarlyPulseDoppler => "Early Pulse-Doppler",
            RadarSignalClass.Mti => "MTI",
            _ => "Non-Coherent Pulse"
        };

        private static string FormatTopology(RadarArrayTopology topo) => topo switch
        {
            RadarArrayTopology.SingleFixedFace => "Single Fixed Face",
            RadarArrayTopology.RepositionableFace => "Repositionable Face",
            RadarArrayTopology.FourFaceFixed => "4-Face Fixed",
            RadarArrayTopology.SixFaceFixed => "6-Face Fixed",
            RadarArrayTopology.ThreeFaceFixed => "3-Face Fixed",
            RadarArrayTopology.SideLookingEndfire => "Side-Looking + End-Fire",
            RadarArrayTopology.SideLookingDual => "Side-Looking Dual",
            RadarArrayTopology.RotatingPhasedArray => "Rotating Phased Array",
            _ => "Rotating Dish"
        };
    }

    [HarmonyPatch(typeof(SensorInfoViewModel), "PlotRadar")]
    internal static class RadarSensorInfoGraphPatch
    {
        private delegate float BaseMaxRangeDelegate(float peakPower, float gainFactor, float waveLength, float rcs);
        private delegate void FinishPlotDelegate(SensorInfoViewModel instance, float[] se, float threshold);
        private delegate void SetStatusTextDelegate(SensorInfoViewModel instance, string value);

        private static readonly BaseMaxRangeDelegate InvokeBaseMaxRange = BuildBaseMaxRangeDelegate();

        private static BaseMaxRangeDelegate BuildBaseMaxRangeDelegate()
        {
            var mi = AccessTools.Method(typeof(RadarCalculator), "BaseMaxDetectionRangeMeter",
                new[] { typeof(float), typeof(float), typeof(float), typeof(float) });
            return mi != null ? AccessTools.MethodDelegate<BaseMaxRangeDelegate>(mi) : null;
        }

        private static readonly FinishPlotDelegate InvokeFinishPlot =
            AccessTools.MethodDelegate<FinishPlotDelegate>(
                AccessTools.Method(typeof(SensorInfoViewModel), "FinishPlot", new[] { typeof(float[]), typeof(float) }));

        private static readonly SetStatusTextDelegate SetStatusText = BuildStatusSetter();

        private static SetStatusTextDelegate BuildStatusSetter()
        {
            var prop = AccessTools.Property(typeof(SensorInfoViewModel), nameof(SensorInfoViewModel.StatusText));
            var setter = prop?.GetSetMethod(nonPublic: true);
            return setter != null ? AccessTools.MethodDelegate<SetStatusTextDelegate>(setter) : null;
        }

        [HarmonyPrefix]
        private static bool Prefix(SensorInfoViewModel __instance, SensorInfoTabViewModel tab, SimpleObjectParameters target)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.EnableSensorInfoGraph ||
                InvokeFinishPlot == null || SetStatusText == null ||
                __instance == null || tab == null || target == null ||
                !(tab.System is SensorSystemRadar ssr) || ssr._radar?._rp == null)
            {
                return true;
            }

            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            if (RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                return true;

            RadarParameters rp = ssr._radar._rp;
            float targetRcs = __instance.TargetRCS;
            if (targetRcs <= 0f)
            {
                SetStatusText(__instance, Singleton<LanguageResourceHandler>.Instance.getText("SensorInfo", "NoDetectionPossible", logError: false));
                return false;
            }

            bool isVessel = target._objectType == ObjectBase.ObjectType.Vessel;
            bool isSub = target._objectType == ObjectBase.ObjectType.Submarine;
            bool isSurfaceOrSub = isVessel || isSub;
            float targetHeightU = isSurfaceOrSub ? 0f : (Mathf.Max(__instance.TargetAltitudeFt, 0f) * 0.00453571f);

            if (ssr._type != SensorSystemRadar.RadarType.Targeting)
            {
                bool inAlt = rp._maxAltitude <= 0f
                    ? isSurfaceOrSub
                    : (targetHeightU <= rp._maxAltitude && targetHeightU >= Mathf.Max(rp._minAltitude, 0f));
                if (!inAlt)
                {
                    SetStatusText(__instance, Singleton<LanguageResourceHandler>.Instance.getText("SensorInfo", "OutsideAltitudeCoverage", logError: false));
                    return false;
                }
            }

            float r0Meters = InvokeBaseMaxRange != null
                ? InvokeBaseMaxRange(rp._peakPower, rp._gainFactor, rp._waveLength, targetRcs)
                : (float)Math.Pow((double)(rp._peakPower * 1000f * Mathf.Pow(rp._gainFactor, 2f) * Mathf.Pow(rp._waveLength, 2f) * targetRcs) /
                    (Globals.RcsValues._minDetectableReturnPowerRadar * 1000.0 * (double)Mathf.Pow(MathF.PI * 4f, 3f)), 0.25);
            float minInstrMeters = rp._minRange * SpearUnits.MetersPerUnity;
            float maxInstrMeters = rp._maxRange * SpearUnits.MetersPerUnity;
            float sensorPosY = (tab.System._mountObject != null)
                ? tab.System.SensorPosition.y
                : (__instance.ObjectBase != null ? __instance.ObjectBase.getUnityPosition().y : 0f);
            // Pitfall #73: Clamp submerged submarine radar height for realistic periscope/surfaced plot.
            if (__instance.ObjectBase is Submarine && sensorPosY < 0.05f)
                sensorPosY = 0.05f;

            float horizonMeters = RadarCalculator.getRadarHorizon(sensorPosY, targetHeightU) * SpearUnits.MetersPerUnity;

            // Pitfall #64: RCS-calibrated target mast height from SimpleObjectParameters.
            RadarTargetDomain domain;
            float targetAslM;
            float targetMastM;
            if (isVessel)
            {
                domain = RadarTargetDomain.SurfaceVessel;
                targetAslM = 0f;
                targetMastM = targetRcs < 100f ? 8f : (targetRcs < 5000f ? 22f : 35f);
            }
            else if (isSub)
            {
                domain = targetRcs <= 5f ? RadarTargetDomain.SubmarinePeriscope : RadarTargetDomain.SurfaceVessel;
                targetAslM = 0f;
                targetMastM = targetRcs <= 5f ? 3.0f : 6.0f;
            }
            else
            {
                domain = RadarTargetDomain.Airborne;
                targetAslM = Mathf.Max(__instance.TargetAltitudeFt, 0f) * 0.3048f;
                targetMastM = 5.0f;
            }

            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
            bool isAirborneHost = __instance.ObjectBase != null && __instance.ObjectBase.IsAirUnit;
            float closingSpeedKt = isSurfaceOrSub ? 15f : 250f;
            float maxRangeNm = Mathf.Max(__instance.MaxRangeNM, 1f);
            Vec3 sPos = new Vec3(0f, sensorPosY, 0f);
            Vec3 fwd = new Vec3(0f, 0f, 1f);
            Vec3 up = new Vec3(0f, 1f, 0f);
            Vec3 tVel = new Vec3(0f, 0f, -closingSpeedKt * SpearUnits.UnityPerSecPerKnot);
            int hostUid = __instance.ObjectBase != null ? __instance.ObjectBase.UniqueID : 0;

            float[] se = new float[251];
            for (int j = 0; j <= 250; j++)
            {
                float rangeNm = Mathf.Max(maxRangeNm * j / 250f, 0.001f);
                float rangeMeters = rangeNm * 1852f;
                if (rangeMeters > horizonMeters || rangeMeters < minInstrMeters || r0Meters <= 0f)
                {
                    se[j] = -60f;
                    continue;
                }

                float rangeU = rangeMeters * SpearUnits.UnityPerMeter;
                Vec3 tPos = new Vec3(0f, targetHeightU, rangeU);
                AntennaEval ant = RadarAntennaMath.EvaluateAntennaGainAndElevation(
                    in profile,
                    sPos,
                    tPos,
                    fwd,
                    up,
                    fwd,
                    isAirborneHost,
                    rp._mountRotatable,
                    ssr._horizontalViewArc.x,
                    ssr._horizontalViewArc.y,
                    ssr._verticalViewArc.y,
                    rp._beamWidth,
                    domain,
                    isRangeEstimate: true,
                    // Pitfall #75: Plot peak boresight-azimuth range + true elevation/zenith blind cone
                    // (otherwise SideLookingDual Erieye_ER and fixed-sector faces plot flat -60 dB at 0 deg).
                    enableArrayScanLoss: false,
                    enableElevationEnvelope: RadarConfig.EnableElevationEnvelope);

                if (ant.IsHardBlind)
                {
                    se[j] = -60f;
                    continue;
                }

                RadarPropagationResult res = RadarPropagationMath.Evaluate(
                    in profile,
                    in env,
                    sPos,
                    tPos,
                    tVel,
                    targetAslM,
                    targetMastM,
                    terrainAltU: -1f,
                    targetRcs,
                    isOverLand: false,
                    domain,
                    hostUid,
                    targetUid: 0,
                    r0Meters,
                    r0Meters,
                    useInstantWaveShadow: false,
                    RadarConfig.EnableLookdownAndDoppler,
                    RadarConfig.EnableMultipathAndWaveShadow,
                    RadarConfig.EnableSurfaceSeaClutter,
                    RadarConfig.EnableWeatherAttenuation,
                    in ant);

                float finalM = maxInstrMeters > 0f ? Mathf.Min(res.FinalRangeMeters, maxInstrMeters) : res.FinalRangeMeters;
                if (finalM <= 0f)
                {
                    se[j] = -60f;
                    continue;
                }

                float margin = 40f * Mathf.Log10(finalM / rangeMeters);
                se[j] = Mathf.Clamp(margin, -60f, 60f);
            }

            InvokeFinishPlot(__instance, se, 0f);
            return false;
        }
    }
}
