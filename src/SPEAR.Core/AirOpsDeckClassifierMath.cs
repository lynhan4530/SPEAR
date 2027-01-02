using System;

namespace SPEAR.Core
{
    public readonly struct AirOpsLaunchPointMeta
    {
        public readonly bool HasCatapult;
        public readonly bool HasSkijump;
        public readonly bool AllowsFixedWing;
        public readonly bool AllowsVtol;
        public readonly bool AllowsHelicopter;
        public readonly float LocalPosX;
        public readonly float LocalPosZ;
        public readonly float RotationDeg;
        public readonly float CatapultLengthUnity;

        public AirOpsLaunchPointMeta(
            bool hasCatapult,
            bool hasSkijump,
            bool allowsFixedWing,
            bool allowsVtol,
            bool allowsHelicopter,
            float localPosX,
            float localPosZ,
            float rotationDeg,
            float catapultLengthUnity)
        {
            HasCatapult = hasCatapult;
            HasSkijump = hasSkijump;
            AllowsFixedWing = allowsFixedWing;
            AllowsVtol = allowsVtol;
            AllowsHelicopter = allowsHelicopter;
            LocalPosX = float.IsFinite(localPosX) ? localPosX : 0f;
            LocalPosZ = float.IsFinite(localPosZ) ? localPosZ : 0f;
            RotationDeg = float.IsFinite(rotationDeg) ? rotationDeg : 0f;
            CatapultLengthUnity = float.IsFinite(catapultLengthUnity) && catapultLengthUnity > 0f ? catapultLengthUnity : 0f;
        }
    }

    public readonly struct AirOpsRecoveryPointMeta
    {
        public readonly bool IsArrested;
        public readonly bool AllowsFixedWing;
        public readonly bool AllowsVtol;
        public readonly bool AllowsHelicopter;
        public readonly float LocalPosX;
        public readonly float LocalPosZ;
        public readonly float ExitPosX;
        public readonly float ExitPosZ;
        public readonly float RotationDeg;

        public AirOpsRecoveryPointMeta(
            bool isArrested,
            bool allowsFixedWing,
            bool allowsVtol,
            bool allowsHelicopter,
            float localPosX,
            float localPosZ,
            float exitPosX,
            float exitPosZ,
            float rotationDeg)
        {
            IsArrested = isArrested;
            AllowsFixedWing = allowsFixedWing;
            AllowsVtol = allowsVtol;
            AllowsHelicopter = allowsHelicopter;
            LocalPosX = float.IsFinite(localPosX) ? localPosX : 0f;
            LocalPosZ = float.IsFinite(localPosZ) ? localPosZ : 0f;
            ExitPosX = float.IsFinite(exitPosX) ? exitPosX : 0f;
            ExitPosZ = float.IsFinite(exitPosZ) ? exitPosZ : 0f;
            RotationDeg = float.IsFinite(rotationDeg) ? rotationDeg : 0f;
        }
    }

    public readonly struct AirOpsDeckProfile
    {
        public readonly AirOpsDeckKind DeckKind;
        public readonly float AngledDeckOffsetDeg;
        public readonly bool IsSmallMixedDeck;
        public readonly int CatapultCount;
        public readonly bool HasArrestedRecovery;
        public readonly float DisplacementTons;

        public AirOpsDeckProfile(
            AirOpsDeckKind deckKind,
            float angledDeckOffsetDeg,
            bool isSmallMixedDeck,
            int catapultCount,
            bool hasArrestedRecovery,
            float displacementTons)
        {
            DeckKind = deckKind;
            AngledDeckOffsetDeg = float.IsFinite(angledDeckOffsetDeg)
                ? Math.Clamp(angledDeckOffsetDeg, -15f, 15f)
                : 0f;
            IsSmallMixedDeck = isSmallMixedDeck;
            CatapultCount = catapultCount > 0 ? catapultCount : 0;
            HasArrestedRecovery = hasArrestedRecovery;
            DisplacementTons = float.IsFinite(displacementTons) && displacementTons > 0f ? displacementTons : 0f;
        }
    }

