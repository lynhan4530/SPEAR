using System;

namespace SPEAR.Core
{
    public enum SupportSelfDefenseMode
    {
        AutoSupport = 0,
        AlwaysOn = 1,
        Off = 2
    }

    public enum SupportSelfDefenseReason
    {
        None = 0,
        NotApplicable = 1,
        ObservedInboundWeapon = 2,
        RwrLaunchWarning = 3,
        RwrAirLock = 4,
        ClosingArmedFighter = 5,
        ReactiveSeadSelfLock = 6,
        ReactiveSeadPackageThreat = 7,
        BlockedNonThreatTarget = 8,
        BlockedOutOfEnvelope = 9,
        BlockedColdAspect = 10,
        BlockedInsideSamWez = 11
    }

    public enum IniWeaponStatusKind
    {
        Unspecified = 0,
        Hold = 1,
        Tight = 2,
        Free = 3
    }

    public readonly struct SupportSelfDefenseDecision
    {
        public readonly bool AllowEngage;
        public readonly bool PreferRetrogradeDrag;
        public readonly SupportSelfDefenseReason Reason;

        public SupportSelfDefenseDecision(
            bool allowEngage,
            bool preferRetrogradeDrag,
            SupportSelfDefenseReason reason)
        {
            AllowEngage = allowEngage;
            PreferRetrogradeDrag = preferRetrogradeDrag;
            Reason = reason;
        }
    }

    /// <summary>
    /// Pure, zero-GC rules-of-engagement math for support aircraft self-defense posture,
    /// anticipatory SROE (Hostile Act + Hostile Intent), dual-hatted standoff EW reactive SEAD,
    /// buddy-tanker fuel/drop-tank preservation, and AI mission-INI WeaponStatus preservation.
    /// </summary>
    public static class AiSupportSelfDefenseMath
    {
        public const float DefaultBvrMinBubbleNm = 18f;
        public const float DefaultBvrMaxBubbleNm = 35f;
        public const float DefaultWvrMinBubbleNm = 8f;
        public const float DefaultWvrMaxBubbleNm = 15f;
        public const float DefaultCloseRangeDangerNm = 12f;
        public const float DefaultMaxRwrShootbackNm = 60f;
        public const float DefaultHotAspectMaxDeg = 45f;
        public const float DefaultCloseAspectMaxDeg = 75f;
        public const float DefaultMinBvrClosingSpeedKt = 120f;
        public const float DefaultMinCloseClosingSpeedKt = -50f;
        public const float DefaultReactiveSeadStandoffMarginNm = 6f;
        public const float MinProtectedTankerFuelKg = 50f;
        public const float MaxDragAnchorBlendDeg = 35f;
        public const float DefaultDragLegNm = 18f;

        public const string OptionAutoSupport = "Auto (Support)";
        public const string OptionAlwaysOn = "Self-Defense Only";
        public const string OptionOff = "Standard";

        public static SupportSelfDefenseMode ParseSupportSelfDefenseMode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return SupportSelfDefenseMode.AutoSupport;

            string s = raw.Trim();
            if (string.Equals(s, OptionAlwaysOn, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "On", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "AlwaysOn", StringComparison.OrdinalIgnoreCase))
            {
                return SupportSelfDefenseMode.AlwaysOn;
            }

            if (string.Equals(s, OptionOff, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "Off", StringComparison.OrdinalIgnoreCase))
            {
                return SupportSelfDefenseMode.Off;
            }

            return SupportSelfDefenseMode.AutoSupport;
        }

        public static string FormatSupportSelfDefenseMode(SupportSelfDefenseMode mode)
        {
            switch (mode)
            {
                case SupportSelfDefenseMode.AlwaysOn:
                    return OptionAlwaysOn;
                case SupportSelfDefenseMode.Off:
                    return OptionOff;
                default:
                    return OptionAutoSupport;
            }
        }

