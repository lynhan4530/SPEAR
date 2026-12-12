#nullable disable
using System.Collections.Generic;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Implements true "Chase the Sun" IR seeker spoofing for early and mid-gen IR missiles:
    /// when an unobscured daytime sun enters the seeker FOV/gimbal within the seeker's solar
    /// capture cone for longer than its dwell threshold, the seeker locks onto the sun and
    /// pitches the missile toward -DynamicSky.GetMainLightDir().
    /// Gen 4/5 IIR seekers (AIM-9X, IRIS-T, PL-10, RIM-116, etc.) have SunCaptureConeDeg == 0
    /// and are 100% immune.
    /// </summary>
    internal static class SunSeekerSpoofPatch
    {
        private struct SunSpoofState
        {
            public float SunLockProgress;
            public bool IsChasingSun;
            public bool LoggedSunLock;
            public float LastSunOffLookDeg;
            public double LastUpdateTime;
        }

        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<WeaponBase, bool> IsLaunchedRef =
            AccessTools.FieldRefAccess<WeaponBase, bool>("_isLaunched");

        private static readonly Dictionary<int, SunSpoofState> _states =
            new Dictionary<int, SunSpoofState>(64);

        internal static int TotalSunSpoofs { get; private set; }
        internal static string LastSunSpoofSummary { get; private set; } = string.Empty;

        internal static void ClearAll()
        {
            _states.Clear();
        }

        internal static void RemoveMissile(int uniqueId)
        {
            _states.Remove(uniqueId);
        }

        internal static void ResetDiagnostics()
        {
            TotalSunSpoofs = 0;
            LastSunSpoofSummary = string.Empty;
        }

        internal static bool IsMissileChasingSun(int uniqueId)
        {
            return _states.TryGetValue(uniqueId, out SunSpoofState state) && state.IsChasingSun;
        }

        internal static bool TryGetMissileSunDebug(int uniqueId, out bool chasingSun, out float progress, out float offSunDeg)
        {
            if (_states.TryGetValue(uniqueId, out SunSpoofState state))
            {
                chasingSun = state.IsChasingSun;
                progress = state.SunLockProgress;
                offSunDeg = state.LastSunOffLookDeg;
                return true;
            }

            chasingSun = false;
            progress = 0f;
            offSunDeg = 180f;
            return false;
        }

        internal static bool TryGetActiveSunChaseDirection(Missile missile, out Vector3 dirToSun)
        {
            dirToSun = Vector3.up;
            if (!IsSunSpoofEligible(missile))
                return false;

            if (!_states.TryGetValue(missile.UniqueID, out SunSpoofState state) || !state.IsChasingSun)
                return false;

            return TargetThermalEngine.TryGetSunDirection(missile.transform.position, out dirToSun, out _, out _);
        }

        private static bool IsSunSpoofEligible(Missile missile)
        {
            if (!DynamicIrConfig.EnableDynamicIR
                || !DynamicIrConfig.EnableEnvironmentalEffects
                || !DynamicIrConfig.EnableSunSpoofing)
            {
                return false;
            }

            if (missile == null || missile.IsDestroyed || !IsLaunchedRef(missile))
                return false;

            if (missile._ap == null || missile._seeker == null || !missile._seeker.isActive())
                return false;

            if (!ThermalProfileCatalog.IsLoblAirIrMissile(missile._ap))
                return false;

            if (!missile._isTargetAirborne && missile._ap._targetType != Ammunition.Target.AAW)
                return false;

            return GameTime.missionElapsedTime - missile._launchTime >= 0.35;
        }

        private static bool UpdateSunSpoofState(Missile missile, out Vector3 dirToSun)
        {
            dirToSun = Vector3.up;
            int uid = missile.UniqueID;
            double now = GameTime.missionElapsedTime;

            _states.TryGetValue(uid, out SunSpoofState state);
            float dt = state.LastUpdateTime > 0.0 ? Mathf.Clamp((float)(now - state.LastUpdateTime), 0f, 0.5f) : 0f;
            state.LastUpdateTime = now;

            Vector3 missilePos = missile.transform.position;
            bool sunAvailable = TargetThermalEngine.TryGetSunDirection(missilePos, out dirToSun, out float sunlight, out float sunVis);

            Vector3 boresight = missile.transform.forward;
            float effectiveGimbal = missile._ap._seekerGimbalFOV > 1f ? missile._ap._seekerGimbalFOV * 0.5f : 28f;
            float sunOffBoresightDeg = sunAvailable ? Vector3.Angle(boresight, dirToSun) : 180f;

            if (state.IsChasingSun)
            {
                state.LastSunOffLookDeg = sunOffBoresightDeg;
                if (sunAvailable && sunOffBoresightDeg <= effectiveGimbal + 10f)
                {
                    _states[uid] = state;
                    return true;
                }

                state.IsChasingSun = false;
                state.SunLockProgress = 0f;
                _states[uid] = state;
                return false;
            }

            if (!sunAvailable)
            {
                state.LastSunOffLookDeg = 180f;
                if (dt > 0f && state.SunLockProgress > 0f)
                {
                    state.SunLockProgress = Mathf.Max(0f, state.SunLockProgress - 2.0f * dt);
                }
                _states[uid] = state;
                return false;
            }

            IrSeekerProfile seekerProfile = ThermalProfileCatalog.GetOrCreateSeekerProfile(missile._ap);
            if (seekerProfile.SunCaptureConeDeg <= 0.01f)
            {
                _states[uid] = state;
                return false;
            }

            ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
            bool hasActiveLock = target != null && !target.IsDestroyed;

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
            state.LastSunOffLookDeg = sunOffLookDeg;
            float rate = ThermalPhysicsMath.ComputeSunSpoofBuildRate(
                in seekerProfile,
                sunOffBoresightDeg,
                sunOffLookDeg,
                effectiveGimbal,
                sunlight,
                sunVis,
                hasActiveLock,
                targetInAb,
                targetDistNM);

            if (dt > 0f)
            {
                state.SunLockProgress = Mathf.Clamp01(state.SunLockProgress + rate * dt);
            }

            if (state.SunLockProgress >= 1.0f)
            {
                state.IsChasingSun = true;
                if (!state.LoggedSunLock)
                {
                    state.LoggedSunLock = true;
                    TotalSunSpoofs++;

                    string missileName = missile._ap._natoDisplayedName ?? missile._ap._ammunitionFileName ?? "IR Missile";
                    string launcherName = missile._launchPlatform != null
                        ? (missile._launchPlatform.Name != null ? missile._launchPlatform.Name.Value : missile._launchPlatform.name)
                        : "Unknown";
                    string targetName = target != null
                        ? (target.Name != null ? target.Name.Value : target.name)
                        : "air target";

                    LastSunSpoofSummary = $"{missileName} ({launcherName}) -> SUN ({sunOffLookDeg:F1}°)";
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

            _states[uid] = state;
            return state.IsChasingSun;
        }

        [HarmonyPatch(typeof(Missile), "CalculateInterceptAimPoint")]
        private static class MissileCalculateInterceptAimPointPatch
        {
            [HarmonyPriority(Priority.High)]
            private static bool Prefix(Missile __instance, ref (GeoPosition pos, float height) __result)
            {
                if (!IsSunSpoofEligible(__instance))
                    return true;

                if (!UpdateSunSpoofState(__instance, out Vector3 dirToSun))
                    return true;

                Vector3 sunAimPos = __instance.transform.position + dirToSun * 1000f;
                __instance._maintainingHeight = false;
                __instance._pitchAngle = __instance.setCourseTowardsPosition(sunAimPos, maintainLocalX: false, toBearingState: false);

                GeoPosition sunGeo = new GeoPosition(sunAimPos);
                __instance.CommandPosition = sunGeo;
                __result = (sunGeo, sunAimPos.y);
                return false;
            }
        }

        [HarmonyPatch(typeof(IRSeeker), "searchForTarget")]
        private static class VanillaIrSeekerSearchPatch
        {
            private static void Postfix(IRSeeker __instance)
            {
                if (ExtendedGuidanceDetector.IsLoaded || __instance == null)
                    return;

                Missile missile = AmmoObjectRef(__instance) as Missile;
                if (missile == null || !TryGetActiveSunChaseDirection(missile, out Vector3 dirToSun))
                    return;

                __instance._lockedOnTarget = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnCountermeasure = null;

                if (__instance.SeekerLookDirection != null)
                {
                    __instance.SeekerLookDirection.Value = Quaternion.FromToRotation(Vector3.forward, dirToSun).eulerAngles.y;
                }
            }
        }
    }
}
