using System;
using System.Collections.Generic;
using System.IO;

namespace SPEAR.Core
{
    public enum AirOpsRastSystemKind
    {
        None = 0,
        HarpoonGrid = 1,
        Rast = 2,
        Beartrap = 3,
        Asist = 4
    }

    public readonly struct AirOpsDeckDamageState
    {
        public readonly float SustainedListDeg;
        public readonly float SustainedPitchDeg;
        public readonly int MaxFireSeverity;
        public readonly bool FlightDeckDamaged;

        public AirOpsDeckDamageState(
            float sustainedListDeg,
            float sustainedPitchDeg,
            int maxFireSeverity,
            bool flightDeckDamaged)
        {
            SustainedListDeg = float.IsFinite(sustainedListDeg) ? sustainedListDeg : 0f;
            SustainedPitchDeg = float.IsFinite(sustainedPitchDeg) ? sustainedPitchDeg : 0f;
            MaxFireSeverity = maxFireSeverity > 0 ? maxFireSeverity : 0;
            FlightDeckDamaged = flightDeckDamaged;
        }
    }

    public readonly struct AirOpsSeaStateResult
    {
        public readonly AirOpsSeaStateTier Tier;
        public readonly int NominalGreenMaxSs;
        public readonly int AmberMaxSs;
        public readonly int HardRedMinSs;
        public readonly AirOpsRastSystemKind EffectiveRastSystem;
        public readonly float CadenceMultiplier;

        public AirOpsSeaStateResult(
            AirOpsSeaStateTier tier,
            int nominalGreenMaxSs,
            int amberMaxSs,
            int hardRedMinSs,
            AirOpsRastSystemKind effectiveRastSystem,
            float cadenceMultiplier)
        {
            Tier = tier;
            NominalGreenMaxSs = Math.Clamp(nominalGreenMaxSs, 0, 12);
            AmberMaxSs = Math.Clamp(amberMaxSs, 0, 12);
            HardRedMinSs = Math.Clamp(hardRedMinSs, 0, 13);
            EffectiveRastSystem = effectiveRastSystem;
            CadenceMultiplier = float.IsFinite(cadenceMultiplier) && cadenceMultiplier > 0f ? cadenceMultiplier : 1f;
        }
    }

    /// <summary>
    /// Zero-allocation runtime lookup catalog for RAST, Beartrap, ASIST, and Harpoon-Grid
    /// ship/helicopter recovery assist compatibility. Loaded once from rast_recovery_catalog.csv.
    /// </summary>
    public sealed class AirOpsRastCatalog
    {
        private readonly struct CatalogRow
        {
            public readonly string Pattern;
            public readonly bool ExactMatch;
            public readonly AirOpsRastSystemKind System;
            public readonly int MaxSs;

            public CatalogRow(string pattern, bool exactMatch, AirOpsRastSystemKind system, int maxSs)
            {
                Pattern = pattern;
                ExactMatch = exactMatch;
                System = system;
                MaxSs = maxSs;
            }
        }

        private readonly CatalogRow[] _ships;
        private readonly CatalogRow[] _helos;

        public int ShipPatternCount => _ships.Length;
        public int HeloPatternCount => _helos.Length;

        public static readonly AirOpsRastCatalog Empty =
            new AirOpsRastCatalog(Array.Empty<CatalogRow>(), Array.Empty<CatalogRow>());

        private AirOpsRastCatalog(CatalogRow[] ships, CatalogRow[] helos)
        {
            _ships = ships;
            _helos = helos;
        }

        public static AirOpsRastCatalog LoadFromReader(TextReader reader)
        {
            if (reader == null)
                return Empty;

            var ships = new List<CatalogRow>(48);
            var helos = new List<CatalogRow>(24);

            string? line = reader.ReadLine(); // header
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                    continue;

                string[] parts = line.Split(',');
                if (parts.Length < 5)
                    continue;

                string kind = parts[0].Trim();
                string matchMode = parts[1].Trim();
                string pattern = parts[2].Trim();
                string systemToken = parts[3].Trim();
                if (string.IsNullOrEmpty(pattern))
                    continue;

                AirOpsRastSystemKind system = ParseSystemTag(systemToken);
                if (system == AirOpsRastSystemKind.None)
                    continue;

                if (!int.TryParse(parts[4].Trim(), out int maxSs))
                    maxSs = system == AirOpsRastSystemKind.HarpoonGrid ? 5 : 6;
                maxSs = Math.Clamp(maxSs, 4, system == AirOpsRastSystemKind.HarpoonGrid ? 5 : 6);

                bool exact = string.Equals(matchMode, "exact", StringComparison.OrdinalIgnoreCase);
                var row = new CatalogRow(pattern, exact, system, maxSs);

                if (string.Equals(kind, "ship", StringComparison.OrdinalIgnoreCase))
                    ships.Add(row);
                else if (string.Equals(kind, "helo", StringComparison.OrdinalIgnoreCase))
                    helos.Add(row);
            }