        /// <summary>
        /// Identifies aircraft that default into Self-Defense Only posture under Auto (Support):
        /// dedicated/buddy tankers (even multirole fighters carrying refueling pods), standoff EW jammers,
        /// AEW aircraft, and dedicated unarmed/support MPA/Recon/Transport/SAR airframes not on an
        /// explicit strike task.
        /// </summary>
        public static bool IsDefaultSupportAircraft(
            bool canTanker,
            bool hasEwRole,
            bool hasAewRole,
            bool hasMpaRole,
            bool hasReconRole,
            bool hasTransportOrSarRole,
            bool hasOffensiveStrikeOrFighterRole,
            bool isOnExplicitStrikeTask)
        {
            if (canTanker || hasEwRole || hasAewRole)
                return true;

            if ((hasMpaRole || hasReconRole || hasTransportOrSarRole) &&
                !hasOffensiveStrikeOrFighterRole &&
                !isOnExplicitStrikeTask)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Resolves whether Self-Defense Only filtering applies to an aircraft.
        /// Explicit player manual target orders are never blocked.
        /// </summary>
        public static bool ResolveSelfDefenseActive(
            SupportSelfDefenseMode mode,
            bool isDefaultSupportAircraft,
            bool hasPlayerManualTargetOrder)
        {
            if (hasPlayerManualTargetOrder)
                return false;

            switch (mode)
            {
                case SupportSelfDefenseMode.AlwaysOn:
                    return true;
                case SupportSelfDefenseMode.Off:
                    return false;
                default:
                    return isDefaultSupportAircraft;
            }
        }

        /// <summary>
        /// Evaluates whether an air/weapon contact qualifies for self-defense engagement under
        /// real-world SROE (Hostile Act: observed inbound weapon or RWR launch warning;
        /// Hostile Intent: RWR air-intercept STT lock or armed fighter pressing hot inside a
        /// bounded self-defense bubble). Non-threat HVAA (AEW/tanker/transport/recon) and cold
        /// or distant fighters are strictly blocked.
        /// </summary>
        public static SupportSelfDefenseDecision EvaluateAirTargetEligibility(
            bool targetIsWeapon,
            bool isObservedInboundWeapon,
            bool hasRwrLaunchWarning,
            bool targetIsAirUnit,
            bool targetIsArmedFighterOrAttack,
            bool targetIsNonThreatSupport,
            bool targetHasRwrAirLockOnSelf,
            float rangeNm,
            float closingSpeedKt,
            float targetNoseOffAngleDeg,
            float ownMaxAamRangeNm)
        {
            if (!IsFinite(rangeNm) || rangeNm < 0f)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedOutOfEnvelope);

            if (targetIsWeapon)
            {
                return isObservedInboundWeapon
                    ? new SupportSelfDefenseDecision(true, true, SupportSelfDefenseReason.ObservedInboundWeapon)
                    : new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);
            }

            if (!targetIsAirUnit)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            if (targetIsNonThreatSupport && !targetHasRwrAirLockOnSelf)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            float safeMaxAamNm = IsFinite(ownMaxAamRangeNm) && ownMaxAamRangeNm > 0f ? ownMaxAamRangeNm : 0f;

            // Hostile Intent #1 / Hostile Act: active RWR STT air-intercept lock or launch from this threat
            // within bounded defensive shoot-back range (never a 120 nm cross-map chase).
            if (targetHasRwrAirLockOnSelf)
            {
                float maxShootbackNm = safeMaxAamNm > 0f
                    ? Clamp(safeMaxAamNm * 0.85f, DefaultWvrMaxBubbleNm, DefaultMaxRwrShootbackNm)
                    : DefaultWvrMaxBubbleNm;
                if (rangeNm <= maxShootbackNm)
                {
                    return new SupportSelfDefenseDecision(
                        true,
                        true,
                        hasRwrLaunchWarning
                            ? SupportSelfDefenseReason.RwrLaunchWarning
                            : SupportSelfDefenseReason.RwrAirLock);
                }

                return new SupportSelfDefenseDecision(false, true, SupportSelfDefenseReason.BlockedOutOfEnvelope);
            }

