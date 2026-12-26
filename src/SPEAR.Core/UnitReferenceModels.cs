using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SPEAR.Core
{
    public readonly struct UnitReferenceFact
    {
        public readonly string Label;
        public readonly string Value;

        public UnitReferenceFact(string label, string value)
        {
            Label = label ?? string.Empty;
            Value = value ?? string.Empty;
        }
    }

    /// <summary>
    /// Shared pure-C# formatter and card-assembly helpers for Sea Power's native
    /// Unit Reference stat cards and in-mission Sensor Info panels.
    /// Zero Unity/SeaPower dependencies so every formatting and override rule is offline-testable.
    /// </summary>
    public static class UnitReferenceFormat
    {
        public const string WeaponBlockMarker = "── Seeker & Countermeasures ──";

        public const string HeaderArh = "── Active Radar Homing ──";
        public const string HeaderSarh = "── Semi-Active Radar Homing ──";
        public const string HeaderRadioCommand = "── Command-Guided (Radio / CLOS) ──";
        public const string HeaderArm = "── Anti-Radiation Homing ──";
        public const string HeaderIr = "── IR / Imaging IR Homing ──";
        public const string HeaderTv = "── TV / Electro-Optical Homing ──";
        public const string HeaderLaserSalh = "── Laser Homing (SALH) ──";
        public const string HeaderLaserBeamRider = "── Laser Beam-Rider ──";
        public const string HeaderChaff = "── RF Countermeasure (Chaff) ──";

        public const string HeaderRadarSearch = "── Radar Characteristics ──";
        public const string HeaderRadarAwacs = "── Airborne Early Warning Radar ──";
        public const string HeaderRadarFcr = "── Fire-Control Radar ──";
        public const string HeaderRadarIlluminator = "── CW Illuminator ──";
        public const string HeaderEcm = "── Electronic Attack (ECM) ──";
        public const string HeaderEsm = "── Electronic Support (ESM) ──";
        public const string HeaderIrSensor = "── Infrared / Electro-Optical Sensor ──";
        public const string HeaderLaserPod = "── Laser Designator Pod ──";

        public static string EscapeXml(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return value!
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&apos;");
        }

        public static void UpsertFact(List<UnitReferenceFact> facts, string label, string? value)
        {
            if (facts == null || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
                return;

            string trimmedLabel = label.Trim();
            string trimmedValue = value!.Trim();
            for (int i = 0; i < facts.Count; i++)
            {
                if (string.Equals(facts[i].Label, trimmedLabel, StringComparison.OrdinalIgnoreCase))
                {
                    facts[i] = new UnitReferenceFact(trimmedLabel, trimmedValue);
                    return;
                }
            }

            facts.Add(new UnitReferenceFact(trimmedLabel, trimmedValue));
        }

        public static void RemoveFactByLabel(List<UnitReferenceFact> facts, params string[] candidateLabels)
        {
            if (facts == null || candidateLabels == null || candidateLabels.Length == 0)
                return;

            for (int i = facts.Count - 1; i >= 0; i--)
            {
                for (int j = 0; j < candidateLabels.Length; j++)
                {
                    if (!string.IsNullOrEmpty(candidateLabels[j]) &&
                        string.Equals(facts[i].Label, candidateLabels[j], StringComparison.OrdinalIgnoreCase))
                    {
                        facts.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        public static string FormatRcsSqm(float rcsSqm)
        {
            if (float.IsNaN(rcsSqm) || float.IsInfinity(rcsSqm) || rcsSqm <= 0f)
                return "—";

            if (rcsSqm < 0.001f)
                return rcsSqm.ToString("0.####", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 0.01f)
                return rcsSqm.ToString("0.000", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 0.1f)
                return rcsSqm.ToString("0.00", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 10f)
                return rcsSqm.ToString("0.0#", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 100f)
                return rcsSqm.ToString("0.#", CultureInfo.InvariantCulture) + " m²";
            return Math.Round(rcsSqm).ToString("N0", CultureInfo.InvariantCulture) + " m²";
        }

        public static string ClassifyAircraftRcsTier(float cleanNoseSqm, bool isStealthAirframe)
        {
            if (isStealthAirframe || cleanNoseSqm <= 0.02f)
                return cleanNoseSqm <= 0.005f ? "Very Low-Observable" : "Low-Observable";
            if (cleanNoseSqm <= 0.5f)
                return "Reduced RCS";
            if (cleanNoseSqm <= 3.0f)
                return "Standard Fighter";
            if (cleanNoseSqm <= 12.0f)
                return "Medium Airframe";
            return "Large Airframe";
        }

        public static string FormatAircraftRcsValue(
            float cleanNoseSqm,
            float cleanBeamSqm,
            bool isStealthAirframe,
            string? activeLoadoutName,
            float loadedStoreNoseDeltaSqm,
            float loadedStoreBeamDeltaSqm,
            int externalStoreCount,
            bool hasExternalStores)
        {
            string tier = ClassifyAircraftRcsTier(cleanNoseSqm, isStealthAirframe);
            if (!hasExternalStores || externalStoreCount <= 0 ||
                (loadedStoreNoseDeltaSqm <= 0.0005f && loadedStoreBeamDeltaSqm <= 0.0005f))
            {
                string loadoutSuffix = !string.IsNullOrEmpty(activeLoadoutName) &&
                    !string.Equals(activeLoadoutName, "None", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(activeLoadoutName, "Default", StringComparison.OrdinalIgnoreCase)
                    ? " (clean/internal)"
                    : " (clean)";
                return $"{tier} · Nose ~{FormatRcsSqm(cleanNoseSqm)} / Beam ~{FormatRcsSqm(cleanBeamSqm)}{loadoutSuffix}";
            }

            float loadedNose = cleanNoseSqm + Math.Max(0f, loadedStoreNoseDeltaSqm);
            float loadedBeam = cleanBeamSqm + Math.Max(0f, loadedStoreBeamDeltaSqm);
            string loadedTier = ClassifyAircraftRcsTier(loadedNose, isStealthAirframe && loadedNose <= 0.05f);
            return $"{loadedTier} · Nose ~{FormatRcsSqm(loadedNose)} / Beam ~{FormatRcsSqm(loadedBeam)} (clean {FormatRcsSqm(cleanNoseSqm)}, +{externalStoreCount} stores)";
        }

        public static string FormatVesselRcsValue(string tierLabel, float bowSqm, float broadsideSqm)
        {
            string tier = string.IsNullOrWhiteSpace(tierLabel) ? "Conventional" : tierLabel.Trim();
            if (bowSqm > 0f && broadsideSqm > 0f)
                return $"{tier} · Bow ~{FormatRcsSqm(bowSqm)} / Beam ~{FormatRcsSqm(broadsideSqm)}";
            if (broadsideSqm > 0f)
                return $"{tier} · Beam ~{FormatRcsSqm(broadsideSqm)}";
            return tier;
        }

        public static string FormatBand(RfBand band) => band switch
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

        public static string FormatAntennaKind(RadarAntennaKind kind) => kind switch
        {
            RadarAntennaKind.Aesa => "AESA",
            RadarAntennaKind.Pesa => "PESA",
            RadarAntennaKind.Mechanical3D => "Mechanical 3D",
            _ => "Mechanical 2D"
        };

        public static string FormatSignalClass(RadarSignalClass signal) => signal switch
        {
            RadarSignalClass.ModernDigitalPd => "Modern Digital PD",
            RadarSignalClass.EarlyPulseDoppler => "Early Pulse-Doppler",
            RadarSignalClass.Mti => "MTI",
            _ => "Non-Coherent Pulse"
        };

        public static string FormatRadarTopology(RadarArrayTopology topology, float faceCantDeg = 0f)
        {
            string name = topology switch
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
            if (faceCantDeg > 0.5f && topology != RadarArrayTopology.None)
                return $"{name} (cant {faceCantDeg:F0}°)";
            return name;
        }

        public static string FormatRadarTraits(in RadarProfile profile, bool isTargeting)
        {
            var sb = new StringBuilder(64);
            sb.Append((isTargeting || profile.Is3D) ? "3D Altitude" : "2D Only (No Altitude)");
            if (profile.SignalClass == RadarSignalClass.EarlyPulseDoppler ||
                profile.SignalClass == RadarSignalClass.ModernDigitalPd)
                sb.Append(" · Look-Down");
            if (profile.IsMaritimePeriscopeOptimized)
                sb.Append(" · Periscope");
            if (profile.IsAwacs)
                sb.Append(" · AWACS");
            if (profile.IsSlavedIlluminator)
                sb.Append(" · Illuminator");
            return sb.ToString();
        }

        public static string FormatRadarElevation(in RadarProfile profile)
        {
            bool isAwacsCone = profile.IsAwacs && !profile.IsMaritimePeriscopeOptimized;
            return isAwacsCone
                ? $"±{profile.MaxElevationDeg:F0}° (zenith & nadir cone)"
                : $"{profile.MaxElevationDeg:F0}° (blind > {profile.MaxElevationDeg:F0}°)";
        }

        public static string FormatPostPitbullDatalink(PostPitbullDatalinkKind kind) => kind switch
        {
            PostPitbullDatalinkKind.TwoWayNetwork => "2-Way Networked (CEC / Midcourse)",
            PostPitbullDatalinkKind.OneWayLauncher => "1-Way Launcher Uplink",
            _ => "Autonomous (No Post-Pitbull DL)"
        };

        public static string FormatRfGeneration(RfSeekerGeneration gen) => gen switch
        {
            RfSeekerGeneration.AesaDigital => "AESA Digital",
            RfSeekerGeneration.ModernMonopulsePd => "Modern Monopulse PD",
            RfSeekerGeneration.EarlyMonopulsePd => "Early Monopulse PD",
            RfSeekerGeneration.ConicalScan => "Conical Scan",
            _ => "RF Seeker"
        };

        public static string FormatIrGeneration(IrSeekerGeneration gen) => gen switch
        {
            IrSeekerGeneration.ImagingIirAsuwLand => "Imaging IIR (ASuW/Land)",
            IrSeekerGeneration.ThermalContrastAsuw => "Thermal Contrast (ASuW)",
            IrSeekerGeneration.DualBandIir => "Dual-Band IIR",
            IrSeekerGeneration.AllAspectCooledMwir => "All-Aspect Cooled MWIR",
            IrSeekerGeneration.RearAspectCooled => "Rear-Aspect Cooled IR",
            _ => "Rear-Aspect Uncooled IR"
        };

        public static string FormatIrCcmTier(IrFlareCcmTier tier) => tier switch
        {
            IrFlareCcmTier.ImagingFpa => "Imaging FPA (High Flare Reject)",
            IrFlareCcmTier.TwoColorRosette => "Two-Color / Rosette CCM",
            IrFlareCcmTier.BasicSlope => "Basic Slope Reject",
            _ => "No Flare Rejection"
        };

        public static string FormatChaffResistanceLabel(float chaffRejectionScale)
        {
            if (chaffRejectionScale >= 2.5f) return "High (Doppler / AESA)";
            if (chaffRejectionScale >= 1.5f) return "Moderate (PD Discrimination)";
            if (chaffRejectionScale >= 0.9f) return "Standard (Range / Velocity Gate)";
            return "Low (Pulse / Wide Gate)";
        }

        public static string FormatCicRole(CicDatalinkRole role, int effectiveTier) => role switch
        {
            CicDatalinkRole.Cooperative => $"Cooperative (CEC · Tier {effectiveTier})",
            CicDatalinkRole.AutomatedC2 => $"Automated C2 (Tier {effectiveTier})",
            CicDatalinkRole.TrackRelay => $"Track Relay (Tier {effectiveTier})",
            CicDatalinkRole.ReceiveOnly => $"Receive-Only (Tier {effectiveTier})",
            _ => "Local CIC Only"
        };

        public static string FormatWeaponDescriptionWithSpearBlock(string? baseDescription, IReadOnlyList<UnitReferenceFact> lines)
            => FormatSectionBlock(baseDescription, WeaponBlockMarker, lines);

        public static string FormatSectionBlock(string? baseDescription, string sectionHeader, IReadOnlyList<UnitReferenceFact> lines)
        {
            string raw = baseDescription ?? string.Empty;
            if (string.IsNullOrWhiteSpace(sectionHeader) || lines == null || lines.Count == 0)
                return raw;

            string escapedHeader = EscapeXml(sectionHeader);
            // Idempotency guard in case a caller ever passes an already-annotated string.
            if (raw.IndexOf(sectionHeader, StringComparison.Ordinal) >= 0 ||
                raw.IndexOf(escapedHeader, StringComparison.Ordinal) >= 0)
                return raw;

            var sb = new StringBuilder(raw.Length + 256);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                sb.Append(raw.TrimEnd());
                sb.Append("<LineBreak/><LineBreak/>");
            }

            sb.Append(escapedHeader);
            for (int i = 0; i < lines.Count; i++)
            {
                string label = lines[i].Label;
                string value = lines[i].Value;
                if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
                    continue;
                sb.Append("<LineBreak/>");
                sb.Append(EscapeXml(label.Trim()));
                sb.Append(": ");
                sb.Append(EscapeXml(value.Trim()));
            }

            return sb.ToString();
        }
    }
}
