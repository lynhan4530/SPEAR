#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Thermal
{
    /// <summary>
    /// Zero-allocation bridge from Sea Power runtime objects (Aircraft, Missile)
    /// to pure dual-band thermal physics equations with per-aircraft thermal inertia.
    /// </summary>
    internal static class TargetThermalEngine
    {
        internal struct AircraftThermalState
        {
            public float SmoothedDry;
            public float AbPlume;
            public float NozzleHeat;
            public double LastSimTime;
        }

        private static readonly Dictionary<int, AircraftThermalState> _aircraftStates =
            new Dictionary<int, AircraftThermalState>(128);

        private static readonly AccessTools.FieldRef<DynamicSky, UnityEngine.Light> SunLightRef =
            AccessTools.FieldRefAccess<DynamicSky, UnityEngine.Light>("_sunLight");

        private static readonly AccessTools.FieldRef<DynamicSky, UnityEngine.Light> MoonLightRef =
            AccessTools.FieldRefAccess<DynamicSky, UnityEngine.Light>("_moonLight");

        private static readonly AccessTools.FieldRef<DynamicSky, Transform> SunLightTransformRef =
            AccessTools.FieldRefAccess<DynamicSky, Transform>("_sunLightTransform");

        public static bool IsSkyReady(DynamicSky sky)
        {
            return sky != null
                && sky.isInitialized()
                && SunLightRef(sky) != null
                && MoonLightRef(sky) != null
                && SunLightTransformRef(sky) != null;
        }

        public static void ClearAll()
        {
            _aircraftStates.Clear();
        }

        public static void RemoveUnit(int uniqueId)
        {
            _aircraftStates.Remove(uniqueId);
        }

        public static AircraftThermalState GetOrUpdateAircraftThermalState(Aircraft aircraft, in TargetThermalProfile profile)
        {
            if (aircraft == null)
                return default;

            float instantPct = ResolveAircraftThrustPercent(aircraft, in profile);
            float targetDry = aircraft.engineOn ? Mathf.Clamp01(instantPct) : 0f;
            bool targetAb = IsAircraftAfterburner(aircraft, in profile);
            double now = GameTime.missionElapsedTime;
            int uid = aircraft.UniqueID;

            if (!_aircraftStates.TryGetValue(uid, out AircraftThermalState state))
            {
                state = new AircraftThermalState
                {
                    SmoothedDry = targetDry,
                    AbPlume = targetAb ? 1f : 0f,
                    NozzleHeat = targetAb ? 1f : 0f,
                    LastSimTime = now
                };
                _aircraftStates[uid] = state;
                return state;
            }

            double dt = now - state.LastSimTime;
            if (dt < 0.0 || dt > 30.0)
            {
                state.SmoothedDry = targetDry;
                state.AbPlume = targetAb ? 1f : 0f;
                state.NozzleHeat = targetAb ? 1f : 0f;
                state.LastSimTime = now;
                _aircraftStates[uid] = state;
                return state;
            }

            if (dt > 0.0001)
            {
                ThermalPhysicsMath.StepThermalInertia(
                    ref state.SmoothedDry,
                    ref state.AbPlume,
                    ref state.NozzleHeat,
                    targetDry,
                    targetAb,
                    (float)dt);
                state.LastSimTime = now;
                _aircraftStates[uid] = state;
            }

            return state;
        }

        public static ThermalBreakdown EvaluateTarget(ObjectBase target, Vector3 observerUnityPos)
        {
            if (target == null)
                return default;

            TargetThermalProfile profile = ThermalProfileCatalog.GetOrCreateUnitProfile(target);
            if (!profile.IsCovered)
                return default;

            Vector3 targetPos = target.getUnityPosition();
            Vector3 toObserver = observerUnityPos - targetPos;
            float distSq = toObserver.sqrMagnitude;
            Vector3 dirToObserver = distSq > 1e-6f ? (toObserver / Mathf.Sqrt(distSq)) : target.transform.forward;

            float cosAspect = Vector3.Dot(target.transform.forward, dirToObserver);
            float sinElevation = Vector3.Dot(target.transform.up, dirToObserver);

            if (target is Helicopter helo)
            {
                return ThermalPhysicsMath.EvaluateHelicopter(
                    in profile,
                    Mathf.Abs(helo._velocityInKnots),
                    helo._maxSpeedSeaLevel,
                    helo._isInFlight,
                    cosAspect,
                    sinElevation);
            }

            if (target is Vessel || target is Submarine)
            {
                if (target.isSubmerged())
                    return default;

                int telegraph = target is Vessel v ? v._telegraph : 2;
                float fireUnits = ComputeShipFireUnits(target, out _, out _, out _);
                return ThermalPhysicsMath.EvaluateVessel(
                    in profile,
                    target._velocityInKnots,
                    telegraph,
                    fireUnits,
                    cosAspect,
                    sinElevation);
            }

            float altMeters = Mathf.Max(0f, targetPos.y * ThermalPhysicsMath.UnityToMeters);
            float speedMps = ResolveSpeedMps(target);
            float speedOfSound = Mathf.Max(280f, Atmosphere.SpeedOfSound(Mathf.Min(altMeters, 32000f)));
            float mach = speedMps / speedOfSound;

            if (target is Aircraft aircraft)
            {
                AircraftThermalState state = GetOrUpdateAircraftThermalState(aircraft, in profile);
                float effectivePct = state.SmoothedDry + 0.50f * state.AbPlume;
                return ThermalPhysicsMath.EvaluateAircraft(
                    in profile,
                    mach,
                    altMeters,
                    effectivePct,
                    state.AbPlume > 0.10f,
                    aircraft.engineOn,
                    cosAspect,
                    sinElevation,
                    state.AbPlume,
                    state.NozzleHeat);
            }

            if (target is Missile missile)
            {
                bool burning = missile.IsMotorBurning;
                bool isRocketBooster = (missile._ap != null && missile._ap._maxVelocityInKnots >= 680f)
                                    || missile._flightStage == Missile.FlightStage.Launch;
                return ThermalPhysicsMath.EvaluateMissile(
                    in profile,
                    mach,
                    altMeters,
                    burning,
                    isRocketBooster,
                    cosAspect,
                    sinElevation);
            }

            return default;
        }

        public static float ResolveAircraftThrustPercent(Aircraft aircraft)
        {
            if (aircraft == null)
                return 0f;

            TargetThermalProfile profile = ThermalProfileCatalog.GetOrCreateUnitProfile(aircraft);
            return ResolveAircraftThrustPercent(aircraft, in profile);
        }

        private static float ResolveAircraftLiveThrustLoad(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.Motioncontroller == null)
                return 0f;

            float rawPercent = aircraft.Motioncontroller.ThrustPercent;
            if (float.IsNaN(rawPercent) || float.IsInfinity(rawPercent) || rawPercent <= 0f)
                return 0f;

            float altM = Mathf.Min(Mathf.Max(0f, aircraft.getUnityPosition().y * ThermalPhysicsMath.UnityToMeters), 30000f);
            float lapse;
            if (aircraft.Ap != null)
            {
                float rawLapse = aircraft.Ap.ThrustLapse(altM);
                lapse = (float.IsNaN(rawLapse) || float.IsInfinity(rawLapse))
                    ? 1.0f
                    : Mathf.Clamp(rawLapse, 0.12f, 1.0f);
            }
            else
            {
                float slDensity = Atmosphere.Density(0f);
                float densityRatio = slDensity > 0f ? Atmosphere.Density(altM) / slDensity : 1.0f;
                lapse = ThermalPhysicsMath.ComputeThrustLapse(densityRatio, isTurboprop: false);
            }

            return rawPercent / lapse;
        }

        public static float ResolveAircraftThrustPercent(Aircraft aircraft, in TargetThermalProfile profile)
        {
            if (aircraft == null || !aircraft.engineOn)
                return 0f;

            float telegraphLoad = aircraft._telegraph switch
            {
                0 => 0.40f,
                1 => 0.62f,
                2 => 0.82f,
                3 => 1.00f,
                _ => profile.HasAfterburner ? 1.50f : 1.00f
            };

            float maxLoad = profile.HasAfterburner ? 1.50f : 1.00f;
            float liveLoad = ResolveAircraftLiveThrustLoad(aircraft);

            float effective = Mathf.Max(telegraphLoad, Mathf.Min(liveLoad, maxLoad));
            if (aircraft._telegraph < 4 && aircraft.Motioncontroller != null && aircraft.Motioncontroller.SpeedbrakeFraction > 0.3f)
            {
                effective *= 0.75f;
            }

            return effective;
        }

        public static bool IsAircraftAfterburner(Aircraft aircraft, in TargetThermalProfile profile)
        {
            if (aircraft == null || !aircraft.engineOn || !profile.HasAfterburner)
                return false;

            if (aircraft._telegraph >= 4)
                return true;

            // Default FixedWingFlightPhysics.AfterburnerEnabled is always true and ThrustPercent includes
            // ThrustLapse(alt), so compare altitude-corrected sea-level-equivalent load against 1.02x dry.
            return ResolveAircraftLiveThrustLoad(aircraft) > 1.02f;
        }

        public static float ComputeShipFireUnits(ObjectBase ship, out int minorCount, out int moderateCount, out int severeCount)
        {
            minorCount = 0;
            moderateCount = 0;
            severeCount = 0;

            if (ship == null || ship.Compartments == null || ship.Compartments._currentFires == null)
                return 0f;

            DamageValues.FireType[] fires = ship.Compartments._currentFires;
            float units = 0f;
            for (int i = 0; i < fires.Length; i++)
            {
                switch (fires[i])
                {
                    case DamageValues.FireType.SelfExtinguishing:
                        minorCount++;
                        units += 0.25f;
                        break;
                    case DamageValues.FireType.Moderate:
                        moderateCount++;
                        units += 0.85f;
                        break;
                    case DamageValues.FireType.Severe:
                        severeCount++;
                        units += 1.85f;
                        break;
                }
            }

            return units;
        }

        public static float ResolveSpeedMps(ObjectBase obj)
        {
            float mps = obj.UnityVelocityVector.magnitude * ThermalPhysicsMath.UnityToMeters;
            if (mps > 0.5f)
                return mps;

            return Mathf.Abs(obj._velocityInKnots) * ThermalPhysicsMath.KnotsToMps;
        }

        private static float ResolveCloudSunVisibility(Vector3 observerPos)
        {
            float vis = 1.0f;
            float cloudBase = 15.874985f;
            SeaPower.Environment env = Singleton<SeaPower.Environment>.Instance;
            if (env != null && !string.IsNullOrEmpty(env.CloudsCoverage))
            {
                if (env.CloudsCoverage.IndexOf("overcast", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CloudParameters cp = Singleton<CloudsManager>.Instance != null
                        ? Singleton<CloudsManager>.Instance.getCloudParameters()
                        : null;
                    float cloudTop = (cp != null && cp._cloudLayerBlendEndHeight > 1f)
                        ? cp._cloudLayerBlendEndHeight
                        : 65.76779f;
                    if (cp != null && cp._cloudLayerBlendStartHeight > 0.5f)
                        cloudBase = cp._cloudLayerBlendStartHeight;
                    vis = observerPos.y >= cloudTop ? 1.0f : 0.0f;
                }
                else if (env.CloudsCoverage.IndexOf("broken", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    vis = observerPos.y >= 65.76779f ? 1.0f : 0.0f;
                }
                else if (env.CloudsCoverage.IndexOf("scattered", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    vis = observerPos.y >= 43.089245f ? 1.0f : 0.75f;
                }
            }

            if (env != null && observerPos.y < cloudBase && (env.IsFog || env.IsRaining || env.IsSnowing))
            {
                vis *= 0.25f;
            }

            return vis;
        }

        public static bool TryGetSunDirection(
            Vector3 observerPos,
            out Vector3 dirToSun,
            out float sunlight,
            out float sunVisibility)
        {
            dirToSun = Vector3.up;
            sunlight = 0f;
            sunVisibility = 0f;

            DynamicSky sky = Singleton<DynamicSky>.Instance;
            if (!IsSkyReady(sky) || !sky.IsDayTime())
                return false;

            sunlight = Mathf.Clamp01(sky.getSunlightIntensity());
            if (sunlight <= 0.15f)
                return false;

            Vector3 raw = -sky.GetMainLightDir();
            if (raw.sqrMagnitude < 1e-4f)
                return false;

            dirToSun = raw.normalized;
            if (dirToSun.y <= 0.02f)
                return false;

            sunVisibility = ResolveCloudSunVisibility(observerPos);
            return sunVisibility > 0.05f;
        }

        public static bool TryGetSunAngles(
            Vector3 observerPos,
            out float azimuthDeg,
            out float elevationDeg,
            out float sunlight,
            out float sunVisibility)
        {
            azimuthDeg = 0f;
            elevationDeg = 0f;
            sunlight = 0f;
            sunVisibility = 0f;

            DynamicSky sky = Singleton<DynamicSky>.Instance;
            if (!IsSkyReady(sky) || !sky.IsDayTime())
                return false;

            sunlight = Mathf.Clamp01(sky.getSunlightIntensity());
            Vector3 raw = -sky.GetMainLightDir();
            if (raw.sqrMagnitude < 1e-4f)
                return false;

            Vector3 dir = raw.normalized;
            elevationDeg = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            azimuthDeg = (Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg + 360f) % 360f;
            sunVisibility = ResolveCloudSunVisibility(observerPos);
            return true;
        }

        public static void SampleIrEnvironment(
            Vector3 observerPos,
            Vector3 targetPos,
            out float sunlight,
            out float cosSunAngle,
            out bool sunObscured)
        {
            sunlight = 0.85f;
            cosSunAngle = -1f;
            sunObscured = ResolveCloudSunVisibility(observerPos) <= 0.15f;

            DynamicSky sky = Singleton<DynamicSky>.Instance;
            if (IsSkyReady(sky))
            {
                sunlight = Mathf.Clamp01(sky.getSunlightIntensity());
                if (sky.IsDayTime() && sunlight > 0.10f)
                {
                    Vector3 dirToSun = -sky.GetMainLightDir();
                    Vector3 los = targetPos - observerPos;
                    if (los.sqrMagnitude > 1e-4f && dirToSun.sqrMagnitude > 1e-4f)
                    {
                        cosSunAngle = Vector3.Dot(los.normalized, dirToSun.normalized);
                    }
                }
            }
        }

        public static void SampleIrSeekerWeather(
            Vector3 observerPos,
            Vector3 targetPos,
            out IrCloudRelation cloudRelation,
            out bool isRaining,
            out bool isSnowing,
            out bool isFog)
        {
            cloudRelation = IrCloudRelation.Clear;
            isRaining = false;
            isSnowing = false;
            isFog = false;

            SeaPower.Environment env = Singleton<SeaPower.Environment>.Instance;
            if (env == null)
                return;

            float cloudBase = 15.874985f;
            float cloudTop = 17.235699f;
            string coverage = env.CloudsCoverage;

            if (!string.IsNullOrEmpty(coverage) && !string.Equals(coverage, "clear", StringComparison.OrdinalIgnoreCase))
            {
                if (coverage.IndexOf("overcast", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CloudParameters cp = Singleton<CloudsManager>.Instance != null
                        ? Singleton<CloudsManager>.Instance.getCloudParameters()
                        : null;
                    if (cp != null && cp._cloudLayerBlendStartHeight > 0.5f)
                        cloudBase = cp._cloudLayerBlendStartHeight;
                    cloudTop = (cp != null && cp._cloudLayerBlendEndHeight > 1f)
                        ? cp._cloudLayerBlendEndHeight
                        : 65.76779f;

                    bool across = (observerPos.y >= cloudTop && targetPos.y <= cloudBase)
                               || (observerPos.y <= cloudBase && targetPos.y >= cloudTop);
                    bool inside = (observerPos.y > cloudBase && observerPos.y < cloudTop)
                               || (targetPos.y > cloudBase && targetPos.y < cloudTop);

                    if (across)
                        cloudRelation = IrCloudRelation.OvercastAcross;
                    else if (inside)
                        cloudRelation = IrCloudRelation.OvercastInside;
                }
                else if (coverage.IndexOf("broken", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cloudTop = 65.76779f;
                    bool across = (observerPos.y >= cloudTop && targetPos.y <= cloudBase)
                               || (observerPos.y <= cloudBase && targetPos.y >= cloudTop);
                    bool inside = (observerPos.y > cloudBase && observerPos.y < cloudTop)
                               || (targetPos.y > cloudBase && targetPos.y < cloudTop);

                    if (across)
                        cloudRelation = IrCloudRelation.BrokenAcross;
                    else if (inside)
                        cloudRelation = IrCloudRelation.BrokenInside;
                }
                else if (coverage.IndexOf("scattered", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cloudTop = 43.089245f;
                    bool across = (observerPos.y >= cloudTop && targetPos.y <= cloudBase)
                               || (observerPos.y <= cloudBase && targetPos.y >= cloudTop);
                    bool inside = (observerPos.y > cloudBase && observerPos.y < cloudTop)
                               || (targetPos.y > cloudBase && targetPos.y < cloudTop);

                    if (across || inside)
                        cloudRelation = IrCloudRelation.Scattered;
                }
            }

            if (observerPos.y < cloudBase || targetPos.y < cloudBase)
            {
                isRaining = env.IsRaining;
                isSnowing = env.IsSnowing;
                isFog = env.IsFog;
            }
        }
    }
}