    /// <summary>
    /// Precomputed, zero-allocation geometric catapult/recovery conflict matrix and
    /// forward deck run lengths for a single flight deck.
    /// </summary>
    public sealed class AirOpsDeckConflictMatrix
    {
        public static readonly AirOpsDeckConflictMatrix Empty = new AirOpsDeckConflictMatrix(
            0,
            Array.Empty<bool>(),
            Array.Empty<bool>(),
            Array.Empty<float>(),
            hasAnySimultaneousRecoveryCatapult: false,
            hasAnyRollingVtolPoint: false,
            maxVtolAvailableRunFeet: 0f);

        private readonly int _count;
        private readonly bool[] _allowDuringRecovery;
        private readonly bool[] _conflicts;
        private readonly float[] _availableRunFeet;

        public int LaunchPointCount => _count;
        public bool HasAnySimultaneousRecoveryCatapult { get; }
        public bool HasAnyRollingVtolPoint { get; }
        public float MaxVtolAvailableRunFeet { get; }

        internal AirOpsDeckConflictMatrix(
            int count,
            bool[] allowDuringRecovery,
            bool[] conflicts,
            float[] availableRunFeet,
            bool hasAnySimultaneousRecoveryCatapult,
            bool hasAnyRollingVtolPoint,
            float maxVtolAvailableRunFeet)
        {
            _count = count;
            _allowDuringRecovery = allowDuringRecovery;
            _conflicts = conflicts;
            _availableRunFeet = availableRunFeet;
            HasAnySimultaneousRecoveryCatapult = hasAnySimultaneousRecoveryCatapult;
            HasAnyRollingVtolPoint = hasAnyRollingVtolPoint;
            MaxVtolAvailableRunFeet = float.IsFinite(maxVtolAvailableRunFeet) && maxVtolAvailableRunFeet > 0f
                ? maxVtolAvailableRunFeet
                : 0f;
        }

        public bool AllowLaunchDuringRecovery(int launchPointIndex)
        {
            if (launchPointIndex < 0 || launchPointIndex >= _count)
                return false;
            return _allowDuringRecovery[launchPointIndex];
        }

        public bool AreLaunchPointsConflicting(int indexA, int indexB)
        {
            if (indexA < 0 || indexA >= _count || indexB < 0 || indexB >= _count || indexA == indexB)
                return false;
            return _conflicts[indexA * _count + indexB];
        }

        public float GetAvailableRunFeet(int launchPointIndex)
        {
            if (launchPointIndex < 0 || launchPointIndex >= _count)
                return 0f;
            return _availableRunFeet[launchPointIndex];
        }
    }

    /// <summary>
    /// Classifies any vanilla or Workshop flight deck dynamically from native
    /// LaunchPoint/RecoveryPoint geometry without hardcoded ship names or INI edits.
    /// </summary>
    public static class AirOpsDeckClassifierMath
    {
        public const float MaxAngledDeckOffsetDeg = 15f;
        public const float SmallMixedDeckMaxDisplacementTons = 45000f;

        // Verified against Sea Power [stable] CatapultTakeoffPhysics / FixedWingTakeoffPhysics / RecoveryPoint:
        // 1 nmi = 1852 m = 27.559496 Unity units => 67.200066 m/unit.
        public const float MetersPerUnityUnit = 67.200066f;
        public const float FeetPerMeter = 3.2808399f;
        public const float FeetPerUnityUnit = MetersPerUnityUnit * FeetPerMeter;
        public const float DefaultCatapultLengthMeters = 100f;
        public const float AngledDeckFoulingClearanceMeters = 28.0f;
        public const float OnDeckWingtipClearanceMeters = 9.0f;
        public const float JetBlastConeLengthMeters = 100.0f;
        public const float JetBlastConeHalfWidthMeters = 12.0f;

        private const float DegToRad = MathF.PI / 180f;
        private const float CorridorAftMarginUnity = 0.30f;
        private const float CorridorMinForwardUnity = 2.80f;
        private const float CorridorExitExtraUnity = 0.60f;
        private const float CorridorClampMinUnity = 2.0f;
        private const float CorridorClampMaxUnity = 3.2f;

