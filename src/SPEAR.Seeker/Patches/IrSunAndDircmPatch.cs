#nullable disable
using DynamicIrMod;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;
using CoreIrCloudRelation = SPEAR.Core.IrCloudRelation;
using CoreIrSeekerProfile = SPEAR.Core.IrSeekerProfile;
using IrModCloudRelation = DynamicIrMod.Thermal.IrCloudRelation;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Handles active closed-loop laser DIRCM break-lock, legacy reticle IRCM jitter/break-lock,
    /// and Chase-the-Sun IR seeker spoofing (Gen 1–3 only; Gen 4/5 IIR are sun-immune).
    /// Also exposes TryGetActiveSunChaseDirection for direct C# calls from legacy EgIrSeekerBridge.
    /// </summary>
    internal static class IrSunAndDircmPatch
    {
        private static readonly AccessTools.FieldRef<WeaponBase, bool> IsLaunchedRef =
            AccessTools.FieldRefAccess<WeaponBase, bool>("_isLaunched");

        internal static bool TryGetActiveSunChaseDirection(Missile missile, out Vector3 dirToSun)
        {
            dirToSun = Vector3.up;
            if (!IsSunSpoofEligible(missile))
                return false;

            if (!SeekerStateManager.TryGetIrRecord(missile.UniqueID, out var rec) || !rec.IsChasingSun)
                return false;

            return TargetThermalEngine.TryGetSunDirection(missile.transform.position, out dirToSun, out _, out _);
        }

        internal static bool IsSunSpoofEligible(Missile missile)
        {
            if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableEnvironmentalEffects)
                return false;

            if (missile == null || missile.IsDestroyed || !IsLaunchedRef(missile))
                return false;

            if (missile._ap == null || missile._seeker == null || !missile._seeker.isActive())
                return false;

            if (SeekerStateManager.IsTorpedoDeliveryShot(missile))
                return false;

            if (!SeekerStateManager.IsLoblAirIrMissile(missile._ap))
                return false;

            CoreIrSeekerProfile prof = SeekerStateManager.ResolveIrProfile(missile._ap);
            if (prof.IsExcludedNonThermal)
                return false;

            if (!missile._isTargetAirborne && missile._ap._targetType != Ammunition.Target.AAW)
                return false;

            return GameTime.missionElapsedTime - missile._launchTime >= 0.35;
        }

        internal static bool UpdateSunSpoofState(Missile missile, SeekerStateManager.IrMissileRecord rec, float dt, out Vector3 dirToSun)
        {
            dirToSun = Vector3.up;
            if (missile == null || rec == null || rec.Profile.IsExcludedNonThermal)
                return false;

            Vector3 missilePos = missile.transform.position;
            bool sunAvailable = TargetThermalEngine.TryGetSunDirection(missilePos, out dirToSun, out float sunlight, out float sunVis);

            Vector3 boresight = missile.transform.forward;
            float effectiveGimbal = rec.Profile.EffectiveGimbalHalfDeg;
            float sunOffBoresightDeg = sunAvailable ? Vector3.Angle(boresight, dirToSun) : 180f;

            if (rec.IsChasingSun)
            {
                rec.LastSunOffLookDeg = sunOffBoresightDeg;
                if (sunAvailable && sunOffBoresightDeg <= effectiveGimbal + 10f)
                    return true;

                rec.IsChasingSun = false;
                rec.SunLockProgress = 0f;
                return false;
            }

            if (!sunAvailable || rec.Profile.SunCaptureConeDeg <= 0.01f)
            {
                rec.LastSunOffLookDeg = 180f;
                if (dt > 0f && rec.SunLockProgress > 0f)
                    rec.SunLockProgress = Mathf.Max(0f, rec.SunLockProgress - 2.0f * dt);
                return false;
            }

            ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
            bool hasActiveLock = SeekerKinematicsHelpers.IsIrTrackableTarget(target);

            Vector3 lookDir = boresight;
            float targetDistNM = 5.0f;
            bool targetInAb = false;

            if (hasActiveLock)
            {
                Vector3 toTarget = target.getUnityPosition() - missilePos;
                float distUnity = toTarget.magnitude;
                if (distUnity > 1e-3f)
                {
                    lookDir = toTarget / distUnity;
                    targetDistNM = distUnity * ThermalPhysicsMath.UnityToNM;
                }

                if (target is Aircraft ac)
                {
                    TargetThermalProfile tp = ThermalProfileCatalog.GetOrCreateUnitProfile(ac);
                    targetInAb = TargetThermalEngine.IsAircraftAfterburner(ac, in tp);
                }
                else if (target is Missile tm)
                {
                    targetInAb = tm.IsMotorBurning;
                }
            }

            float sunOffLookDeg = Vector3.Angle(lookDir, dirToSun);
            rec.LastSunOffLookDeg = sunOffLookDeg;
            float rate = IrSeekerPhysicsMath.ComputeSunSpoofBuildRate(
                rec.Profile.SunCaptureConeDeg,
                rec.Profile.SunDwellSeconds,
                rec.Profile.SunResistanceFactor,
                sunOffBoresightDeg,
                sunOffLookDeg,
                effectiveGimbal,
                sunlight,
                sunVis,
                hasActiveLock,
                targetInAb,
                targetDistNM);

            if (dt > 0f)
                rec.SunLockProgress = Mathf.Clamp01(rec.SunLockProgress + rate * dt);

            if (rec.SunLockProgress >= 1.0f)
            {
                rec.IsChasingSun = true;
                if (!rec.LoggedSunLock)
                {
                    rec.LoggedSunLock = true;
                    SeekerStateManager.SunSpoofEvents++;

                    string missileName = missile._ap._natoDisplayedName ?? missile._ap._ammunitionFileName ?? "IR Missile";
                    string launcherName = missile._launchPlatform != null
                        ? (missile._launchPlatform.Name != null ? missile._launchPlatform.Name.Value : missile._launchPlatform.name)
                        : "Unknown";
                    string targetName = target != null
                        ? (target.Name != null ? target.Name.Value : target.name)
                        : "air target";

                    SeekerStateManager.LastSunSpoofSummary = $"{missileName} ({launcherName}) -> SUN ({sunOffLookDeg:F1}°)";
                    try
                    {
                        DM.Log(
                            $"SUN LOCK: {missileName} of {launcherName} locked onto the SUN instead of {targetName} ({sunOffLookDeg:F1}° off solar disc)",
                            DM.EventLogFilters.Interception,
                            "yellow");
                    }
                    catch
                    {
                        // Ignore DM.Log issues during early/headless teardown.
                    }
                }
            }

            return rec.IsChasingSun;
        }

        internal static bool UpdateDircmState(
            Missile missile,
            ObjectBase target,
            SeekerStateManager.IrMissileRecord rec,
            double now,
            float dt,
            out Vector3 forcedDriftDir)
        {
            forcedDriftDir = Vector3.zero;
            if (missile == null || rec == null || rec.Profile.IsExcludedNonThermal || rec.Profile.IsAsuwOrLand)
                return false;

            if (rec.IsDircmBroken)
            {
                if (now < rec.DircmBreakEndTime)
                {
                    forcedDriftDir = rec.DircmDriftDir;
                    return true;
                }
                // If target is already past the seeker's 90° beam after break-lock expires, keep drifting out
                // so the missile cannot trigger a phantom post-DIRCM intercept roll behind itself.
                if (SeekerKinematicsHelpers.IsIrTrackableTarget(target)
                    && Vector3.Dot(target.transform.position - missile.transform.position, missile.transform.forward) <= 0f)
                {
                    rec.DircmBreakEndTime = now + 2.0;
                    forcedDriftDir = rec.DircmDriftDir;
                    return true;
                }
                rec.IsDircmBroken = false;
                rec.DircmProgress = 0f;
            }

            if (target == null || target.IsDestroyed || !(target is Aircraft || target is Helicopter))
            {
                rec.ActiveDircmSuite = string.Empty;
                rec.DircmSaturated = false;
                if (dt > 0f && rec.DircmProgress > 0f)
                    rec.DircmProgress = Mathf.Max(0f, rec.DircmProgress - 1.2f * dt);
                return false;
            }

            Vector3 tgtPos = target.transform.position;
            Vector3 mslPos = missile.transform.position;
            Vector3 toMissile = mslPos - tgtPos;
            float distMeters = toMissile.magnitude * ThermalPhysicsMath.UnityToMeters;
            float elevDeg = distMeters > 1f
                ? Mathf.Asin(Mathf.Clamp(toMissile.y / (distMeters * SpearUnits.UnityPerMeter), -1f, 1f)) * Mathf.Rad2Deg
                : 0f;

            CoreIrCloudRelation cloudRel = CoreIrCloudRelation.Clear;
            bool isRaining = false;
            bool isFog = false;
            if (Singleton<SeaPower.Environment>.Instance != null)
            {
                TargetThermalEngine.SampleIrSeekerWeather(
                    mslPos, tgtPos, out IrModCloudRelation rawRel, out isRaining, out _, out isFog);
                cloudRel = IrSeekerPropagationPatch.MapCloudRelation(rawRel);
            }

            float rate = IrDircmManager.EvaluateJamRate(
                target,
                missile,
                in rec.Profile,
                distMeters,
                elevDeg,
                cloudRel,
                isRaining,
                isFog,
                now,
                out string suiteName,
                out bool saturated);

            rec.ActiveDircmSuite = suiteName;
            rec.DircmSaturated = saturated;

            if (rate <= 0f)
            {
                if (dt > 0f && rec.DircmProgress > 0f)
                    rec.DircmProgress = Mathf.Max(0f, rec.DircmProgress - 0.8f * dt);
                return false;
            }

            if (dt > 0f)
                rec.DircmProgress = Mathf.Clamp01(rec.DircmProgress + rate * dt);

            if (rec.DircmProgress >= 1.0f)
            {
                rec.IsDircmBroken = true;
                float duration = rec.Profile.Generation >= SPEAR.Core.IrSeekerGeneration.DualBandIir ? 2.5f : 3.5f;
                rec.DircmBreakEndTime = now + duration;

                // Deterministic lateral/vertical drift away from the target based on missile UID parity.
                Vector3 fwd = missile.transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
                else right.Normalize();
                float side = (missile.UniqueID & 1) == 0 ? 1f : -1f;
                Vector3 drift = (fwd + right * (0.45f * side) + Vector3.up * 0.22f).normalized;
                rec.DircmDriftDir = drift;
                forcedDriftDir = drift;

                if (!rec.LoggedDircmBreak)
                {
                    rec.LoggedDircmBreak = true;
                    SeekerStateManager.DircmBreakEvents++;
                    missile._wasSpoofed = true;
                    missile._targetLost = true;
                    if (missile._targetLostTime <= 0.0)
                        missile._targetLostTime = now;
                    try
                    {
                        string tgtName = target.Name != null ? target.Name.Value : target.name;
                        DM.Log(
                            $"DIRCM: {suiteName} on {tgtName} broke lock on {missile.FullIDData()}",
                            DM.EventLogFilters.Interception,
                            "yellow");
                    }
                    catch
                    {
                        // Ignore DM.Log issues during early/headless teardown.
                    }
                }
                return true;
            }

            return false;
        }

        [HarmonyPatch(typeof(Missile), "CalculateInterceptAimPoint")]
        private static class MissileCalculateInterceptAimPointPatch
        {
            [HarmonyPriority(Priority.High)]
            private static bool Prefix(Missile __instance, ref (GeoPosition pos, float height) __result)
            {
                if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                    return true;

                if (__instance == null || __instance.IsDestroyed || !IsLaunchedRef(__instance))
                    return true;

                if (__instance._ap == null || __instance._seeker is not IRSeeker)
                    return true;

                if (SeekerStateManager.IsTorpedoDeliveryShot(__instance))
                {
                    SeekerStateManager.StandDownIrSeekerForTorpedoDelivery(__instance);
                    return true;
                }

                CoreIrSeekerProfile profile = SeekerStateManager.ResolveIrProfile(__instance._ap);
                if (profile.IsExcludedNonThermal)
                    return true;

                SeekerStateManager.IrMissileRecord rec = SeekerStateManager.GetOrCreateIrRecord(__instance, in profile);
                if (rec == null)
                    return true;

                double now = GameTime.missionElapsedTime;
                float dt = rec.LastUpdateTime > 0.0 ? Mathf.Clamp((float)(now - rec.LastUpdateTime), 0f, 0.5f) : 0f;
                rec.LastUpdateTime = now;

                // 1. Active DIRCM break-lock steer drift
                if (rec.IsDircmBroken && now < rec.DircmBreakEndTime && rec.DircmDriftDir.sqrMagnitude > 0.1f)
                {
                    Vector3 driftAim = __instance.transform.position + rec.DircmDriftDir * 1000f;
                    __instance._maintainingHeight = false;
                    __instance._pitchAngle = __instance.setCourseTowardsPosition(driftAim, maintainLocalX: false, toBearingState: false);
                    GeoPosition driftGeo = new GeoPosition(driftAim);
                    __instance.CommandPosition = driftGeo;
                    __result = (driftGeo, driftAim.y);
                    return false;
                }

                // 2. Active centroid pull steer bias (when flare/decoy is inside same IFOV, 0.20 <= w < 0.70)
                if (rec.CentroidActive && !rec.DecoyCaptured && SeekerKinematicsHelpers.IsIrTrackableTarget(__instance.CurrentTarget))
                {
                    Vector3 centroidAim = __instance.CurrentTarget.transform.position + rec.CentroidOffsetWorld;
                    GeoPosition centGeo = new GeoPosition(centroidAim);
                    __instance.CommandPosition = centGeo;
                    __result = (centGeo, centroidAim.y);
                    return false;
                }

                // 3. Chase the Sun override (Gen 1–3 only)
                if (IsSunSpoofEligible(__instance) && UpdateSunSpoofState(__instance, rec, dt, out Vector3 dirToSun))
                {
                    Vector3 sunAimPos = __instance.transform.position + dirToSun * 1000f;
                    __instance._maintainingHeight = false;
                    __instance._pitchAngle = __instance.setCourseTowardsPosition(sunAimPos, maintainLocalX: false, toBearingState: false);
                    GeoPosition sunGeo = new GeoPosition(sunAimPos);
                    __instance.CommandPosition = sunGeo;
                    __result = (sunGeo, sunAimPos.y);
                    return false;
                }

                return true;
            }
        }
    }
}
