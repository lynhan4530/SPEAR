#nullable disable
using System.Collections.Generic;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using Unity.Entities;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Adds non-overlapping optical contrast physics (sky/sea/land background contrast,
    /// dusk & flat-overcast luminance washout, sun glare blooming, sea-spray haze),
    /// explicit overcast deck blocking, and honest monocular datalink track errors
    /// (replacing vanilla TVSeeker's zero-error sharedSensorLink truth leak).
    /// Vanilla SensorUtils.CalculateVisualRange already applies clouds/rain/snow/fog/sunlight/NVL,
    /// so we never double-penalize those multipliers here.
    /// </summary>
    [HarmonyPatch(typeof(TVSeeker), nameof(TVSeeker.isInRange), new[] { typeof(ObjectBase) })]
    internal static class TvSeekerIsInRangePatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<SeekerBase, AmmunitionParameters> ApRef =
            AccessTools.FieldRefAccess<SeekerBase, AmmunitionParameters>("_ap");
        private static readonly AccessTools.FieldRef<TVSeeker, List<ObjectBase>> IdentifiedObjectsRef =
            AccessTools.FieldRefAccess<TVSeeker, List<ObjectBase>>("_identifiedObjects");

        [HarmonyPrefix]
        private static bool Prefix(TVSeeker __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || targetObject == null ||
                AmmoObjectRef == null || ApRef == null || IdentifiedObjectsRef == null)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            AmmunitionParameters ap = ApRef(__instance);
            if (ammoObj == null || ap == null)
                return true;

            Vector3 seekerPos = ammoObj.getUnityPosition();
            Vector3 targetPos = targetObject.getUnityPosition();
            Vector3 toTarget = targetPos - seekerPos;
            float distU = toTarget.magnitude;
            float slantM = distU * SpearUnits.MetersPerUnity;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveTvProfile(ap, ammoObj);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            TvBackgroundKind bg = TvSeekerHelpers.ResolveBackground(seekerPos, targetObject, targetPos);

            float cosSunAngle = -1f;
            float cosSeaGlintAngle = -1f;
            bool sunObscured = true;
            if (distU > 1e-3f && TargetThermalEngine.TryGetSunDirection(seekerPos, out Vector3 dirToSun, out _, out float sunVis))
            {
                Vector3 dirToTarget = toTarget / distU;
                cosSunAngle = Vector3.Dot(dirToTarget, dirToSun);
                // Mirror-reflected sun direction across the horizontal sea surface (normal = +Y).
                Vector3 reflectedSun = new Vector3(dirToSun.x, -dirToSun.y, dirToSun.z);
                cosSeaGlintAngle = Vector3.Dot(dirToTarget, reflectedSun);
                sunObscured = sunVis <= 0.15f;
            }

            float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);
            float targetAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);

            TvEoContrastEvalResult contrast = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(
                in profile, seekerAltM, targetAltM, bg, cosSunAngle, sunObscured, in env, cosSeaGlintAngle);

            float baseVisualU = SensorUtils.CalculateVisualRange(ammoObj, targetObject, ap._nightVisionLevel) * ap._zoom;
            float effVisualU = contrast.CloudBlocked ? 0f : baseVisualU * contrast.ContrastMultiplier;

            float visualHorizonU = RadarCalculator.getRadarHorizon(
                ammoObj.transform.position.y, targetObject.VisibleAltitude, visual: true,
                Utils.TerrainAltForHorizon(ammoObj, targetObject));

            bool inRange = !contrast.CloudBlocked && distU <= effVisualU * 1.5f && distU <= visualHorizonU;
            if (inRange && distU < effVisualU * 0.8f)
                IdentifiedObjectsRef(__instance)?.Add(targetObject);

            OpticalStatusFlags flags = contrast.Flags;
            if (!inRange && !contrast.CloudBlocked && (flags & (OpticalStatusFlags.LowContrast | OpticalStatusFlags.SunGlare)) != 0)
            {
                // Keep the specific contrast/glare reason visible on telemetry.
            }

            TvSeekerHelpers.RecordTvTelemetry(
                ammoObj,
                targetObject.DisplayNameShort,
                OpticalSeekerProfile.ToShortBadge(in profile),
                slantM * (1f / SpearUnits.MetersPerNmi),
                contrast.ContrastMultiplier,
                flags,
                !inRange,
                cosSunAngle,
                cosSeaGlintAngle,
                env.SunlightIntensity,
                !sunObscured);

            if (!inRange)
                TvSeekerHelpers.RecordFailure(ammoObj.UniqueID, targetObject.UniqueID, flags);
            else
                TvSeekerHelpers.ClearFailure(ammoObj.UniqueID, targetObject.UniqueID);

            __result = inRange;
            return false;
        }
    }

    [HarmonyPatch(typeof(TVSeeker), "searchForTarget")]
    internal static class TvSeekerSearchForTargetPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<SeekerBase, AmmunitionParameters> ApRef =
            AccessTools.FieldRefAccess<SeekerBase, AmmunitionParameters>("_ap");
        private static readonly AccessTools.FieldRef<SeekerBase, double> TargetLastSeenTimeRef =
            AccessTools.FieldRefAccess<SeekerBase, double>("_targetLastSeenTime");
        private static readonly AccessTools.FieldRef<TVSeeker, List<ObjectBase>> IdentifiedObjectsRef =
            AccessTools.FieldRefAccess<TVSeeker, List<ObjectBase>>("_identifiedObjects");
        private static readonly AccessTools.FieldRef<TVSeeker, UniRx.Subject<Entity>> SubscribersRef =
            AccessTools.FieldRefAccess<TVSeeker, UniRx.Subject<Entity>>("_subscribersImpl");

        [HarmonyPrefix]
        private static bool Prefix(TVSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null ||
                AmmoObjectRef == null || ApRef == null || TargetLastSeenTimeRef == null ||
                IdentifiedObjectsRef == null || SubscribersRef == null)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            AmmunitionParameters ap = ApRef(__instance);
            if (ammoObj == null || ap == null)
                return true;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveTvProfile(ap, ammoObj);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            List<ObjectBase> identified = IdentifiedObjectsRef(__instance);
            UniRx.Subject<Entity> subscribers = SubscribersRef(__instance);

            __instance._contactsInRange.Clear();
            Vector3 unityPosition = ammoObj.getUnityPosition();
            SensorEcho prevBest = __instance._strongestSensorEcho;
            ObjectBase prevLocked = __instance._lockedOnTarget;
            __instance._lockedOnTarget = null;

            var optRec = SeekerStateManager.GetOrCreateOpticalRecord(ammoObj, in profile);
            bool gimbalLimited = false;
            Vector3 lookDir = optRec != null
                ? OpticalGimbalHelper.StepLookDir(
                    optRec, ammoObj, in profile, unityPosition,
                    prevLocked ?? prevBest?._objectBase, out gimbalLimited, out _)
                : ammoObj.transform.forward;

            bool hasSun = TargetThermalEngine.TryGetSunDirection(unityPosition, out Vector3 dirToSun, out _, out float sunVis);
            bool sunObscured = !hasSun || sunVis <= 0.15f;
            float seekerAltM = Mathf.Max(0f, unityPosition.y * SpearUnits.MetersPerUnity);

            for (int i = 0; i < __instance._potentialContacts.Count; i++)
            {
                ObjectBase candidate = __instance._potentialContacts[i];
                if (candidate != null && __instance.isInSensorFOV(unityPosition, lookDir, candidate))
                    __instance._contactsInRange.Add(candidate);
            }

            float bestScore = 0f;
            __instance._strongestSensorEcho = null;
            OpticalStatusFlags worstFlags = OpticalStatusFlags.None;
            float bestContrast = 1f;
            string bestTargetName = string.Empty;
            float bestRangeNm = 0f;
            float bestCosSun = -1f;
            float bestCosGlint = -1f;

            for (int i = 0; i < __instance._contactsInRange.Count; i++)
            {
                ObjectBase item = __instance._contactsInRange[i];
                if (item == null)
                    continue;
                Vector3 tgtPos = item.getUnityPosition();
                Vector3 toTarget = tgtPos - unityPosition;
                float distU = toTarget.magnitude;
                float slantM = distU * SpearUnits.MetersPerUnity;
                float targetAltM = Mathf.Max(0f, tgtPos.y * SpearUnits.MetersPerUnity);
                TvBackgroundKind bg = TvSeekerHelpers.ResolveBackground(unityPosition, item, tgtPos);

                float cosSunAngle = -1f;
                float cosSeaGlintAngle = -1f;
                if (hasSun && distU > 1e-3f)
                {
                    Vector3 dirToTarget = toTarget / distU;
                    cosSunAngle = Vector3.Dot(dirToTarget, dirToSun);
                    Vector3 reflectedSun = new Vector3(dirToSun.x, -dirToSun.y, dirToSun.z);
                    cosSeaGlintAngle = Vector3.Dot(dirToTarget, reflectedSun);
                }
                TvEoContrastEvalResult contrast = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(
                    in profile, seekerAltM, targetAltM, bg, cosSunAngle, sunObscured, in env, cosSeaGlintAngle);

                worstFlags |= contrast.Flags;
                if (contrast.CloudBlocked)
                {
                    TvSeekerHelpers.RecordFailure(ammoObj.UniqueID, item.UniqueID, contrast.Flags);
                    continue;
                }
                TvSeekerHelpers.ClearFailure(ammoObj.UniqueID, item.UniqueID);

                float minReflection = item._sensorData != null ? item._sensorData._visibilityFromFront : 0.5f;
                SensorEcho echo = SensorUtils.calculateTargetReflectionValue(unityPosition, lookDir, item, minReflection, 1f);
                echo._rcs *= contrast.ContrastMultiplier;
                echo._signalValue *= contrast.ContrastMultiplier;
                __instance._sensorEchoesInRange.Add(echo);

                // Replace vanilla zero-error TVSeeker datalink tracks with honest monocular EO/TV errors.
                if (ammoObj._ap != null && ammoObj._ap._sharedSensorLink && !ammoObj.ConnectionLost.Value && subscribers != null)
                {
                    (float heading, float rangeMeters) = ammoObj._geoPosition.HeadingRangeMeters(echo._objectBase._geoPosition);
                    TvDatalinkError err = OpticalSeekerPhysicsMath.ComputeTvDatalinkError(in profile, rangeMeters);

                    Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
                    if (world != null)
                    {
                        Entity entity = TrackComponent.MakeEmptyTrack(
                            world, ammoObj, echo._objectBase, "TVSeeker", SensorSystem.SensorType.TVSeeker, Entity.Null,
                            typeof(TrackComponent), typeof(TrackBearing), typeof(TrackRangeInMeters), typeof(TrackAltitude));
                        var em = world.EntityManager;
                        em.SetComponentData(entity, new TrackBearing
                        {
                            Estimate = new PointEstimate { Error = err.BearingErrorDeg, Estimate = heading }
                        });
                        em.SetComponentData(entity, new TrackRangeInMeters
                        {
                            Estimate = new PointEstimate { Error = err.RangeErrorMeters, Estimate = rangeMeters }
                        });
                        em.SetComponentData(entity, new TrackAltitude
                        {
                            Estimate = new PointEstimate { Error = err.AltitudeErrorMeters, Estimate = (float)echo._objectBase._geoPosition._height }
                        });

                        if (identified != null && identified.Contains(item))
                        {
                            if (item.isUnit())
                            {
                                int? unitId = Singleton<UnitMetadataProvider>.Instance.IdForUnit(item);
                                if (unitId.HasValue)
                                {
                                    ClassInformation clsInfo = default;
                                    clsInfo.SetBit(unitId.Value);
                                    em.AddComponentData(entity, clsInfo);
                                }
                            }
                            if (item._taskforce != null)
                                em.AddComponentData(entity, new DetectedSide(item._taskforce.Entity));
                        }

                        DetectedSignature sig = em.GetComponentData<DetectedSignature>(entity);
                        if (!item.isSubmerged() && item._sensorData != null)
                        {
                            int? visSig = Singleton<SensorMetadataProvider>.Instance.VisualSignature(
                                SensorUtils.VisualSizeFor(item._sensorData._visualIdentificationRange));
                            if (visSig.HasValue)
                            {
                                ClassInfoUtils.SetBit(ref sig, visSig.Value);
                                em.AddComponentData(entity, sig);
                            }
                        }

                        em.AddComponentData(entity, new IncomingSignalData
                        {
                            _sensorType = SensorSystem.SensorType.TVSeeker,
                            _contactType = "TVSContact",
                            _incomingSignalValue = echo._signalValue
                        });
                        subscribers.OnNext(entity);
                    }
                }

                if (echo._rcs > bestScore)
                {
                    bestScore = echo._rcs;
                    __instance._lockedOnTarget = item;
                    TargetLastSeenTimeRef(__instance) = GameTime.missionElapsedTime;
                    __instance._strongestSensorEcho = echo;
                    bestContrast = contrast.ContrastMultiplier;
                    bestTargetName = item.DisplayNameShort;
                    bestRangeNm = slantM * (1f / SpearUnits.MetersPerNmi);
                    bestCosSun = cosSunAngle;
                    bestCosGlint = cosSeaGlintAngle;
                }
            }

            __instance.CheckMemorizedTarget();
            bool hasFreshLock = __instance._strongestSensorEcho != null;
            if (hasFreshLock && __instance._strongestSensorEcho._objectBase != null)
            {
                bestTargetName = __instance._strongestSensorEcho._objectBase.DisplayNameShort;
            }
            OpticalStatusFlags coastFlags = OpticalStatusFlags.None;
            if (optRec != null)
            {
                coastFlags = OpticalGimbalHelper.UpdateCoastAndReacquire(optRec, in profile, hasFreshLock, out bool allowCoastHold);
                if (gimbalLimited)
                    worstFlags |= OpticalStatusFlags.GimbalLimited;
                worstFlags |= coastFlags;

                if (!hasFreshLock && allowCoastHold)
                    __instance._strongestSensorEcho = prevBest;
            }
            else if (!hasFreshLock && GameTime.missionElapsedTime - TargetLastSeenTimeRef(__instance) < 2.0)
            {
                __instance._strongestSensorEcho = prevBest;
            }

            if (hasFreshLock)
            {
                if (prevBest == null || __instance._strongestSensorEcho._objectBase != prevBest._objectBase)
                {
                    __instance.OffsetStrongestEchoPosition();
                    __instance._firstLockedOnTarget = __instance._strongestSensorEcho._objectBase;
                }
                else
                {
                    __instance._strongestSensorEcho._localOffset = prevBest._localOffset;
                }
            }

            if (__instance._contactsInRange.Count > 0)
            {
                TvSeekerHelpers.RecordTvTelemetry(
                    ammoObj,
                    bestTargetName,
                    OpticalSeekerProfile.ToShortBadge(in profile),
                    bestRangeNm,
                    bestContrast,
                    worstFlags,
                    __instance._strongestSensorEcho == null,
                    bestCosSun,
                    bestCosGlint,
                    env.SunlightIntensity,
                    !sunObscured);
            }
            else if (optRec != null && optRec.Coasting)
            {
                // Trap fix: preserve last-seen target/range/contrast/sun telemetry while coasting blindly.
                OpticalStatusFlags merged = optRec.Flags & ~(OpticalStatusFlags.GimbalLimited | OpticalStatusFlags.Coasting | OpticalStatusFlags.Reacquired);
                if (gimbalLimited)
                    merged |= OpticalStatusFlags.GimbalLimited;
                merged |= coastFlags;
                optRec.Flags = merged;
                optRec.LastEvalTime = GameTime.missionElapsedTime;
            }
            else if (optRec != null && !hasFreshLock && (optRec.Flags & OpticalStatusFlags.Coasting) != 0)
            {
                // Coast expired with zero contacts: clear stale [COASTING] badge cleanly.
                optRec.Flags &= ~OpticalStatusFlags.Coasting;
                optRec.LastBlocked = true;
                optRec.LastEvalTime = GameTime.missionElapsedTime;
            }

            return false;
        }
    }

    internal static class TvSeekerHelpers
    {
        private struct FailureEntry
        {
            internal OpticalStatusFlags ReasonCategory;
            internal double LastSeenTime;
        }

        private static readonly Dictionary<long, FailureEntry> _activeFailures = new Dictionary<long, FailureEntry>(32);

        internal static void ClearFailureState() => _activeFailures.Clear();

        /// <summary>
        /// Zero-allocation pre-launch query evaluating whether a TV/EO munition can acquire
        /// target under current cloud deck, daylight/LLTV/IIR, background contrast, and sun/glint glare.
        /// Mirrors TvSeekerIsInRangePatch without double-penalizing vanilla visual range multipliers.
        /// </summary>
        internal static bool CanTvAmmoEngageTarget(
            ObjectBase shooter,
            AmmunitionParameters ap,
            ObjectBase target,
            out OpticalStatusFlags flags,
            out float contrastMultiplier)
        {
            flags = OpticalStatusFlags.None;
            contrastMultiplier = 0f;

            if (shooter == null || ap == null || target == null || shooter.IsDestroyed || target.IsDestroyed)
                return false;

            Vector3 seekerPos = shooter.transform.position;
            Vector3 targetPos = target.transform.position;
            Vector3 toTarget = targetPos - seekerPos;
            float distU = toTarget.magnitude;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveTvProfile(ap, null);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            TvBackgroundKind bg = ResolveBackground(seekerPos, target, targetPos);

            float cosSunAngle = -1f;
            float cosSeaGlintAngle = -1f;
            bool sunObscured = true;
            if (distU > 1e-3f && TargetThermalEngine.TryGetSunDirection(seekerPos, out Vector3 dirToSun, out _, out float sunVis))
            {
                Vector3 dirToTarget = toTarget / distU;
                cosSunAngle = Vector3.Dot(dirToTarget, dirToSun);
                Vector3 reflectedSun = new Vector3(dirToSun.x, -dirToSun.y, dirToSun.z);
                cosSeaGlintAngle = Vector3.Dot(dirToTarget, reflectedSun);
                sunObscured = sunVis <= 0.15f;
            }

            float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);
            float targetAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);

            TvEoContrastEvalResult contrast = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(
                in profile, seekerAltM, targetAltM, bg, cosSunAngle, sunObscured, in env, cosSeaGlintAngle);

            flags = contrast.Flags;
            contrastMultiplier = contrast.ContrastMultiplier;
            if (contrast.CloudBlocked)
                return false;

            float baseVisualU = SensorUtils.CalculateVisualRange(shooter, target, ap._nightVisionLevel) * ap._zoom;
            float effVisualU = baseVisualU * contrast.ContrastMultiplier;
            float visualHorizonU = RadarCalculator.getRadarHorizon(
                seekerPos.y, target.VisibleAltitude, visual: true, Utils.TerrainAltForHorizon(shooter, target));

            return distU <= effVisualU * 1.5f && distU <= visualHorizonU;
        }

        internal static TvBackgroundKind ResolveBackground(Vector3 seekerPos, ObjectBase target, Vector3 targetPos)
        {
            if (target == null)
                return TvBackgroundKind.Sea;

            if (target.isAirTarget() && seekerPos.y <= targetPos.y + 1.5f)
                return TvBackgroundKind.Sky;

            if (target is LandUnit || target.TerrainHeightInUnity > 0.01f)
                return TvBackgroundKind.Land;

            return TvBackgroundKind.Sea;
        }

        internal static void RecordTvTelemetry(
            WeaponBase weapon,
            string targetName,
            string sourceLabel,
            float slantRangeNm,
            float contrastMult,
            OpticalStatusFlags flags,
            bool blocked,
            float cosSunAngle = -1f,
            float cosSeaGlintAngle = -1f,
            float sunlight = 0f,
            bool hasSun = false)
        {
            if (weapon == null || weapon._ap == null)
                return;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveTvProfile(weapon._ap, weapon);
            var rec = SeekerStateManager.GetOrCreateOpticalRecord(weapon, in profile);
            if (rec == null)
                return;

            OpticalStatusFlags prevFlags = rec.Flags;
            rec.TargetName = targetName ?? string.Empty;
            rec.SourceName = sourceLabel ?? "TV/EO";
            rec.SlantRangeNm = slantRangeNm;
            rec.Transmittance = contrastMult;
            rec.Flags = flags;
            rec.LastBlocked = blocked;
            rec.HasSunTelemetry = hasSun;
            rec.LastSunAngleDeg = hasSun ? Mathf.Acos(Mathf.Clamp(cosSunAngle, -1f, 1f)) * Mathf.Rad2Deg : -1f;
            rec.LastGlintAngleDeg = hasSun ? Mathf.Acos(Mathf.Clamp(cosSeaGlintAngle, -1f, 1f)) * Mathf.Rad2Deg : -1f;
            rec.LastSunlight = sunlight;
            rec.LastEvalTime = GameTime.missionElapsedTime;

            OpticalStatusFlags interesting = OpticalStatusFlags.SunGlare | OpticalStatusFlags.LowContrast | OpticalStatusFlags.CloudBlocked;
            if ((flags & interesting) != 0 && (prevFlags & interesting) != (flags & interesting) && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] TV/EO '{rec.AmmoName}' -> {rec.TargetName}: rng={slantRangeNm:F1}nm, T={contrastMult:F2}, flags={flags}, sun={rec.LastSunAngleDeg:F0}°, glint={rec.LastGlintAngleDeg:F0}°, light={sunlight:F2}");
            }
        }

        internal static void RecordFailure(int ownerUid, int targetUid, OpticalStatusFlags flags)
        {
            OpticalStatusFlags category = NormalizeCategory(flags);
            if (category == OpticalStatusFlags.None)
                return;

            long key = ((long)ownerUid << 32) | (uint)targetUid;
            double now = GameTime.missionElapsedTime;
            bool isNew = true;
            if (_activeFailures.TryGetValue(key, out FailureEntry existing) &&
                existing.ReasonCategory == category && (now - existing.LastSeenTime) <= 10.0)
            {
                isNew = false;
            }

            _activeFailures[key] = new FailureEntry { ReasonCategory = category, LastSeenTime = now };
            if (!isNew)
                return;

            if (category == OpticalStatusFlags.CloudBlocked)
                SeekerStateManager.TvCloudBlockedEvents++;
            else if (category == OpticalStatusFlags.SunGlare)
                SeekerStateManager.TvSunGlareEvents++;
            else if (category == OpticalStatusFlags.LowContrast)
                SeekerStateManager.TvLowContrastEvents++;
        }

        internal static void ClearFailure(int ownerUid, int targetUid)
        {
            long key = ((long)ownerUid << 32) | (uint)targetUid;
            _activeFailures.Remove(key);
        }

        private static OpticalStatusFlags NormalizeCategory(OpticalStatusFlags flags)
        {
            if ((flags & OpticalStatusFlags.CloudBlocked) != 0)
                return OpticalStatusFlags.CloudBlocked;
            if ((flags & OpticalStatusFlags.SunGlare) != 0)
                return OpticalStatusFlags.SunGlare;
            if ((flags & OpticalStatusFlags.LowContrast) != 0)
                return OpticalStatusFlags.LowContrast;
            return OpticalStatusFlags.None;
        }
    }

    [HarmonyPatch(typeof(TVSeeker), "createListOfPotentialContacts")]
    internal static class TvSeekerFloatingWreckContactPatch
    {
        private const float DirectLosHeightOffsetUnity = 0.0453571f;
        private const int TerrainLayerMask = 1024;

        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        [HarmonyPostfix]
        private static void Postfix(TVSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb == null || wb._ap == null)
                return;

            AmmunitionParameters ap = wb._ap;
            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW)
                return;

            if (__instance._mode == Ammunition.SeekerMode.LandUnit)
                return;

            TryRestoreFloatingWreck(__instance, wb, ap, wb.CurrentIntendedTargetObject);

            List<ObjectBase> wrecks = SeekerStateManager.FloatingWrecks;
            for (int i = wrecks.Count - 1; i >= 0; i--)
            {
                ObjectBase wreck = wrecks[i];
                if (!SeekerKinematicsHelpers.IsFloatingSurfaceWreck(wreck))
                {
                    wrecks.RemoveAt(i);
                    continue;
                }
                TryRestoreFloatingWreck(__instance, wb, ap, wreck);
            }
        }

        private static void TryRestoreFloatingWreck(
            TVSeeker seeker,
            WeaponBase weapon,
            AmmunitionParameters ap,
            ObjectBase wreck)
        {
            if (!SeekerKinematicsHelpers.IsFloatingSurfaceWreck(wreck))
                return;

            if (ReferenceEquals(wreck, weapon) || wreck._sensorData == null)
                return;

            if (ap._canNotAttackTypes.Contains(wreck._type))
                return;

            if (seeker._mode == 0 && ap._defaultIgnoredTypes.Contains(wreck._type))
                return;

            if (wreck._obp != null && (wreck._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco)
                || wreck._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)))
                return;

            if (seeker._ignoredObjects.Contains(wreck) || seeker._potentialContacts.Contains(wreck))
                return;

            if (!seeker.isInRange(wreck))
                return;

            if (!SeekerStateManager.HasFloatingWreckDirectLos(weapon, wreck))
                return;

            seeker._potentialContacts.Add(wreck);
        }
    }
}