        public static AirOpsDeckProfile ClassifyDeck(
            bool isLandUnit,
            float displacementTons,
            ReadOnlySpan<AirOpsLaunchPointMeta> launchPoints,
            ReadOnlySpan<AirOpsRecoveryPointMeta> recoveryPoints)
        {
            float safeDisplacement = float.IsFinite(displacementTons) && displacementTons > 0f ? displacementTons : 0f;
            if (isLandUnit)
            {
                return new AirOpsDeckProfile(
                    AirOpsDeckKind.LandAirbase,
                    angledDeckOffsetDeg: 0f,
                    isSmallMixedDeck: false,
                    catapultCount: 0,
                    hasArrestedRecovery: false,
                    displacementTons: safeDisplacement);
            }

            int catapultCount = 0;
            bool hasSkijump = false;
            bool allowsFixedWingLaunch = false;
            bool allowsVtolLaunch = false;
            bool allowsHeloLaunch = false;

            for (int i = 0; i < launchPoints.Length; i++)
            {
                ref readonly AirOpsLaunchPointMeta lp = ref launchPoints[i];
                if (lp.HasCatapult)
                    catapultCount++;
                if (lp.HasSkijump)
                    hasSkijump = true;
                if (lp.AllowsFixedWing)
                    allowsFixedWingLaunch = true;
                if (lp.AllowsVtol)
                    allowsVtolLaunch = true;
                if (lp.AllowsHelicopter)
                    allowsHeloLaunch = true;
            }

            bool hasArrestedFwRecovery = false;
            bool hasAnyArrestedRecovery = false;
            bool allowsHeloRecovery = false;
            bool allowsVtolRecovery = false;
            float angledSum = 0f;
            int angledCount = 0;

            for (int i = 0; i < recoveryPoints.Length; i++)
            {
                ref readonly AirOpsRecoveryPointMeta rp = ref recoveryPoints[i];
                if (rp.IsArrested)
                {
                    hasAnyArrestedRecovery = true;
                    if (rp.AllowsFixedWing)
                    {
                        hasArrestedFwRecovery = true;
                        float wrapped = WrapAngle180(rp.RotationDeg);
                        angledSum += Math.Clamp(wrapped, -MaxAngledDeckOffsetDeg, MaxAngledDeckOffsetDeg);
                        angledCount++;
                    }
                }
                if (rp.AllowsHelicopter)
                    allowsHeloRecovery = true;
                if (rp.AllowsVtol)
                    allowsVtolRecovery = true;
            }

            AirOpsDeckKind kind;
            if (hasSkijump && hasArrestedFwRecovery)
            {
                // STOBAR carriers (e.g. Kuznetsov) may author CatapultParticles=None alongside a ski-jump profile.
                kind = AirOpsDeckKind.Stobar;
            }
            else if (catapultCount > 0 && hasArrestedFwRecovery)
            {
                // Require arrested recovery so LHA/STOVL decks authoring CatapultParticles=None stay Stovl.
                kind = AirOpsDeckKind.Catobar;
            }
            else if (allowsVtolLaunch || allowsFixedWingLaunch)
            {
                kind = AirOpsDeckKind.Stovl;
            }
            else if (allowsHeloLaunch || allowsHeloRecovery)
            {
                kind = AirOpsDeckKind.HeloOnly;
            }
            else if (allowsVtolRecovery)
            {
                kind = AirOpsDeckKind.Stovl;
            }
            else
            {
                kind = AirOpsDeckKind.Unknown;
            }

            float angledOffset = 0f;
            if ((kind == AirOpsDeckKind.Catobar || kind == AirOpsDeckKind.Stobar) && angledCount > 0)
                angledOffset = Math.Clamp(angledSum / angledCount, -MaxAngledDeckOffsetDeg, MaxAngledDeckOffsetDeg);

            bool hasHelos = allowsHeloLaunch || allowsHeloRecovery;
            bool isSmallMixedDeck =
                (kind == AirOpsDeckKind.Stovl || (kind == AirOpsDeckKind.HeloOnly && allowsVtolRecovery)) &&
                hasHelos &&
                safeDisplacement < SmallMixedDeckMaxDisplacementTons;

            return new AirOpsDeckProfile(
                kind,
                angledOffset,
                isSmallMixedDeck,
                catapultCount,
                hasAnyArrestedRecovery,
                safeDisplacement);
        }