            return new AirOpsRastCatalog(ships.ToArray(), helos.ToArray());
        }

        public static AirOpsRastSystemKind ParseSystemTag(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return AirOpsRastSystemKind.None;

            if (tag.IndexOf("RAST", StringComparison.OrdinalIgnoreCase) >= 0)
                return AirOpsRastSystemKind.Rast;
            if (tag.IndexOf("BEARTRAP", StringComparison.OrdinalIgnoreCase) >= 0)
                return AirOpsRastSystemKind.Beartrap;
            if (tag.IndexOf("ASIST", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tag.IndexOf("SAMAHE", StringComparison.OrdinalIgnoreCase) >= 0)
                return AirOpsRastSystemKind.Asist;
            if (tag.IndexOf("HARPOON", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tag.IndexOf("DECK_LOCK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tag.IndexOf("DECKLOCK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tag.IndexOf("GRID", StringComparison.OrdinalIgnoreCase) >= 0)
                return AirOpsRastSystemKind.HarpoonGrid;

            return AirOpsRastSystemKind.None;
        }

        public bool TryMatchShip(
            string? iniName,
            string? nativeRecoveryAssistTag,
            out AirOpsRastSystemKind system,
            out int maxSs)
        {
            if (!string.IsNullOrEmpty(iniName))
            {
                for (int i = 0; i < _ships.Length; i++)
                {
                    ref readonly CatalogRow row = ref _ships[i];
                    bool hit = row.ExactMatch
                        ? string.Equals(iniName, row.Pattern, StringComparison.OrdinalIgnoreCase)
                        : iniName.IndexOf(row.Pattern, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (hit)
                    {
                        system = row.System;
                        maxSs = row.MaxSs;
                        return true;
                    }
                }
            }

            AirOpsRastSystemKind nativeSys = ParseSystemTag(nativeRecoveryAssistTag);
            if (nativeSys != AirOpsRastSystemKind.None)
            {
                system = nativeSys;
                maxSs = nativeSys == AirOpsRastSystemKind.HarpoonGrid ? 5 : 6;
                return true;
            }

            system = AirOpsRastSystemKind.None;
            maxSs = 4;
            return false;
        }

        public bool TryMatchHelo(
            string? iniName,
            AirOpsRastSystemKind shipSystem,
            bool nativeHasMatchingAssist)
        {
            if (shipSystem == AirOpsRastSystemKind.None)
                return false;

            if (nativeHasMatchingAssist)
                return true;

            if (string.IsNullOrEmpty(iniName))
                return false;

            for (int i = 0; i < _helos.Length; i++)
            {
                ref readonly CatalogRow row = ref _helos[i];
                bool hit = row.ExactMatch
                    ? string.Equals(iniName, row.Pattern, StringComparison.OrdinalIgnoreCase)
                    : iniName.IndexOf(row.Pattern, StringComparison.OrdinalIgnoreCase) >= 0;
                if (hit && SystemsCompatible(shipSystem, row.System))
                    return true;
            }

            return false;
        }

        private static bool SystemsCompatible(AirOpsRastSystemKind shipSystem, AirOpsRastSystemKind heloSystem)
        {
            if (shipSystem == heloSystem)
                return true;
            if (shipSystem == AirOpsRastSystemKind.Rast &&
                (heloSystem == AirOpsRastSystemKind.Beartrap || heloSystem == AirOpsRastSystemKind.Asist))
                return true;
            if (shipSystem == AirOpsRastSystemKind.Beartrap &&
                (heloSystem == AirOpsRastSystemKind.Rast || heloSystem == AirOpsRastSystemKind.Asist))
                return true;
            if (shipSystem == AirOpsRastSystemKind.Asist)
                return true;
            if (shipSystem == AirOpsRastSystemKind.HarpoonGrid)
                return true;
            return false;
        }
    }

    /// <summary>
    /// 3-tier sea-state evaluation, modder SS clamping, sustained list filtering
    /// (immune to transient rudder heel), fire/damage lockouts, and AI Amber doctrine.
    /// </summary>
    public static class AirOpsSeaStateAndRastMath
    {
        public const float FixedWingMaxListDeg = 5.0f;
        public const float HelicopterMaxListDeg = 8.0f;
        public const float LargeCarrierDisplacementTons = 35000f;
        public const float LargeHeloDeckDisplacementTons = 15000f;
        public const float TurnHeelRateThresholdDegPerSec = 0.75f;
        public const float StaticListConfirmSeconds = 4.0f;
        public const float UnconditionalListOverrideDeg = 11.0f;

        public static AirOpsSeaStateResult EvaluateSeaState(
            AirOpsDeckKind deckKind,
            float displacementTons,
            bool isHelicopter,
            int currentSeaState,
            int iniMaxLandingSs,
            int iniAssistMaxSs,
            AirOpsRastSystemKind effectiveRast,
            bool heloRastCompatible,
            CrewSkillTier crewTier)
        {
            if (deckKind == AirOpsDeckKind.LandAirbase)
                return new AirOpsSeaStateResult(AirOpsSeaStateTier.Green, 12, 12, 13, AirOpsRastSystemKind.None, 1f);

            int ss = Math.Clamp(currentSeaState, 0, 12);
            float disp = float.IsFinite(displacementTons) && displacementTons > 0f ? displacementTons : 0f;

            AirOpsRastSystemKind appliedRast = (isHelicopter && heloRastCompatible && effectiveRast != AirOpsRastSystemKind.None)
                ? effectiveRast
                : AirOpsRastSystemKind.None;

            int classGreenMax;
            int classAmberMax;

            if (isHelicopter)
            {
                if (appliedRast == AirOpsRastSystemKind.Rast ||
                    appliedRast == AirOpsRastSystemKind.Beartrap ||
                    appliedRast == AirOpsRastSystemKind.Asist)
                {
                    // RAST/Beartrap/ASIST tops out at SS 6 Green and goes straight to Red at SS 7.
                    classGreenMax = 6;
                    classAmberMax = 6;
                }
                else if (appliedRast == AirOpsRastSystemKind.HarpoonGrid)
                {
                    classGreenMax = 5;
                    classAmberMax = 6;
                }
                else if (disp >= LargeHeloDeckDisplacementTons)
                {
                    classGreenMax = 5;
                    classAmberMax = 6;
                }
                else
                {
                    classGreenMax = 4;
                    classAmberMax = 5;
                }
            }
            else if ((deckKind == AirOpsDeckKind.Catobar || deckKind == AirOpsDeckKind.Stobar) &&
                     disp >= LargeCarrierDisplacementTons)
            {
                classGreenMax = 6;
                classAmberMax = 7;
            }
            else
            {
                classGreenMax = 5;
                classAmberMax = 6;
            }

            int nominalGreen = classGreenMax;
            if (appliedRast != AirOpsRastSystemKind.None)
            {
                int clampedAssist = Math.Clamp(iniAssistMaxSs, 0, classGreenMax);
                if (clampedAssist < nominalGreen)
                    nominalGreen = clampedAssist;
            }
            else
            {
                int clampedIni = Math.Clamp(iniMaxLandingSs, 0, classGreenMax);
                if (clampedIni < nominalGreen)
                    nominalGreen = clampedIni;
            }

            bool isHeavyRast = appliedRast == AirOpsRastSystemKind.Rast ||
                               appliedRast == AirOpsRastSystemKind.Beartrap ||
                               appliedRast == AirOpsRastSystemKind.Asist;

            int amberMax;
            if (isHeavyRast)
                amberMax = nominalGreen; // no Amber band at SS 7 for RAST escorts
            else if (nominalGreen <= 2)
                amberMax = nominalGreen;
            else
                amberMax = Math.Min(classAmberMax, nominalGreen + 1);

            int hardRedMin = amberMax + 1;

            AirOpsSeaStateTier tier;
            float cadenceMult = 1.0f;
            if (ss <= nominalGreen)
            {
                tier = AirOpsSeaStateTier.Green;
            }
            else if (ss <= amberMax)
            {
                tier = AirOpsSeaStateTier.Amber;
                cadenceMult = CrewSkillMath.Lerp(crewTier, 2.3f, 1.7f);
            }
            else
            {
                tier = AirOpsSeaStateTier.Red;
            }

            return new AirOpsSeaStateResult(tier, nominalGreen, amberMax, hardRedMin, appliedRast, cadenceMult);
        }

        public static float UpdateSustainedListDeg(
            float rawRollDeg,
            float turnRateDegPerSec,
            bool hasAsymmetricFlooding,
            float dtSec,
            ref float smoothedListDeg,
            ref float excessDurationSec)
        {
            if (!float.IsFinite(rawRollDeg)) rawRollDeg = 0f;
            if (!float.IsFinite(turnRateDegPerSec)) turnRateDegPerSec = 0f;
            if (!float.IsFinite(smoothedListDeg)) smoothedListDeg = 0f;
            if (!float.IsFinite(excessDurationSec) || excessDurationSec < 0f) excessDurationSec = 0f;

            float dt = float.IsFinite(dtSec) ? Math.Clamp(dtSec, 0f, 1f) : 0f;
            float absTurn = MathF.Abs(turnRateDegPerSec);

            if (hasAsymmetricFlooding)
            {
                float alpha = dt > 0f ? Math.Clamp(dt / 0.5f, 0.1f, 1f) : 1f;
                smoothedListDeg += (rawRollDeg - smoothedListDeg) * alpha;
                if (MathF.Abs(smoothedListDeg) > FixedWingMaxListDeg)
                    excessDurationSec = StaticListConfirmSeconds;
                else
                    excessDurationSec = MathF.Max(0f, excessDurationSec - dt);
                return smoothedListDeg;
            }

            // Transient rudder heel during high-rate turn: heavily damp roll contribution so a healthy
            // carrier turning into the wind never locks out its own flight deck.
            float effectiveSample = absTurn > TurnHeelRateThresholdDegPerSec
                ? rawRollDeg * 0.25f
                : rawRollDeg;

            float tau = absTurn > TurnHeelRateThresholdDegPerSec ? 3.0f : 1.5f;
            float smoothAlpha = dt > 0f ? Math.Clamp(dt / tau, 0.02f, 1f) : 0.2f;
            smoothedListDeg += (effectiveSample - smoothedListDeg) * smoothAlpha;

            if (absTurn <= TurnHeelRateThresholdDegPerSec && MathF.Abs(rawRollDeg) > FixedWingMaxListDeg)
            {
                excessDurationSec += dt;
            }
            else
            {
                excessDurationSec = MathF.Max(0f, excessDurationSec - dt);
            }

            if (MathF.Abs(rawRollDeg) >= UnconditionalListOverrideDeg)
                return rawRollDeg;

            return excessDurationSec >= StaticListConfirmSeconds
                ? smoothedListDeg
                : Math.Clamp(smoothedListDeg, -FixedWingMaxListDeg + 0.5f, FixedWingMaxListDeg - 0.5f);
        }

        public static bool EvaluateDamageLockout(
            in AirOpsDeckDamageState damage,
            bool isHelicopter,
            out bool lockedByList,
            out bool lockedByFire)
        {
            float maxList = isHelicopter ? HelicopterMaxListDeg : FixedWingMaxListDeg;
            lockedByList = MathF.Abs(damage.SustainedListDeg) > maxList;
            lockedByFire = damage.MaxFireSeverity >= 2; // Moderate (2) or Severe (3); ignore SelfExtinguishing (1)
            return lockedByList || lockedByFire || damage.FlightDeckDamaged;
        }

        public static bool IsAiAmberEmergencyAuthorized(
            bool hasInboundWeapons,
            bool recentlyHit,
            float nearestHostileAirNm,
            float nearestHostileWarshipNm,
            bool hasMajorHvuTargetWithin300Nm)
        {
            if (hasInboundWeapons || recentlyHit || hasMajorHvuTargetWithin300Nm)
                return true;
            if (float.IsFinite(nearestHostileAirNm) && nearestHostileAirNm > 0f && nearestHostileAirNm <= 90f)
                return true;
            if (float.IsFinite(nearestHostileWarshipNm) && nearestHostileWarshipNm > 0f && nearestHostileWarshipNm <= 35f)
                return true;
            return false;
        }
    }
}
