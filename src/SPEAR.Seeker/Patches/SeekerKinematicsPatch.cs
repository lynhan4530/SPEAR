#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Phase 2 RF Seeker Kinematics, Blind 3D INS Coast/Drift, Post-Pitbull [DL CUE],
    /// and Pre-Launch BOL / LRASM Salvo Coordination patches.
    /// Zero-GC in all per-tick hot paths; strictly isolated to RF missiles (ARH/SARH/CMD).
    /// </summary>
    internal static class SeekerKinematicsHelpers
    {
        internal static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        internal static readonly AccessTools.FieldRef<SeekerBase, double> RefTargetLastSeenTime =
            AccessTools.FieldRefAccess<SeekerBase, double>("_targetLastSeenTime");

        internal static readonly AccessTools.FieldRef<ActiveRadarSeeker, ObjectBase> RefLastTrackedObject =
            AccessTools.FieldRefAccess<ActiveRadarSeeker, ObjectBase>("_lastTrackedObject");

        internal static readonly AccessTools.FieldRef<Missile, float> RefInsDriftValue =
            AccessTools.FieldRefAccess<Missile, float>("_insDriftValue");

        private static readonly Action<SeekerBase> CallOffsetStrongestEcho = CreateOffsetDelegate();

        private static Action<SeekerBase> CreateOffsetDelegate()
        {
            MethodInfo mi = AccessTools.Method(typeof(SeekerBase), "OffsetStrongestEchoPosition");
            if (mi == null)
                return null;
            return (Action<SeekerBase>)Delegate.CreateDelegate(typeof(Action<SeekerBase>), mi);
        }

        internal static void OffsetStrongestEcho(SeekerBase seeker)
        {
            if (seeker != null && CallOffsetStrongestEcho != null)
                CallOffsetStrongestEcho(seeker);
        }

        internal static bool IsEwTerminalJammedOrSoftKilled(Missile missile)
        {
            if (missile == null)
                return false;

            if (missile._deviationMagnitudeWithJam > 0.0001f)
                return true;

            if (DynamicEwMod.EwPlugin.IsLoaded
                && DynamicEwMod.State.EwTerminalState.TryGetRecord(missile.UniqueID, out DynamicEwMod.State.TerminalMissileRecord ewRec)
                && (ewRec.Stage == DynamicEwMod.Physics.TerminalSoftKillStage.SoftKilledWideMiss
                    || ewRec.Stage == DynamicEwMod.Physics.TerminalSoftKillStage.LockBreakCoast))
            {
                return true;
            }

            return false;
        }

        internal static bool UseHorizontalSeekerGeometry(Missile missile)
        {
            if (missile == null)
                return false;

            bool isPop = missile._poppingUp || missile._hasPoppedUp;
            bool ignoreHeight = missile._ap != null && missile._ap._ignoreHeightDifferenceForTargetDist;
            float altMeters = missile.transform.position.y * SpearUnits.MetersPerUnity;
            return SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
                isPop, ignoreHeight, missile._isTargetAirborne, altMeters);
        }

        internal static bool IsTargetBehindBeam(Missile missile, ObjectBase target, bool horizontalOnly)
        {
            if (missile == null || target == null)
                return false;

            Vec3 mPos = SeekerStateManager.ToVec3(missile.transform.position);
            Vec3 mFwd = SeekerStateManager.ToVec3(missile.transform.forward);
            Vec3 tPos = SeekerStateManager.ToVec3(target.transform.position);
            return SeekerKinematicsMath.IsTargetBehindBeam(in mPos, in mFwd, in tPos, horizontalOnly);
        }

        internal static float ComputeOffBoresightDeg(Missile missile, Vector3 targetPosWorld, bool isPoppingUp)
        {
            Vector3 fwd = missile.transform.forward;
            Vector3 toTarget = targetPosWorld - missile.transform.position;
            if (isPoppingUp)
            {
                fwd.y = 0f;
                toTarget.y = 0f;
            }
            return toTarget.sqrMagnitude > 1e-6f ? Vector3.Angle(fwd, toTarget) : 0f;
        }

        internal static Vector3 ResolveClampedLookDirection(
            Missile missile,
            Vector3 desiredVec,
            float effectiveGimbalHalfDeg,
            bool isPoppingUp,
            bool resetToBoresightIfOutside = false)
        {
            Vector3 fwd = missile.transform.forward;
            Vector3 from = fwd;
            Vector3 to = desiredVec;
            if (isPoppingUp)
            {
                from.y = 0f;
                to.y = 0f;
            }
            Vector3 forwardDir = (isPoppingUp && from.sqrMagnitude > 1e-4f) ? from.normalized : fwd;

            if (desiredVec.sqrMagnitude < 1e-4f || to.sqrMagnitude < 1e-4f)
                return forwardDir;

            float angle = Vector3.Angle(from, to);
            if (angle <= effectiveGimbalHalfDeg || angle < 1e-4f)
                return desiredVec.normalized;

            // Unlocked/non-coasting search resets to boresight (matching vanilla ActiveRadarSeeker)
            // so a stale or backward aimpoint never clamps the beam ±45° sideways away from targets ahead.
            if (resetToBoresightIfOutside && SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(angle, effectiveGimbalHalfDeg))
                return forwardDir;

            // Clamp smoothly to the physical gimbal stop when actively tracking or coasting on a forward INS track.
            float t = effectiveGimbalHalfDeg / angle;
            Vector3 clamped = Vector3.Slerp(from.normalized, to.normalized, t);
            return clamped.sqrMagnitude > 1e-6f ? clamped.normalized : forwardDir;
        }

        private const SensorSystem.SensorTypeSet LiveRadarTrackMask =
            SensorSystem.SensorTypeSet.SearchRadar | SensorSystem.SensorTypeSet.FCR;

        private const float FighterRadarForwardHalfConeDeg = 70f;

        private static bool HasFreshRadarTrackOnTable(PlottingTable table, ObjectBase target)
        {
            if (table == null || target == null)
                return false;
            Vehicle veh = table.VehicleForObject(target);
            return veh != null && veh.HasLiveTrack && (veh.DetectingSensors & LiveRadarTrackMask) != 0;
        }

        private static bool HasActiveRadarInRange(List<SensorSystemRadar> radars, float distU)
        {
            if (radars == null)
                return false;
            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (r == null || !r.IsOn.Value || r.Inoperable.Value)
                    continue;
                float maxR = r._radar?._rp?._maxRange ?? 0f;
                if (maxR <= 0f || distU <= maxR)
                    return true;
            }
            return false;
        }

        internal static bool IsFloatingSurfaceWreck(ObjectBase obj)
        {
            if (obj == null)
                return false;
            bool isSurfaceHull = obj is Vessel || obj is Submarine;
            return SeekerKinematicsMath.IsFloatingSurfaceWreck(
                isSurfaceHull, obj.IsDestroyed, obj._hasControl, obj.isSubmerged());
        }

        internal static bool IsRadarTrackableTarget(ObjectBase obj)
        {
            if (obj == null)
                return false;
            bool isSurfaceHull = obj is Vessel || obj is Submarine;
            return SeekerKinematicsMath.IsRadarTrackableTarget(
                isSurfaceHull, obj.IsDestroyed, obj._hasControl, obj.isSubmerged());
        }

        internal static bool IsIrTrackableTarget(ObjectBase obj)
        {
            if (obj == null)
                return false;
            bool isSurfaceHull = obj is Vessel || obj is Submarine;
            return SeekerKinematicsMath.IsIrTrackableTarget(
                isSurfaceHull, obj.IsDestroyed, obj._hasControl, obj.isSubmerged());
        }

        private static bool CanPlatformSupportDatalink(
            ObjectBase host,
            SensorSystemRadar preferredRadar,
            ObjectBase target,
            out float supportRangeU)
        {
            supportRangeU = 0f;
            if (host == null || host.IsDestroyed || !IsRadarTrackableTarget(target))
                return false;

            Vector3 toTarget = target.transform.position - host.transform.position;
            float distU = toTarget.magnitude;
            if (distU < 1e-4f)
                return false;

            // Fixed-wing fighter nose radars cannot support a datalink track after the pilot turns cold (> 70° off-nose).
            if (host is Aircraft && Vector3.Angle(host.transform.forward, toTarget) > FighterRadarForwardHalfConeDeg)
                return false;

            // Must have an active, operable radar capable of covering target range (no EMCON / dead-radar ghost uplink).
            bool hasActiveRadar = false;
            if (preferredRadar != null && ReferenceEquals(preferredRadar._baseObject, host)
                && preferredRadar.IsOn.Value && !preferredRadar.Inoperable.Value)
            {
                float maxR = preferredRadar._radar?._rp?._maxRange ?? 0f;
                if (maxR <= 0f || distU <= maxR)
                    hasActiveRadar = true;
            }

            if (!hasActiveRadar && host._obp != null)
            {
                hasActiveRadar = HasActiveRadarInRange(host._obp._targetingRadarSystems, distU)
                    || HasActiveRadarInRange(host._obp._searchRadarSystems, distU);
            }

            if (!hasActiveRadar)
                return false;

            // Verify a fresh live radar track exists (reject stale extrapolated tracks, visual-only, or ESM-only bearings).
            PlottingTable table = host.PlottingTable ?? host._taskforce?.PlottingTable;
            if (!HasFreshRadarTrackOnTable(table, target))
                return false;

            supportRangeU = distU;
            return true;
        }

        internal static bool TryResolvePostPitbullDatalink(
            Missile missile,
            ObjectBase target,
            in RfSeekerProfile profile,
            out float supportRangeU,
            out ObjectBase supportingUnit)
        {
            supportRangeU = 0f;
            supportingUnit = null;
            if (missile == null || !IsRadarTrackableTarget(target))
                return false;

            if (profile.PostPitbullDatalink == PostPitbullDatalinkKind.None)
                return false;

            AmmunitionParameters ap = missile._ap;
            if (ap == null || ap._midCourseCorrection == null || !ap._midCourseCorrection.AllowsLauncherGuidance)
                return false;

            // SPEAR.EW datalink jamming sets ConnectionLost=true on unlocked pitbull ARH missiles.
            if (missile.ConnectionLost.Value || missile.ConnectionLostForever.Value)
                return false;

            // 1. Launching platform's own radar (valid for both 1-way AIM-120C and 2-way AIM-120D/SM-6/PL-15/Meteor).
            if (CanPlatformSupportDatalink(missile._launchPlatform, missile._guidingRadarSystem, target, out supportRangeU))
            {
                supportingUnit = missile._launchPlatform;
                return true;
            }

            // 2. 1-way datalink missiles (AIM-120A/B/C, R-77, PL-12, MICA-EM) CANNOT receive third-party handoff
            //    once the launching aircraft turns cold, goes EMCON, or is destroyed.
            if (profile.PostPitbullDatalink != PostPitbullDatalinkKind.TwoWayNetwork)
                return false;

            // 3. 2-way / networked missiles (AIM-120D, SM-6, Aster, Meteor, PL-15, R-77M, AIM-260) can stay cued
            //    via a live third-party CEC guiding radar assigned to the missile.
            SensorSystemRadar guiding = missile._guidingRadarSystem;
            if (guiding != null && !ReferenceEquals(guiding._baseObject, missile._launchPlatform))
            {
                if (CanPlatformSupportDatalink(guiding._baseObject, guiding, target, out supportRangeU))
                {
                    supportingUnit = guiding._baseObject;
                    return true;
                }
            }

            return false;
        }

        internal static void ObserveTargetForwardAspect(Missile missile, SeekerTelemetryRecord rec, ObjectBase target)
        {
            if (missile == null || rec == null || rec.HasEverBeenAheadOfTarget || !IsRadarTrackableTarget(target) || target is ChaffCloud)
                return;

            bool horiz = UseHorizontalSeekerGeometry(missile);
            Vector3 toTarget = target.transform.position - missile.transform.position;
            Vector3 fwd = missile.transform.forward;
            if (horiz)
            {
                toTarget.y = 0f;
                fwd.y = 0f;
            }
            if (toTarget.sqrMagnitude > 1e-6f && fwd.sqrMagnitude > 1e-6f && Vector3.Dot(toTarget.normalized, fwd.normalized) > 0.25f)
                rec.HasEverBeenAheadOfTarget = true;
        }

        internal static void TriggerBallisticAbort(Missile missile, SeekerTelemetryRecord rec, double now, string reason)
        {
            if (missile == null || rec == null)
                return;

            bool firstTrigger = !rec.BallisticAbortActive;
            rec.BallisticAbortActive = true;
            rec.Coast.CancelCoast(clearPriorLock: true);
            rec.ClearTerminalGeoAnchors(clearPriorLock: true);
            rec.LockedCountermeasureActive = false;
            rec.LockedCountermeasureIsRepeater = false;
            rec.LockedCountermeasureEwAssisted = false;
            rec.LockedCountermeasureUid = 0;
            rec.CentroidActive = false;
            rec.CentroidOffsetWorld = Vector3.zero;
            rec.IsGimbalLimited = false;

            if (missile._seeker != null)
            {
                missile._seeker._lockedOnCountermeasure = null;
                missile._seeker._strongestSensorEcho = null;
                missile._seeker._lockedOnTarget = null;
                missile._seeker._firstLockedOnTarget = null;
            }

            missile.ConnectionLost.Value = true;
            missile.ConnectionLostForever.Value = true;
            if (!missile._targetLost)
            {
                missile._targetLost = true;
                missile._targetLostTime = now;
            }
            else if (missile._targetLostTime <= 0.0)
            {
                missile._targetLostTime = now;
            }

            if (missile._guidingRadarSystem != null)
                missile._guidingRadarSystem.FreeChannels(missile.CurrentIntendedTargetObject, missile);

            if (firstTrigger && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                SeekerPlugin.Log.LogInfo($"[Seeker] BALLISTIC ABORT {rec.AmmoName}#{missile.UniqueID} ({reason})");
        }
    }

    [HarmonyPatch(typeof(WeaponBase), nameof(WeaponBase.CommonLaunchSettings), new[] { typeof(ObjectBase), typeof(Vector3), typeof(WeaponSystem), typeof(bool) })]
    internal static class WeaponBaseLaunchSalvoPatch
    {
        [HarmonyPostfix]
        private static void Postfix(WeaponBase __instance)
        {
            if (!SeekerPlugin.IsActive || __instance is not Missile missile || missile._ap == null)
                return;

            if (!SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            AmmunitionParameters ap = missile._ap;
            if (missile._inMissileGroup || missile._wasInMissileGroup || ap._maxGroupSize > 1)
                return;

            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW)
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(ap);
            int slot = SalvoCoordinator.RegisterLaunch(missile, profile.HasCollaborativeSwarm);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec != null)
                rec.SalvoSlotIndex = slot;

            if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                string mode = missile._initialSetTargetObject == null ? "BOL" : "RBL";
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Launch {ap._ammunitionFileName}#{missile.UniqueID} ({mode}, slot={slot}, swarm={profile.HasCollaborativeSwarm}, gimbal=±{profile.EffectiveGimbalHalfDeg:F0}° {profile.GimbalProvenance}, imu={profile.MidCourseInsDriftDegPerMin:F3}°/min {profile.ImuProvenance})");
            }
        }
    }

    [HarmonyPatch(typeof(ActiveRadarSeeker), "createListOfPotentialContacts")]
    internal static class ActiveRadarSeekerFloatingWreckContactPatch
    {
        private const float DirectLosHeightOffsetUnity = 0.0453571f;
        private const int TerrainLayerMask = 1024;

        [HarmonyPostfix]
        private static void Postfix(ActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || missile._ap == null || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            AmmunitionParameters ap = missile._ap;
            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW)
                return;

            if (__instance._mode == Ammunition.SeekerMode.LandUnit)
                return;

            TryRestoreFloatingWreck(__instance, missile, ap, missile.CurrentIntendedTargetObject);

            if (SeekerKinematicsHelpers.RefLastTrackedObject != null)
                TryRestoreFloatingWreck(__instance, missile, ap, SeekerKinematicsHelpers.RefLastTrackedObject(__instance));

            List<ObjectBase> wrecks = SeekerStateManager.FloatingWrecks;
            for (int i = wrecks.Count - 1; i >= 0; i--)
            {
                ObjectBase wreck = wrecks[i];
                if (!SeekerKinematicsHelpers.IsFloatingSurfaceWreck(wreck))
                {
                    wrecks.RemoveAt(i);
                    continue;
                }
                TryRestoreFloatingWreck(__instance, missile, ap, wreck);
            }
        }

        private static void TryRestoreFloatingWreck(
            ActiveRadarSeeker seeker,
            Missile missile,
            AmmunitionParameters ap,
            ObjectBase wreck)
        {
            if (!SeekerKinematicsHelpers.IsFloatingSurfaceWreck(wreck))
                return;

            if (ReferenceEquals(wreck, missile) || wreck._sensorData == null)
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

            Vector3 wreckPos = wreck.getUnityPosition();
            if (!seeker.isInRange(wreckPos))
                return;

            Vector3 p1 = missile.transform.position;
            Vector3 p2 = wreck.transform.position;
            float distU = (p2 - p1).magnitude;
            p1.y += DirectLosHeightOffsetUnity;
            p2.y += DirectLosHeightOffsetUnity;
            // Match vanilla UnitSensorCache.UnitsHaveDirectlLOS terrain raycast directly so third-party
            // mods that short-circuit IsDestroyed LoS checks cannot hide still-floating hulls.
            if (distU > 1e-4f && Physics.Raycast(p1, p2 - p1, distU * 0.999f, TerrainLayerMask))
                return;

            seeker._potentialContacts.Add(wreck);
        }
    }

    [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
    internal static class ActiveRadarSeekerKinematicsPatch
    {
        private struct ArhState
        {
            public bool Active;
            public Missile Missile;
            public RfSeekerProfile Profile;
            public SeekerTelemetryRecord Record;
            public bool SwappedGimbal;
            public float OrigGimbalFov;
            public bool SwappedHasPoppedUp;
            public bool OrigHasPoppedUp;
            public bool PrevScopeActive;
            public Missile PrevScopeMissile;
            public Vector3 PrevLookDir;
            public float PrevGimbalHalf;
            public bool PrevPoppingUp;
        }

        [HarmonyPrefix]
        private static void Prefix(ActiveRadarSeeker __instance, out ArhState __state)
        {
            __state = default;
            __state.PrevScopeActive = SeekerStateManager.ActiveAntennaScopeActive;
            __state.PrevScopeMissile = SeekerStateManager.ActiveAntennaMissile;
            __state.PrevLookDir = SeekerStateManager.ActiveLookDirWorld;
            __state.PrevGimbalHalf = SeekerStateManager.ActiveEffectiveGimbalHalfDeg;
            __state.PrevPoppingUp = SeekerStateManager.ActiveIsPoppingUp;

            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec == null)
                return;

            __state.Active = true;
            __state.Missile = missile;
            __state.Profile = profile;
            __state.Record = rec;

            float effectiveGimbalHalf = profile.EffectiveGimbalHalfDeg;

            __state.OrigGimbalFov = missile._ap._seekerGimbalFOV;
            missile._ap._seekerGimbalFOV = effectiveGimbalHalf * 2f;
            __state.SwappedGimbal = true;

            if (!SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(missile))
            {
                // Suppress vanilla's flat 2.0 s stale-echo carry-over so blind 3D INS coast activates immediately on loss.
                if (SeekerKinematicsHelpers.RefTargetLastSeenTime != null)
                    SeekerKinematicsHelpers.RefTargetLastSeenTime(__instance) = -1000.0;

                // Never let vanilla peek at live _lastTrackedObject.transform.position while unlocked/coasting.
                if (__instance._strongestSensorEcho == null && SeekerKinematicsHelpers.RefLastTrackedObject != null)
                    SeekerKinematicsHelpers.RefLastTrackedObject(__instance) = null;
            }

            {
                bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
                if (isPop && !missile._hasPoppedUp)
                {
                    __state.SwappedHasPoppedUp = true;
                    __state.OrigHasPoppedUp = missile._hasPoppedUp;
                    missile._hasPoppedUp = true;
                }
                Vector3 missilePos = missile.getUnityPosition();
                Vector3 desiredLook;

                ObjectBase lockedObj = __instance._strongestSensorEcho?._objectBase;
                bool hasTrackedOrCoastLook = false;
                if (SeekerKinematicsHelpers.IsRadarTrackableTarget(lockedObj))
                {
                    desiredLook = lockedObj.transform.position - missilePos;
                    hasTrackedOrCoastLook = true;
                }
                else if (rec.Coast.IsCoasting)
                {
                    desiredLook = rec.ResolveTerminalPredictedUnityPos() - missilePos;
                    hasTrackedOrCoastLook = true;
                }
                else
                {
                    desiredLook = missile.AimPointGeoPosition.ToUnity() - missilePos;
                }

                SeekerStateManager.ActiveAntennaScopeActive = true;
                SeekerStateManager.ActiveAntennaMissile = missile;
                SeekerStateManager.ActiveLookDirWorld = SeekerKinematicsHelpers.ResolveClampedLookDirection(
                    missile, desiredLook, effectiveGimbalHalf, isPop, resetToBoresightIfOutside: !hasTrackedOrCoastLook);
                SeekerStateManager.ActiveEffectiveGimbalHalfDeg = effectiveGimbalHalf;
                SeekerStateManager.ActiveIsPoppingUp = isPop;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(ActiveRadarSeeker __instance, ArhState __state)
        {
            SeekerStateManager.ActiveAntennaScopeActive = __state.PrevScopeActive;
            if (!__state.Active || __instance == null)
                return;

            Missile missile = __state.Missile;
            RfSeekerProfile profile = __state.Profile;
            SeekerTelemetryRecord rec = __state.Record;
            double now = GameTime.missionElapsedTime;
            rec.LastTouchTime = now;
            rec.IsSeekerActive = true;

            bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
            if (rec.BallisticAbortActive)
            {
                __instance._lockedOnCountermeasure = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnTarget = null;
                __instance._firstLockedOnTarget = null;
                rec.IsGimbalLimited = false;
                return;
            }

            float hardGimbalEdge = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(
                profile.EffectiveGimbalHalfDeg, missile._ap._seekerFOV);

            // Enforce hard physical gimbal stop on any non-chaff echo returned by vanilla ActiveRadarSeeker
            // (prevents vanilla's num + SeekerFOV/2 from allowing 85°-120° off-boresight locks on wide-FOV seekers).
            if (__instance._strongestSensorEcho != null
                && __instance._strongestSensorEcho._objectBase != null
                && __instance._strongestSensorEcho._objectBase is not ChaffCloud)
            {
                float echoOffBore = SeekerKinematicsHelpers.ComputeOffBoresightDeg(
                    missile, __instance._strongestSensorEcho._objectBase.transform.position, isPop);
                if (echoOffBore >= hardGimbalEdge)
                {
                    __instance._strongestSensorEcho = null;
                    __instance._lockedOnTarget = null;
                }
            }

            ObjectBase initialInspect = __instance._strongestSensorEcho?._objectBase
                ?? missile.CurrentIntendedTargetObject
                ?? missile.CurrentTarget;
            if (SeekerKinematicsHelpers.IsRadarTrackableTarget(initialInspect))
            {
                SeekerStateManager.UpdateTargetTelemetry(rec, missile, initialInspect, isPop);
                SeekerKinematicsHelpers.ObserveTargetForwardAspect(missile, rec, initialInspect);
            }

            // 1. Respect EW terminal jamming, EW soft-kill wide-miss / lock-break, and passive HOJ without overwriting.
            bool hojActive = (now - rec.LastHojTime) < 0.05;
            bool ewJammed = SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(missile);
            rec.IsEwJammed = ewJammed;
            if (hojActive || ewJammed)
            {
                rec.Coast.CancelCoast(clearPriorLock: ewJammed);
                rec.ClearTerminalGeoAnchors(clearPriorLock: ewJammed);
                rec.IsGimbalLimited = false;
                rec.PrevIsGimbalLimited = false;
                return;
            }

            // 2. Secondary: Pre-Launch BOL Search-Box Stagger (conventional AShMs) & LRASM Collaborative Swarm.
            if (__instance._lockedOnCountermeasure == null
                && !missile._isTargetAirborne
                && !missile._inMissileGroup
                && !missile._wasInMissileGroup
                && missile._ap._maxGroupSize <= 1
                && __instance._sensorEchoesInRange != null
                && __instance._sensorEchoesInRange.Count >= (profile.HasCollaborativeSwarm ? 1 : 2))
            {
                ApplyBolOrSwarmSelection(__instance, missile, in profile, rec);
            }

            // 3. Gimbal telemetry against locked or intended target (re-resolve in case BOL/Swarm selected a new ship).
            ObjectBase inspectTarget = __instance._strongestSensorEcho?._objectBase
                ?? missile.CurrentIntendedTargetObject
                ?? missile.CurrentTarget;
            if (SeekerKinematicsHelpers.IsRadarTrackableTarget(inspectTarget))
            {
                if (!ReferenceEquals(inspectTarget, initialInspect))
                    SeekerStateManager.UpdateTargetTelemetry(rec, missile, inspectTarget, isPop);
                float offBore = rec.LastOffBoresightDeg;

                float gimbalEdge = hardGimbalEdge;
                bool gimbalLim = __instance._strongestSensorEcho == null
                    && offBore >= gimbalEdge;
                if (gimbalLim && !rec.PrevIsGimbalLimited)
                {
                    SeekerStateManager.GimbalLimitEvents++;
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] ARH GIMBAL LIMIT {rec.AmmoName}#{missile.UniqueID} offBore={offBore:F1}° >= {gimbalEdge:F1}° (±{profile.EffectiveGimbalHalfDeg:F0}° {profile.GimbalProvenance})");
                }
                rec.IsGimbalLimited = gimbalLim;
                rec.PrevIsGimbalLimited = gimbalLim;
            }
            else
            {
                rec.IsGimbalLimited = false;
                rec.PrevIsGimbalLimited = false;
            }

            // 4. Active lock vs Blind 3D INS Coast / unjammed post-pitbull [DL CUE].
            SensorEcho strongest = __instance._strongestSensorEcho;
            if (strongest != null && SeekerKinematicsHelpers.IsRadarTrackableTarget(strongest._objectBase))
            {
                ObjectBase locked = strongest._objectBase;
                if (locked is ChaffCloud)
                    return;

                bool reacquired = rec.Coast.BeginOrUpdateLock(
                    SeekerStateManager.ToVec3(locked.transform.position),
                    SeekerStateManager.ToVec3(locked.UnityVelocityVector));
                rec.SetTerminalLockGeoAnchor(locked.transform.position);
                if (reacquired)
                {
                    rec.LastReacquireTime = now;
                    SeekerStateManager.ReacquireSuccessEvents++;
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] ARH REACQ {rec.AmmoName}#{missile.UniqueID} -> {locked.DisplayNameShort}");
                }
                if (__instance._firstLockedOnTarget == null)
                    __instance._firstLockedOnTarget = locked;
            }
            else
            {
                ObjectBase intended = rec.OriginalTargetBeforeChaff ?? missile.CurrentIntendedTargetObject;
                // If any unlocked active ARH missile has already flown past its intended target's
                // 90° beam (in ANY flight stage — including early-pitbull loft/cruise before TerminalApproach),
                // latch ballistic abort immediately so vanilla steering and the 5 s grace window cannot pull a 180° U-turn.
                if (intended != null
                    && SeekerKinematicsHelpers.IsRadarTrackableTarget(intended)
                    && !rec.LockedCountermeasureActive
                    && (rec.HasEverBeenAheadOfTarget || rec.WasChaffCaptured || missile._flightStage == WeaponBase.FlightStage.TerminalApproach)
                    && SeekerKinematicsHelpers.IsTargetBehindBeam(missile, intended, isPop))
                {
                    SeekerKinematicsHelpers.TriggerBallisticAbort(missile, rec, now, "ARH target behind 90° beam");
                    return;
                }

                if (!rec.Coast.HasPriorLock)
                    return;

                if (intended != null && !SeekerKinematicsHelpers.IsRadarTrackableTarget(intended))
                {
                    rec.Coast.CancelCoast(clearPriorLock: true);
                    rec.ClearTerminalGeoAnchors(clearPriorLock: true);
                    return;
                }

                bool hasDlCue = SeekerKinematicsHelpers.TryResolvePostPitbullDatalink(
                    missile, intended, in profile, out float supportRangeU, out ObjectBase supportingUnit);
                Vec3 dlPos = hasDlCue ? SeekerStateManager.ToVec3(intended.transform.position) : default;
                Vec3 dlVel = hasDlCue ? SeekerStateManager.ToVec3(intended.UnityVelocityVector) : default;

                // Direct C# cross-pillar coupling: query live guiding-radar track uncertainty (Pitfall #72).
                float liveDlSigmaDeg = 0f;
                float liveDlRangeM = 0f;
                if (hasDlCue && supportingUnit != null &&
                    SPEAR.Radar.RadarPlugin.IsActive && SPEAR.Radar.RadarConfig.EnableTrackUncertainty)
                {
                    if (SPEAR.Radar.State.RadarStateManager.TryGetBestTrackUncertainty(
                        supportingUnit, intended, now, out liveDlSigmaDeg, out liveDlRangeM))
                    {
                        // Track active live cue uncertainty usage below when pulse fires.
                    }
                }

                float driftVal = SeekerKinematicsHelpers.RefInsDriftValue != null
                    ? SeekerKinematicsHelpers.RefInsDriftValue(missile)
                    : 0f;
                float imuRate = profile.MidCourseInsDriftDegPerMin;

                bool wasCoasting = rec.Coast.IsCoasting;
                bool wasDlCued = rec.Coast.DatalinkCued;
                rec.SyncTerminalFrozenAnchorFromGeo();
                bool stillCoasting = rec.Coast.StepTerminalCoast(
                    now,
                    SeekerStateManager.ToVec3(missile.transform.position),
                    SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                    SeekerStateManager.ToVec3(missile._launchPosition.ToUnity()),
                    driftVal,
                    imuRate,
                    hasDlCue,
                    in dlPos,
                    in dlVel,
                    SeekerKinematicsMath.DefaultAntennaCoastTimeSec,
                    missile._isTargetAirborne,
                    out bool justEnteredCoast,
                    profile.PostPitbullDatalink,
                    supportRangeU,
                    Mathf.Min(profile.EffectiveGimbalHalfDeg + 15f, 75f),
                    missile.UniqueID,
                    liveDlSigmaDeg,
                    liveDlRangeM);

                if (stillCoasting)
                {
                    if (rec.Coast.LastDatalinkPulseJustFired)
                    {
                        if (liveDlSigmaDeg > 0f)
                            SPEAR.Radar.State.RadarStateManager.DatalinkCueUncertaintyEvents++;
                        rec.TerminalCoastFrozenGeoPos = new GeoPosition(SeekerStateManager.ToVector3(in rec.Coast.FrozenPosU));
                        rec.HasTerminalCoastFrozenGeoPos = true;
                    }
                    rec.SaveTerminalPredictedGeoAnchor();

                    if (justEnteredCoast)
                    {
                        SeekerStateManager.InsCoastEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo($"[Seeker] ARH COAST START {rec.AmmoName}#{missile.UniqueID} dlCue={hasDlCue} dlKind={profile.PostPitbullDatalink} imu={imuRate:F3}°/min");
                    }
                    if (hasDlCue && (justEnteredCoast || !wasDlCued))
                    {
                        SeekerStateManager.DatalinkCueEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo($"[Seeker] ARH [DL CUE] {rec.AmmoName}#{missile.UniqueID} ({profile.PostPitbullDatalink}) -> {intended?.DisplayNameShort}");
                    }
                }
                else
                {
                    rec.ClearTerminalGeoAnchors(clearPriorLock: !rec.Coast.HasPriorLock);
                    if (wasCoasting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] ARH COAST EXPIRED {rec.AmmoName}#{missile.UniqueID}");
                }
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(ArhState __state)
        {
            if (__state.SwappedGimbal && __state.Missile != null && __state.Missile._ap != null)
                __state.Missile._ap._seekerGimbalFOV = __state.OrigGimbalFov;
            if (__state.SwappedHasPoppedUp && __state.Missile != null)
                __state.Missile._hasPoppedUp = __state.OrigHasPoppedUp;

            SeekerStateManager.ActiveAntennaScopeActive = __state.PrevScopeActive;
            SeekerStateManager.ActiveAntennaMissile = __state.PrevScopeMissile;
            SeekerStateManager.ActiveLookDirWorld = __state.PrevLookDir;
            SeekerStateManager.ActiveEffectiveGimbalHalfDeg = __state.PrevGimbalHalf;
            SeekerStateManager.ActiveIsPoppingUp = __state.PrevPoppingUp;
        }

        private static void ApplyBolOrSwarmSelection(
            ActiveRadarSeeker seeker,
            Missile missile,
            in RfSeekerProfile profile,
            SeekerTelemetryRecord rec)
        {
            // Conventional AShMs: ONLY apply search-box stagger on Bearing-Only (BOL) launches.
            // RBL launches (_initialSetTargetObject != null) keep vanilla target tracking untouched.
            if (!profile.HasCollaborativeSwarm && missile._initialSetTargetObject != null)
                return;

            List<SensorEcho> echoes = seeker._sensorEchoesInRange;
            int total = echoes.Count;
            Span<SalvoCandidate> candidates = stackalloc SalvoCandidate[32];
            Span<int> echoIndices = stackalloc int[32];
            int count = 0;

            Vector3 mPos = missile.transform.position;
            Vector3 mFwd = missile.transform.forward;
            mFwd.y = 0f;
            if (mFwd.sqrMagnitude < 1e-6f) mFwd = Vector3.forward;
            else mFwd.Normalize();
            Vector3 mRight = new Vector3(mFwd.z, 0f, -mFwd.x);

            for (int i = 0; i < total && count < 32; i++)
            {
                SensorEcho echo = echoes[i];
                if (echo == null || !SeekerKinematicsHelpers.IsRadarTrackableTarget(echo._objectBase))
                    continue;

                ObjectBase obj = echo._objectBase;
                if (obj._type == ObjectBase.ObjectType.Chaff || obj._type == ObjectBase.ObjectType.Decoy)
                    continue;

                bool isSurfaceShip = obj is Vessel || (obj is Submarine sub && !sub.isSubmerged());
                if (!isSurfaceShip)
                    continue;

                Vector3 rel = obj.transform.position - mPos;
                rel.y = 0f;
                float fwdDot = Vector3.Dot(rel, mFwd);
                float rightDot = Vector3.Dot(rel, mRight);
                float signedBearingDeg = Mathf.Atan2(rightDot, Mathf.Max(fwdDot, 1e-4f)) * Mathf.Rad2Deg;
                bool isSinking = obj.IsDestroyed || (obj.Compartments != null && obj.Compartments._isSinking);

                // Vanilla ActiveRadarSeeker.searchForTarget divides echo._rcs by rangeNm^2 before storing into _sensorEchoesInRange.
                // Recover true observed radar RCS (m^2) from the radar return without peeking hidden ship displacement.
                float rangeNm = echo._distanceToSensorInM / 1000f * 0.5399568f;
                float rawObservedRcs = rangeNm > 1e-4f ? echo._rcs * rangeNm * rangeNm : echo._rcs;

                candidates[count] = new SalvoCandidate(
                    obj.UniqueID,
                    echo._signalValue,
                    rawObservedRcs,
                    echo._distanceToSensorInUnity,
                    signedBearingDeg,
                    isSinking);
                echoIndices[count] = i;
                count++;
            }

            if (count == 0)
                return;

            if (count == 1)
            {
                // Register single-target swarm claim so sibling LRASMs with wider cones know this ship is claimed.
                if (profile.HasCollaborativeSwarm)
                {
                    int soloUid = candidates[0].TargetUid;
                    rec.SwarmTargetUid = soloUid;
                    SalvoCoordinator.SetSwarmTarget(missile.UniqueID, soloUid);
                }
                return;
            }

            int pick = -1;
            if (profile.HasCollaborativeSwarm)
            {
                Span<int> siblingCounts = stackalloc int[32];
                for (int i = 0; i < count; i++)
                {
                    siblingCounts[i] = SalvoCoordinator.CountSwarmSiblingsOnTarget(
                        missile.UniqueID, missile._taskforce, candidates[i].TargetUid);
                }

                pick = SalvoDistributionMath.SelectCollaborativeSwarmTarget(
                    candidates.Slice(0, count),
                    siblingCounts.Slice(0, count),
                    rec.SwarmTargetUid);

                if (pick >= 0)
                {
                    int pickedUid = candidates[pick].TargetUid;
                    rec.SwarmTargetUid = pickedUid;
                    SalvoCoordinator.SetSwarmTarget(missile.UniqueID, pickedUid);
                }
            }
            else
            {
                // Conventional BOL AShMs stay sticky on their acquired ship once locked (no mid-terminal flipping).
                if (rec.BolStickyTargetUid != 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (candidates[i].TargetUid == rec.BolStickyTargetUid)
                        {
                            pick = i;
                            break;
                        }
                    }
                }

                if (pick < 0)
                {
                    pick = SalvoDistributionMath.SelectBolStaggerTarget(
                        candidates.Slice(0, count),
                        rec.SalvoSlotIndex);
                    if (pick >= 0)
                        rec.BolStickyTargetUid = candidates[pick].TargetUid;
                }
            }

            if (pick < 0)
                return;

            SensorEcho chosen = echoes[echoIndices[pick]];
            if (chosen != null && chosen._objectBase != null)
            {
                ObjectBase prevLocked = seeker._strongestSensorEcho?._objectBase;
                if (seeker._strongestSensorEcho != chosen)
                {
                    seeker._strongestSensorEcho = chosen;
                    seeker._lockedOnTarget = chosen._objectBase;
                    // Update _firstLockedOnTarget unconditionally so vanilla CheckMemorizedTarget remembers the chosen ship.
                    seeker._firstLockedOnTarget = chosen._objectBase;
                    if (prevLocked != chosen._objectBase)
                        SeekerKinematicsHelpers.OffsetStrongestEcho(seeker);

                    if (!rec.BolGateApplied)
                    {
                        rec.BolGateApplied = true;
                        SeekerStateManager.BolGateEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo(
                                $"[Seeker] {(profile.HasCollaborativeSwarm ? "SWARM" : "BOL GATE")} {rec.AmmoName}#{missile.UniqueID} slot={rec.SalvoSlotIndex} -> {chosen._objectBase.DisplayNameShort} (from {count} ships; vanilla strongest was {prevLocked?.DisplayNameShort ?? "none"})");
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(Missile), "SetMissileCourse", new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(bool) })]
    internal static class MissileSetCourseGimbalPatch
    {
        private struct SwapState
        {
            public bool Swapped;
            public Missile Missile;
            public float OrigGimbalFov;
        }

        [HarmonyPrefix]
        private static void Prefix(Missile __instance, out SwapState __state)
        {
            __state = default;
            if (!SeekerPlugin.IsActive || __instance == null || __instance._ap == null)
                return;

            if (!SeekerStateManager.IsRfSeekerMissile(__instance))
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance._ap);
            __state.Swapped = true;
            __state.Missile = __instance;
            __state.OrigGimbalFov = __instance._ap._seekerGimbalFOV;
            __instance._ap._seekerGimbalFOV = profile.EffectiveGimbalHalfDeg * 2f;
        }

        [HarmonyFinalizer]
        private static void Finalizer(SwapState __state)
        {
            if (__state.Swapped && __state.Missile != null && __state.Missile._ap != null)
                __state.Missile._ap._seekerGimbalFOV = __state.OrigGimbalFov;
        }
    }

    [HarmonyPatch(typeof(SeekerBase), "searchPassiveRadioEmissionTarget")]
    internal static class SeekerPassiveHojScopePatch
    {
        [HarmonyPrefix]
        private static void Prefix(out bool __state)
        {
            __state = SeekerStateManager.ActiveAntennaScopeActive;
            SeekerStateManager.ActiveAntennaScopeActive = false;
        }

        [HarmonyPostfix]
        private static void Postfix(SeekerBase __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance._strongestSensorEcho == null ||
                SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            if (SeekerKinematicsHelpers.RefSeekerAmmo(__instance) is Missile missile &&
                SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec))
            {
                rec.LastHojTime = GameTime.missionElapsedTime;
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(bool __state)
        {
            SeekerStateManager.ActiveAntennaScopeActive = __state;
        }
    }

    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.isInSensorFOV), new[] { typeof(Vector3), typeof(Vector3), typeof(ObjectBase), typeof(bool), typeof(float) })]
    internal static class SeekerRealPositionFovPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(
            SeekerBase __instance,
            Vector3 ownPosition,
            ObjectBase obj,
            bool narrowFOVDown,
            ref bool __result)
        {
            if (!SeekerStateManager.ActiveAntennaScopeActive)
                return true;

            if (__instance == null || obj == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return true;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            Missile missile = SeekerStateManager.ActiveAntennaMissile;
            if (missile == null || !ReferenceEquals(wb, missile) || missile._ap == null)
                return true;

            // Real target position only (never substitute AimPointGeoPosition during unlocked/coasting search).
            Vector3 objPos = obj.transform.position;
            bool testedLandPoint = false;
            if (__instance._strongestSensorEcho != null
                && __instance._strongestSensorEcho._objectBase == obj
                && obj is LandUnit)
            {
                Vector3 pt = obj.transform.TransformPoint(missile._currentTargetPoint._position);
                if (IsPositionInsideAntennaCone(ownPosition, pt, missile, narrowFOVDown))
                {
                    __result = true;
                    return false;
                }
                testedLandPoint = true;
            }

            __result = IsPositionInsideAntennaCone(ownPosition, objPos, missile, narrowFOVDown);
            if (!__result && testedLandPoint)
                __result = false;
            return false;
        }

        private static bool IsPositionInsideAntennaCone(
            Vector3 ownPos,
            Vector3 targetPos,
            Missile missile,
            bool narrowFOVDown)
        {
            AmmunitionParameters ap = missile._ap;
            Vector3 lookDir = SeekerStateManager.ActiveLookDirWorld;
            Vector3 fwd = missile.transform.forward;
            Vector3 to = targetPos - ownPos;

            if (SeekerStateManager.ActiveIsPoppingUp || ap._ignoreHeightDifferenceForTargetDist)
            {
                to.y = 0f;
                lookDir.y = 0f;
                fwd.y = 0f;
            }

            if (to.sqrMagnitude < 1e-6f)
                return true;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord fovRec)
                && fovRec.BallisticAbortActive)
            {
                return false;
            }

            float halfBeam = narrowFOVDown ? (ap._seekerFOV / 6f) : (ap._seekerFOV * 0.5f);
            float offHead = Vector3.Angle(lookDir, to);
            float offBore = Vector3.Angle(fwd, to);
            float hardEdge = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(
                SeekerStateManager.ActiveEffectiveGimbalHalfDeg, ap._seekerFOV);
            return offHead < halfBeam && offBore < hardEdge;
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.CalcEstimatedTargetPosition))]
    internal static class MissileEstimatedPositionCoastPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance._ap == null || __instance.IsDestroyed)
                return;

            if (__instance._flightStage == WeaponBase.FlightStage.Debris)
                return;

            // Blind 3D INS coast (LOAL/INS) or straight-line ballistic coast (LOBL) for IR/IIR missiles.
            if (SeekerStateManager.IsIrSeekerMissile(__instance) && !SeekerPlugin.YieldIrHooks && DynamicIrMod.DynamicIrConfig.EnableDynamicIR)
            {
                if (SeekerStateManager.IsTorpedoDeliveryShot(__instance))
                {
                    SeekerStateManager.StandDownIrSeekerForTorpedoDelivery(__instance);
                    return;
                }
                if (SeekerStateManager.TryGetIrRecord(__instance.UniqueID, out var irRec) && !irRec.Profile.IsExcludedNonThermal)
                {
                    if (irRec.Coast.IsCoasting && irRec.HasCoastPredictedGeoPos)
                    {
                        Vector3 predPos = irRec.CoastPredictedGeoPos.ToUnity();
                        __instance._currentKnownTargetPosition = predPos;
                        __instance._lastKnownTargetVelocity = SeekerStateManager.ToVector3(in irRec.Coast.FrozenVelU);
                        __instance.AimPointGeoPosition = irRec.CoastPredictedGeoPos;
                    }
                    else if (irRec.BallisticCoastActive)
                    {
                        Vector3 ballisticAhead = __instance.transform.position + __instance.transform.forward * 500f;
                        __instance._currentKnownTargetPosition = ballisticAhead;
                        __instance._lastKnownTargetVelocity = Vector3.zero;
                        __instance.AimPointGeoPosition = new GeoPosition(ballisticAhead);
                    }
                }
                return;
            }

            if (!SeekerStateManager.IsRfSeekerMissile(__instance))
                return;

            AmmunitionParameters ap = __instance._ap;
            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(__instance, in profile);
            if (rec == null)
                return;

            double now = GameTime.missionElapsedTime;
            rec.LastTouchTime = now;

            // Ballistic abort latch: force straight-ahead flight regardless of FlightStage, EW state,
            // or vanilla's 5 s terminal grace window, and ensure clean self-destruct even before TerminalApproach.
            if (rec.BallisticAbortActive)
            {
                Vector3 ballisticAhead = __instance.transform.position + __instance.transform.forward * 500f;
                __instance._currentKnownTargetPosition = ballisticAhead;
                __instance._lastKnownTargetVelocity = Vector3.zero;
                __instance.AimPointGeoPosition = new GeoPosition(ballisticAhead);

                float sdDelay = ap._selfDestructDelay > 0.1f ? ap._selfDestructDelay + 2f : 8f;
                if (__instance._flightStage != WeaponBase.FlightStage.TerminalApproach
                    && __instance._targetLost
                    && (now - __instance._targetLostTime) > sdDelay
                    && !__instance.IsDestroyed)
                {
                    DM.I(__instance.getName() + " self-destructed due to target lost");
                    DM.Log(__instance.FullIDData() + " is self-destructed due to target lost", DM.EventLogFilters.Destruction);
                    __instance.Destruction(__instance.transform.position, __instance.transform.rotation, null);
                }
                return;
            }

            // Never override EW terminal jamming, EW soft-kill wide-miss/lock-break, or passive HOJ.
            if (SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(__instance))
                return;

            if ((now - rec.LastHojTime) < 0.05)
                return;

            // Case 1: Mid-course dead-reckoning (before TerminalApproach, while seeker is not yet active) —
            // eliminate vanilla's live VisibleAltitude peek and apply published tactical IMU gyro drift.
            bool seekerActive = __instance._seeker != null && __instance._seeker.isActive();
            rec.IsSeekerActive = seekerActive;
            if (__instance._flightStage != WeaponBase.FlightStage.TerminalApproach && !seekerActive)
            {
                rec.IsEwJammed = false;
                ObjectBase midTarget = __instance.CurrentTarget ?? __instance.CurrentIntendedTargetObject;
                if (SeekerKinematicsHelpers.IsRadarTrackableTarget(midTarget))
                {
                    SeekerStateManager.UpdateTargetTelemetry(rec, __instance, midTarget, SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(__instance));
                    SeekerKinematicsHelpers.ObserveTargetForwardAspect(__instance, rec, midTarget);
                }

                bool isPureRadioCommand = ap._guidanceType == AmmunitionParameters.GuidanceType.None
                    && ap._midCourseCorrection != null
                    && ap._midCourseCorrection.IsRadioCommand;
                if (isPureRadioCommand)
                    return;

                ObjectBase tgt = __instance.CurrentTarget;
                if (tgt is LandUnit lu && !lu._isMobile)
                    return;

                // During initial rail/drop separation, snapshot live target kinematics without triggering premature blind INS.
                if (__instance._flightStage == WeaponBase.FlightStage.Launch
                    || __instance._flightStage == WeaponBase.FlightStage.DropFromAircraft)
                {
                    if (tgt != null && !tgt.IsDestroyed && !__instance.ConnectionLost.Value)
                    {
                        rec.Coast.UpdateMidCourseLiveTrack(
                            SeekerStateManager.ToVec3(__instance._currentKnownTargetPosition),
                            SeekerStateManager.ToVec3(__instance._lastKnownTargetVelocity),
                            now);
                        rec.SetMidCourseGeoAnchor(__instance._currentKnownTargetPosition);
                    }
                    return;
                }

                // BOL aimpoint (no target object exists to peek altitude from): preserve vanilla's
                // forward aimpoint extension while applying published/external IMU drift cleanly from unrotated InitialTargetGeoPosition.
                if (tgt == null)
                {
                    bool applyCustomDrift = profile.ImuProvenance == SeekerDataProvenance.External
                        || (!profile.HasExplicitInsDrift && profile.MidCourseInsDriftDegPerMin > 0f);
                    if (applyCustomDrift)
                    {
                        float driftVal = SeekerKinematicsHelpers.RefInsDriftValue != null
                            ? SeekerKinematicsHelpers.RefInsDriftValue(__instance)
                            : 0f;
                        double elapsed = now - __instance._launchTime;
                        float driftDeg = SeekerKinematicsMath.ComputeDriftAngleDeg(driftVal, profile.MidCourseInsDriftDegPerMin, elapsed);
                        Vec3 baseU = SeekerStateManager.ToVec3(__instance.InitialTargetGeoPosition.ToUnity());
                        if (MathF.Abs(driftDeg) > 1e-4f)
                        {
                            Vec3 launchU = SeekerStateManager.ToVec3(__instance._launchPosition.ToUnity());
                            Vec3 drifted = SeekerKinematicsMath.RotateHorizontalAroundOrigin(in launchU, in baseU, driftDeg);
                            __instance._currentKnownTargetPosition = SeekerStateManager.ToVector3(in drifted);
                        }
                        else
                        {
                            __instance._currentKnownTargetPosition = SeekerStateManager.ToVector3(in baseU);
                        }
                    }
                    return;
                }

                bool hasLiveLauncherGuidance = ap._midCourseCorrection != null
                    && ap._midCourseCorrection.AllowsLauncherGuidance
                    && !__instance.ConnectionLost.Value
                    && !__instance.ConnectionLostForever.Value
                    && SeekerKinematicsHelpers.IsRadarTrackableTarget(tgt);

                if (hasLiveLauncherGuidance)
                {
                    rec.Coast.UpdateMidCourseLiveTrack(
                        SeekerStateManager.ToVec3(__instance._currentKnownTargetPosition),
                        SeekerStateManager.ToVec3(__instance._lastKnownTargetVelocity),
                        now);
                    rec.SetMidCourseGeoAnchor(__instance._currentKnownTargetPosition);
                }
                else
                {
                    bool isRblWithLauncher = ap._midCourseCorrection != null
                        && ap._midCourseCorrection.AllowsLauncherGuidance
                        && __instance._initialSetTargetObject != null;
                    double driftOrigin = isRblWithLauncher ? __instance._lostGuidanceTime : __instance._launchTime;
                    float driftVal = SeekerKinematicsHelpers.RefInsDriftValue != null
                        ? SeekerKinematicsHelpers.RefInsDriftValue(__instance)
                        : 0f;
                    float imuRate = profile.MidCourseInsDriftDegPerMin;
                    float minSafeAltU = __instance._isTargetAirborne ? 0.05f : 0f;

                    bool wasFrozen = rec.Coast.MidCourseFrozen;
                    rec.SyncMidCourseAnchorFromGeo();
                    rec.Coast.EvaluateBlindMidCourse(
                        now,
                        SeekerStateManager.ToVec3(__instance._launchPosition.ToUnity()),
                        SeekerStateManager.ToVec3(__instance._currentKnownTargetPosition),
                        SeekerStateManager.ToVec3(__instance._lastKnownTargetVelocity),
                        driftOrigin,
                        driftVal,
                        imuRate,
                        minSafeAltU,
                        out Vec3 blindPos,
                        out Vec3 blindVel);
                    if (!rec.HasMidCourseFrozenGeoPos)
                        rec.SetMidCourseGeoAnchor(SeekerStateManager.ToVector3(in rec.Coast.MidCourseFrozenPosU));

                    __instance._currentKnownTargetPosition = SeekerStateManager.ToVector3(in blindPos);
                    __instance._lastKnownTargetVelocity = SeekerStateManager.ToVector3(in blindVel);
                    if (!wasFrozen && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] MIDCOURSE BLIND INS {rec.AmmoName}#{__instance.UniqueID} frozenAlt={blindPos.Y * SpearUnits.MetersPerUnity:F0}m imu={imuRate:F3}°/min");
                }
                return;
            }

            // Case 2: Active-seeker blind 3D INS coast / [DL CUE] whenever seeker is active with no live radar echo
            // (covers both TerminalApproach and early pitbull MaintainHeight/Loft stages).
            if (rec.Coast.IsCoasting && __instance._seeker._strongestSensorEcho == null)
            {
                __instance._currentKnownTargetPosition = rec.ResolveTerminalPredictedUnityPos();
                __instance._lastKnownTargetVelocity = SeekerStateManager.ToVector3(in rec.Coast.FrozenVelU);
            }
            else if (rec.CentroidActive && !rec.LockedCountermeasureActive)
            {
                // Resolution-cell overlap: pull aimpoint smoothly toward RCS-weighted target+chaff centroid.
                __instance._currentKnownTargetPosition += rec.CentroidOffsetWorld;
            }
        }
    }

    [HarmonyPatch]
    internal static class TerminalSelfDestructCoastGuardPatch
    {
        private static readonly FieldInfo FieldStateMissile = AccessTools.Field(
            typeof(Missile).GetNestedType("State", BindingFlags.NonPublic | BindingFlags.Public),
            "_missile");

        private static MethodBase TargetMethod()
        {
            Type taType = typeof(Missile).GetNestedType("TerminalApproach", BindingFlags.NonPublic | BindingFlags.Public);
            return taType?.GetMethod("CheckSelfDestruct", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }

        [HarmonyPrefix]
        private static bool Prefix(object __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || FieldStateMissile == null)
                return true;

            if (FieldStateMissile.GetValue(__instance) is not Missile missile)
                return true;

            // Never bypass vanilla's 10.0 s ConnectionLostForever guard.
            if (missile.ConnectionLostForever.Value)
                return true;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec)
                && !rec.BallisticAbortActive
                && rec.Coast.IsCoasting)
            {
                Vector3 toBasket = rec.ResolveTerminalPredictedUnityPos() - missile.transform.position;
                if (Vector3.Dot(toBasket, missile.transform.forward) > 0f)
                    return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(WeaponBase), "SeekerTargetLongLost")]
    internal static class WeaponSeekerTargetLongLostPatch
    {
        [HarmonyPostfix]
        private static void Postfix(WeaponBase __instance, ref bool __result)
        {
            if (!__result || !SeekerPlugin.IsActive)
                return;

            if (__instance is not Missile missile || missile.ConnectionLostForever.Value)
                return;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec)
                && !rec.BallisticAbortActive
                && rec.Coast.IsCoasting)
                __result = false;
            else if (!SeekerPlugin.YieldIrHooks
                && !SeekerStateManager.IsTorpedoDeliveryShot(missile)
                && SeekerStateManager.TryGetIrRecord(missile.UniqueID, out var irRec)
                && irRec.Profile.HasInsLoalMemory
                && irRec.Coast.IsCoasting)
                __result = false;
        }
    }
}