        public static float WrapAngle180(float angleDeg)
        {
            if (!float.IsFinite(angleDeg))
                return 0f;
            float a = angleDeg % 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        public static AirOpsDeckConflictMatrix ComputeDeckConflictMatrix(
            in AirOpsDeckProfile profile,
            float bowExtentLocalZUnity,
            ReadOnlySpan<AirOpsLaunchPointMeta> launchPoints,
            ReadOnlySpan<AirOpsRecoveryPointMeta> recoveryPoints)
        {
            int n = launchPoints.Length;
            if (n == 0)
                return AirOpsDeckConflictMatrix.Empty;

            float safeBowZ = bowExtentLocalZUnity;
            if (!float.IsFinite(safeBowZ) || safeBowZ <= 0f)
            {
                float maxLpZ = float.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (launchPoints[i].LocalPosZ > maxLpZ)
                        maxLpZ = launchPoints[i].LocalPosZ;
                }
                safeBowZ = (float.IsFinite(maxLpZ) ? maxLpZ : 0f) + 0.5f;
            }

            bool[] allowDuringRecovery = new bool[n];
            bool[] conflicts = new bool[n * n];
            float[] availableRunFeet = new float[n];
            float[] dirX = new float[n];
            float[] dirZ = new float[n];
            float[] endX = new float[n];
            float[] endZ = new float[n];

            bool hasAnyRollingVtolPoint = false;
            float maxVtolRunFeet = 0f;

            for (int i = 0; i < n; i++)
            {
                ref readonly AirOpsLaunchPointMeta lp = ref launchPoints[i];
                float rad = lp.RotationDeg * DegToRad;
                float dx = MathF.Sin(rad);
                float dz = MathF.Cos(rad);
                dirX[i] = dx;
                dirZ[i] = dz;

                float catLenUnity = ResolveCatapultLengthUnity(lp.CatapultLengthUnity);
                endX[i] = lp.LocalPosX + dx * catLenUnity;
                endZ[i] = lp.LocalPosZ + dz * catLenUnity;

                float runFeet = 0f;
                if (dz > 0.1f && safeBowZ > lp.LocalPosZ)
                {
                    float runUnity = (safeBowZ - lp.LocalPosZ) / dz;
                    if (float.IsFinite(runUnity) && runUnity > 0f)
                        runFeet = runUnity * FeetPerUnityUnit;
                }
                availableRunFeet[i] = runFeet;

                if (lp.AllowsVtol)
                {
                    if (lp.AllowsFixedWing)
                        hasAnyRollingVtolPoint = true;
                    if (runFeet > maxVtolRunFeet)
                        maxVtolRunFeet = runFeet;
                }

                allowDuringRecovery[i] = true;
            }

            // Evaluate angled-deck recovery corridor fouling (omitted ExitPosition falls back to projected strip).
            bool hasArrestedFwRecovery = false;
            float foulingClearanceUnity = AngledDeckFoulingClearanceMeters / MetersPerUnityUnit;
            if (profile.DeckKind != AirOpsDeckKind.LandAirbase && profile.HasArrestedRecovery)
            {
                for (int r = 0; r < recoveryPoints.Length; r++)
                {
                    ref readonly AirOpsRecoveryPointMeta rp = ref recoveryPoints[r];
                    if (!rp.IsArrested || !rp.AllowsFixedWing)
                        continue;

                    hasArrestedFwRecovery = true;
                    float rRad = rp.RotationDeg * DegToRad;
                    float rx = MathF.Sin(rRad);
                    float rz = MathF.Cos(rRad);

                    float exitProj = 0f;
                    if (rp.ExitPosX != 0f || rp.ExitPosZ != 0f)
                        exitProj = (rp.ExitPosX - rp.LocalPosX) * rx + (rp.ExitPosZ - rp.LocalPosZ) * rz;

                    float corridorFwd = Math.Clamp(MathF.Max(CorridorMinForwardUnity, exitProj + CorridorExitExtraUnity), CorridorClampMinUnity, CorridorClampMaxUnity);
                    float recStartX = rp.LocalPosX - CorridorAftMarginUnity * rx;
                    float recStartZ = rp.LocalPosZ - CorridorAftMarginUnity * rz;
                    float recEndX = rp.LocalPosX + corridorFwd * rx;
                    float recEndZ = rp.LocalPosZ + corridorFwd * rz;

                    for (int i = 0; i < n; i++)
                    {
                        if (!allowDuringRecovery[i])
                            continue;
                        ref readonly AirOpsLaunchPointMeta lp = ref launchPoints[i];
                        float distUnity = SegmentDistance2D(
                            lp.LocalPosX, lp.LocalPosZ, endX[i], endZ[i],
                            recStartX, recStartZ, recEndX, recEndZ);
                        if (distUnity <= foulingClearanceUnity)
                            allowDuringRecovery[i] = false;
                    }
                }
            }

            bool hasAnySimultaneousRecoveryCatapult = false;
            if (hasArrestedFwRecovery)
            {
                for (int i = 0; i < n; i++)
                {
                    if (launchPoints[i].HasCatapult && allowDuringRecovery[i])
                    {
                        hasAnySimultaneousRecoveryCatapult = true;
                        break;
                    }
                }
            }

            bool checkSharedAngledFouling = hasArrestedFwRecovery && MathF.Abs(profile.AngledDeckOffsetDeg) >= 2f;
            float wingtipClearanceUnity = OnDeckWingtipClearanceMeters / MetersPerUnityUnit;
            float blastLenUnity = JetBlastConeLengthMeters / MetersPerUnityUnit;
            float blastHalfWidthUnity = JetBlastConeHalfWidthMeters / MetersPerUnityUnit;

            for (int i = 0; i < n; i++)
            {
                ref readonly AirOpsLaunchPointMeta lpA = ref launchPoints[i];
                for (int j = i + 1; j < n; j++)
                {
                    ref readonly AirOpsLaunchPointMeta lpB = ref launchPoints[j];
                    bool conflict = false;

                    // 1. Shared angled-deck fouling zone (reproduces 2-3, 2-4, 3-4 blocked; 1-2, 1-3, 1-4 safe on 4-cat CVNs).
                    if (checkSharedAngledFouling && !allowDuringRecovery[i] && !allowDuringRecovery[j])
                    {
                        conflict = true;
                    }

                    // 2. On-deck segment crossing or tight wingtip encroachment.
                    if (!conflict)
                    {
                        float segDist = SegmentDistance2D(
                            lpA.LocalPosX, lpA.LocalPosZ, endX[i], endZ[i],
                            lpB.LocalPosX, lpB.LocalPosZ, endX[j], endZ[j]);
                        if (segDist < wingtipClearanceUnity)
                            conflict = true;
                    }

                    // 3. Jet-blast cone behind either launch point.
                    if (!conflict)
                    {
                        if (IsInJetBlastCone(lpA.LocalPosX, lpA.LocalPosZ, dirX[i], dirZ[i], lpB.LocalPosX, lpB.LocalPosZ, blastLenUnity, blastHalfWidthUnity) ||
                            IsInJetBlastCone(lpB.LocalPosX, lpB.LocalPosZ, dirX[j], dirZ[j], lpA.LocalPosX, lpA.LocalPosZ, blastLenUnity, blastHalfWidthUnity))
                        {
                            conflict = true;
                        }
                    }

                    if (conflict)
                    {
                        conflicts[i * n + j] = true;
                        conflicts[j * n + i] = true;
                    }
                }
            }

            return new AirOpsDeckConflictMatrix(
                n,
                allowDuringRecovery,
                conflicts,
                availableRunFeet,
                hasAnySimultaneousRecoveryCatapult,
                hasAnyRollingVtolPoint,
                maxVtolRunFeet);
        }

