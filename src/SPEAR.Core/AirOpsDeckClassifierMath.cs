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
    /// Classifies any vanilla or Workshop flight deck dynamically from native
    /// LaunchPoint/RecoveryPoint geometry without hardcoded ship names or INI edits.
    /// </summary>
    public static class AirOpsDeckClassifierMath
    {
        public const float MaxAngledDeckOffsetDeg = 15f;
        public const float SmallMixedDeckMaxDisplacementTons = 45000f;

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
    }
}