            if (!targetIsArmedFighterOrAttack)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            // Hostile Intent #2: armed fighter/interceptor actively pressing inside the self-defense bubble.
            float bubbleNm = safeMaxAamNm >= 20f
                ? Clamp(safeMaxAamNm * 0.55f, DefaultBvrMinBubbleNm, DefaultBvrMaxBubbleNm)
                : Clamp(safeMaxAamNm > 0f ? safeMaxAamNm : 12f, DefaultWvrMinBubbleNm, DefaultWvrMaxBubbleNm);

            if (rangeNm > bubbleNm)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedOutOfEnvelope);

            bool hasClosing = IsFinite(closingSpeedKt);
            bool hasAspect = IsFinite(targetNoseOffAngleDeg) && targetNoseOffAngleDeg >= 0f;

            if (rangeNm <= DefaultCloseRangeDangerNm)
            {
                bool threatClose = (hasClosing && closingSpeedKt >= DefaultMinCloseClosingSpeedKt) ||
                                   (hasAspect && targetNoseOffAngleDeg <= DefaultCloseAspectMaxDeg);
                return threatClose
                    ? new SupportSelfDefenseDecision(true, true, SupportSelfDefenseReason.ClosingArmedFighter)
                    : new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedColdAspect);
            }

            if (hasAspect && targetNoseOffAngleDeg <= DefaultHotAspectMaxDeg &&
                hasClosing && closingSpeedKt >= DefaultMinBvrClosingSpeedKt)
            {
                return new SupportSelfDefenseDecision(true, true, SupportSelfDefenseReason.ClosingArmedFighter);
            }

            return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedColdAspect);
        }

        /// <summary>
        /// Evaluates whether a dual-hatted standoff EW aircraft (e.g., EA-18G carrying AGM-88E/G)
        /// may fire a reactive/preemptive ARM from safe standoff orbit against an emitting SAM radar
        /// without diving inside the enemy SAM WEZ.
        /// </summary>
        public static SupportSelfDefenseDecision EvaluateReactiveSeadArmEligibility(
            bool isEwAircraft,
            bool hasArmAmmo,
            bool targetIsEmittingRadarThreat,
            bool targetLockingSelf,
            bool targetThreateningSupportedPackage,
            float rangeToTargetNm,
            float maxArmRangeNm,
            float estimatedTargetSamWezNm,
            float minStandoffMarginNm = DefaultReactiveSeadStandoffMarginNm)
        {
            if (!isEwAircraft || !hasArmAmmo || !targetIsEmittingRadarThreat)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            if (!targetLockingSelf && !targetThreateningSupportedPackage)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            if (!IsFinite(rangeToTargetNm) || rangeToTargetNm <= 0f ||
                !IsFinite(maxArmRangeNm) || maxArmRangeNm <= 0f)
            {
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedOutOfEnvelope);
            }

            if (rangeToTargetNm > maxArmRangeNm * 0.95f)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedOutOfEnvelope);

            float safeWezNm = IsFinite(estimatedTargetSamWezNm) && estimatedTargetSamWezNm > 0f
                ? estimatedTargetSamWezNm
                : 0f;
            float marginNm = IsFinite(minStandoffMarginNm)
                ? Clamp(minStandoffMarginNm, 2f, 20f)
                : DefaultReactiveSeadStandoffMarginNm;

            bool insideWez = safeWezNm > 0f && rangeToTargetNm < safeWezNm + marginNm;
            if (targetLockingSelf)
            {
                // Immediate self-defense ARM shot against a SAM radar actively locking this EW aircraft:
                // allowed as soon as within ARM envelope; drag away if already inside the SAM WEZ.
                return new SupportSelfDefenseDecision(
                    true,
                    insideWez,
                    SupportSelfDefenseReason.ReactiveSeadSelfLock);
            }

            if (insideWez)
                return new SupportSelfDefenseDecision(false, true, SupportSelfDefenseReason.BlockedInsideSamWez);

            return new SupportSelfDefenseDecision(
                true,
                false,
                SupportSelfDefenseReason.ReactiveSeadPackageThreat);
        }

        /// <summary>
        /// Protects buddy-tanker transferable external fuel tanks from premature combat jettison
        /// unless the aircraft is actively evading a live missile.
        /// </summary>
        public static bool ShouldBlockTankerCombatDropTanks(
            bool isBuddyTanker,
            float transferableFuelKg,
            bool isInActiveMissileEvasion)
        {
            if (!isBuddyTanker || isInActiveMissileEvasion)
                return false;

            return IsFinite(transferableFuelKg) && transferableFuelKg > MinProtectedTankerFuelKg;
        }

        /// <summary>
        /// Prevents Self-Defense Only support aircraft from burning afterburner (telegraph 4/5)
        /// during defensive A2A alignment/engagement unless actively evading an inbound missile.
        /// </summary>
        public static int ClampSupportPursuitTelegraph(
            bool selfDefenseActive,
            bool isInActiveMissileEvasion,
            int requestedTelegraph)
        {
            if (!selfDefenseActive || isInActiveMissileEvasion)
                return requestedTelegraph;

            return requestedTelegraph >= 4 ? 3 : requestedTelegraph;
        }

        /// <summary>
        /// Computes a retrograde drag heading directly away from the threat bearing, optionally
        /// blended up to 35 deg toward a friendly anchor (carrier/CAP) only if that anchor lies in
        /// the aft hemisphere relative to the threat.
        /// </summary>
        public static float ComputeRetrogradeDragHeadingDeg(
            float threatBearingDeg,
            float friendlyAnchorBearingDeg,
            bool hasFriendlyAnchor)
        {
            if (!IsFinite(threatBearingDeg))
                return hasFriendlyAnchor && IsFinite(friendlyAnchorBearingDeg)
                    ? NormalizeBearingDeg(friendlyAnchorBearingDeg)
                    : 0f;

            float awayDeg = NormalizeBearingDeg(threatBearingDeg + 180f);
            if (!hasFriendlyAnchor || !IsFinite(friendlyAnchorBearingDeg))
                return awayDeg;

            float delta = SignedAngleDeltaDeg(awayDeg, NormalizeBearingDeg(friendlyAnchorBearingDeg));
            if (MathF.Abs(delta) > 90f)
                return awayDeg;

            float blend = Clamp(delta, -MaxDragAnchorBlendDeg, MaxDragAnchorBlendDeg);
            return NormalizeBearingDeg(awayDeg + blend);
        }

        /// <summary>
        /// Resolves whether an AI unit's explicit mission-INI WeaponStatus should be preserved
        /// instead of vanilla SceneCreator's unconditional Free overwrite.
        /// Returns Unspecified when vanilla's result should remain untouched.
        /// </summary>
        public static IniWeaponStatusKind ResolveAiIniWeaponStatus(
            bool isPlayerTaskforce,
            bool hasOverrideWeaponStatus,
            bool hasDebugEnemyWeaponStatus,
            string? debugEnemyWeaponStatus,
            bool hasUnitWeaponStatus,
            string? unitWeaponStatus)
        {
            if (isPlayerTaskforce || hasOverrideWeaponStatus)
                return IniWeaponStatusKind.Unspecified;

            string? raw;
            if (hasDebugEnemyWeaponStatus)
                raw = debugEnemyWeaponStatus;
            else if (hasUnitWeaponStatus)
                raw = unitWeaponStatus;
            else
                return IniWeaponStatusKind.Unspecified;

            if (string.IsNullOrWhiteSpace(raw))
                return IniWeaponStatusKind.Tight;

            string trimmed = raw!.Trim();
            if (string.Equals(trimmed, "Hold", StringComparison.OrdinalIgnoreCase))
                return IniWeaponStatusKind.Hold;
            if (string.Equals(trimmed, "Free", StringComparison.OrdinalIgnoreCase))
                return IniWeaponStatusKind.Free;
            return IniWeaponStatusKind.Tight;
        }

        private static float NormalizeBearingDeg(float deg)
        {
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        private static float SignedAngleDeltaDeg(float fromDeg, float toDeg)
        {
            float diff = (toDeg - fromDeg + 540f) % 360f - 180f;
            return diff < -180f ? diff + 360f : diff;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