        public static float GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier tier, float bowWodKt)
        {
            float wod = float.IsFinite(bowWodKt) ? Math.Clamp(bowWodKt, 0f, 60f) : 0f;
            switch (tier)
            {
                case AirOpsLoadoutWeightTier.Light:
                    return 0f;
                case AirOpsLoadoutWeightTier.Medium:
                {
                    float t = Math.Clamp((wod - 12f) / 8f, 0f, 1f);
                    return 350f - 100f * t;
                }
                default:
                {
                    float t = Math.Clamp((wod - 18f) / 10f, 0f, 1f);
                    return 450f - 100f * t;
                }
            }
        }

        public static bool ShouldBlockSmallDeckCrossDomainOps(
            in AirOpsDeckProfile profile,
            bool candidateIsHelicopter,
            bool fixedWingOpsActive,
            bool helicopterOpsActive)
        {
            if (!profile.IsSmallMixedDeck)
                return false;
            return candidateIsHelicopter ? fixedWingOpsActive : helicopterOpsActive;
        }

        private static float ResolveCatapultLengthUnity(float rawLength)
        {
            if (!float.IsFinite(rawLength) || rawLength <= 0f)
                return DefaultCatapultLengthMeters / MetersPerUnityUnit;
            // INI values are in meters (~75-120 m); legacy unit-test values <= 10 are already Unity units.
            return rawLength > 10f ? rawLength / MetersPerUnityUnit : rawLength;
        }

        private static bool IsInJetBlastCone(
            float srcX, float srcZ, float srcDirX, float srcDirZ,
            float testX, float testZ,
            float maxAftUnity, float maxLateralHalfWidthUnity)
        {
            float relX = testX - srcX;
            float relZ = testZ - srcZ;
            float along = relX * srcDirX + relZ * srcDirZ;
            if (along >= 0f || -along > maxAftUnity)
                return false;
            float lateral = MathF.Abs(-relX * srcDirZ + relZ * srcDirX);
            return lateral <= maxLateralHalfWidthUnity;
        }

        private static float SegmentDistance2D(
            float ax, float az, float bx, float bz,
            float cx, float cz, float dx, float dz)
        {
            if (SegmentsIntersect(ax, az, bx, bz, cx, cz, dx, dz))
                return 0f;

            float d1 = PointToSegmentDistance2D(ax, az, cx, cz, dx, dz);
            float d2 = PointToSegmentDistance2D(bx, bz, cx, cz, dx, dz);
            float d3 = PointToSegmentDistance2D(cx, cz, ax, az, bx, bz);
            float d4 = PointToSegmentDistance2D(dx, dz, ax, az, bx, bz);
            return MathF.Min(MathF.Min(d1, d2), MathF.Min(d3, d4));
        }

        private static bool SegmentsIntersect(
            float ax, float az, float bx, float bz,
            float cx, float cz, float dx, float dz)
        {
            float abx = bx - ax;
            float abz = bz - az;
            float cdx = dx - cx;
            float cdz = dz - cz;
            float denom = abx * cdz - abz * cdx;
            if (MathF.Abs(denom) < 1e-8f)
                return false;

            float acx = cx - ax;
            float acz = cz - az;
            float t = (acx * cdz - acz * cdx) / denom;
            float u = (acx * abz - acz * abx) / denom;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        private static float PointToSegmentDistance2D(float px, float pz, float ax, float az, float bx, float bz)
        {
            float abx = bx - ax;
            float abz = bz - az;
            float lenSq = abx * abx + abz * abz;
            if (lenSq < 1e-10f)
            {
                float ex = px - ax;
                float ez = pz - az;
                return MathF.Sqrt(ex * ex + ez * ez);
            }
            float t = Math.Clamp(((px - ax) * abx + (pz - az) * abz) / lenSq, 0f, 1f);
            float cx = ax + t * abx;
            float cz = az + t * abz;
            float dx = px - cx;
            float dz = pz - cz;
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }
}
