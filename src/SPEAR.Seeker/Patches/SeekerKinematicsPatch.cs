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
            bool isPoppingUp)
        {
            Vector3 fwd = missile.transform.forward;
            if (desiredVec.sqrMagnitude < 1e-4f)
                return fwd;

            Vector3 from = fwd;
            Vector3 to = desiredVec;
            if (isPoppingUp)
            {
                from.y = 0f;
                to.y = 0f;
            }

            if (to.sqrMagnitude < 1e-4f)
                return fwd;

            float angle = Vector3.Angle(from, to);
            if (angle <= effectiveGimbalHalfDeg || angle < 1e-4f)
                return desiredVec.normalized;

            // Clamp smoothly to the physical gimbal stop rather than snapping back to boresight.
            float t = effectiveGimbalHalfDeg / angle;
            Vector3 clamped = Vector3.Slerp(from.normalized, to.normalized, t);
            return clamped.sqrMagnitude > 1e-6f ? clamped.normalized : fwd;
        }

        internal static bool HasLiveDatalinkTrack(Missile missile, ObjectBase target)
        {
            if (missile == null || target == null || target.IsDestroyed)
                return false;

            AmmunitionParameters ap = missile._ap;
            if (ap == null || ap._midCourseCorrection == null || !ap._midCourseCorrection.IsDatalink)
                return false;

            if (missile.ConnectionLost.Value || missile.ConnectionLostForever.Value)
                return false;

            if (missile._taskforce?.PlottingTable?.VehicleForObject(target) != null)
                return true;

            if (missile._launchPlatform != null && !missile._launchPlatform.IsDestroyed &&
                missile._launchPlatform.PlottingTable?.VehicleForObject(target) != null)
                return true;

            return false;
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

            if (!SeekerStateManager.IsPhase1RfMissile(missile))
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
                    $"[Seeker][P2] Launch {ap._ammunitionFileName}#{missile.UniqueID} ({mode}, slot={slot}, swarm={profile.HasCollaborativeSwarm}, gimbal=±{profile.EffectiveGimbalHalfDeg:F0}° {profile.GimbalProvenance}, imu={profile.MidCourseInsDriftDegPerMin:F3}°/min {profile.ImuProvenance})");
            }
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
            if (wb is not Missile missile || !SeekerStateManager.IsPhase1RfMissile(missile))
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec == null)
                return;

            __state.Active = true;
            __state.Missile = missile;
            __state.Profile = profile;
            __state.Record = rec;

            float effectiveGimbalHalf = SeekerConfig.EnableGimbalAndAntennaPhysics
                ? profile.EffectiveGimbalHalfDeg
                : Mathf.Max(missile._ap._seekerGimbalFOV, missile._ap._seekerFOV) * 0.5f;

            if (SeekerConfig.EnableGimbalAndAntennaPhysics)
            {
                __state.OrigGimbalFov = missile._ap._seekerGimbalFOV;
                missile._ap._seekerGimbalFOV = effectiveGimbalHalf * 2f;
                __state.SwappedGimbal = true;
            }

            if (SeekerConfig.EnableBlindInsCoastAndDrift && !SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(missile))
            {
                // Suppress vanilla's flat 2.0 s stale-echo carry-over so blind 3D INS coast activates immediately on loss.
                if (SeekerKinematicsHelpers.RefTargetLastSeenTime != null)
                    SeekerKinematicsHelpers.RefTargetLastSeenTime(__instance) = -1000.0;

                // Never let vanilla peek at live _lastTrackedObject.transform.position while unlocked/coasting.
                if (__instance._strongestSensorEcho == null && SeekerKinematicsHelpers.RefLastTrackedObject != null)
                    SeekerKinematicsHelpers.RefLastTrackedObject(__instance) = null;
            }

            if (SeekerConfig.EnableGimbalAndAntennaPhysics || SeekerConfig.EnableBlindInsCoastAndDrift)
            {
                bool isPop = missile._poppingUp || missile._hasPoppedUp;
                Vector3 missilePos = missile.getUnityPosition();
                Vector3 desiredLook;

                if (__instance._strongestSensorEcho?._objectBase != null && !__instance._strongestSensorEcho._objectBase.IsDestroyed)
                {
                    desiredLook = __instance._strongestSensorEcho._objectBase.transform.position - missilePos;
                }
                else if (SeekerConfig.EnableBlindInsCoastAndDrift && rec.Coast.IsCoasting)
                {
                    desiredLook = SeekerStateManager.ToVector3(in rec.Coast.PredictedPosU) - missilePos;
                }
                else
                {
                    desiredLook = missile.AimPointGeoPosition.ToUnity() - missilePos;
                }

                SeekerStateManager.ActiveAntennaScopeActive = true;
                SeekerStateManager.ActiveAntennaMissile = missile;
                SeekerStateManager.ActiveLookDirWorld = SeekerKinematicsHelpers.ResolveClampedLookDirection(
                    missile, desiredLook, effectiveGimbalHalf, isPop);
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

            // 1. Respect EW terminal jamming, EW soft-kill wide-miss / lock-break, and passive HOJ without overwriting.
            bool hojActive = (now - rec.LastHojTime) < 0.05;
            bool ewJammed = SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(missile);
            if (hojActive || ewJammed)
            {
                rec.Coast.CancelCoast(clearPriorLock: ewJammed);
                rec.IsGimbalLimited = false;
                rec.PrevIsGimbalLimited = false;
                return;
            }

            // 2. Secondary: Pre-Launch BOL Search-Box Stagger (conventional AShMs) & LRASM Collaborative Swarm.
            if (SeekerConfig.EnablePreLaunchBolSalvoSpread
                && __instance._lockedOnCountermeasure == null
                && !missile._isTargetAirborne
                && !missile._inMissileGroup
                && !missile._wasInMissileGroup
                && missile._ap._maxGroupSize <= 1
                && __instance._sensorEchoesInRange != null
                && __instance._sensorEchoesInRange.Count >= (profile.HasCollaborativeSwarm ? 1 : 2))
            {
                ApplyBolOrSwarmSelection(__instance, missile, in profile, rec);
            }

            // 3. Gimbal telemetry against locked or intended target.
            bool isPop = missile._poppingUp || missile._hasPoppedUp;
            ObjectBase inspectTarget = __instance._strongestSensorEcho?._objectBase ?? missile.CurrentIntendedTargetObject;
            if (inspectTarget != null && !inspectTarget.IsDestroyed)
            {
                float offBore = SeekerKinematicsHelpers.ComputeOffBoresightDeg(missile, inspectTarget.transform.position, isPop);
                rec.LastOffBoresightDeg = offBore;
                rec.TargetName = inspectTarget.DisplayNameShort ?? string.Empty;
                rec.SlantRangeNm = (inspectTarget.transform.position - missile.transform.position).magnitude * SpearUnits.NmiPerUnity;
                rec.TargetAltMeters = inspectTarget.AltitudeOverClutter * SpearUnits.MetersPerUnity;

                float gimbalEdge = profile.EffectiveGimbalHalfDeg + missile._ap._seekerFOV * 0.5f;
                bool gimbalLim = SeekerConfig.EnableGimbalAndAntennaPhysics
                    && __instance._strongestSensorEcho == null
                    && offBore >= gimbalEdge;
                if (gimbalLim && !rec.PrevIsGimbalLimited)
                {
                    SeekerStateManager.GimbalLimitEvents++;
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker][P2] ARH GIMBAL LIMIT {rec.AmmoName}#{missile.UniqueID} offBore={offBore:F1}° >= {gimbalEdge:F1}° (±{profile.EffectiveGimbalHalfDeg:F0}° {profile.GimbalProvenance})");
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
            if (strongest != null && strongest._objectBase != null && !strongest._objectBase.IsDestroyed)
            {
                ObjectBase locked = strongest._objectBase;
                bool reacquired = rec.Coast.BeginOrUpdateLock(
                    SeekerStateManager.ToVec3(locked.transform.position),
                    SeekerStateManager.ToVec3(locked.UnityVelocityVector));
                if (reacquired)
                {
                    rec.LastReacquireTime = now;
                    SeekerStateManager.ReacquireSuccessEvents++;
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker][P2] ARH REACQ {rec.AmmoName}#{missile.UniqueID} -> {locked.DisplayNameShort}");
                }
                if (__instance._firstLockedOnTarget == null)
                    __instance._firstLockedOnTarget = locked;
            }
            else if (SeekerConfig.EnableBlindInsCoastAndDrift && rec.Coast.HasPriorLock)
            {
                ObjectBase intended = missile.CurrentIntendedTargetObject;
                if (intended != null && intended.IsDestroyed)
                {
                    rec.Coast.CancelCoast(clearPriorLock: true);
                    return;
                }

                bool hasDlCue = SeekerKinematicsHelpers.HasLiveDatalinkTrack(missile, intended);
                Vec3 dlPos = hasDlCue ? SeekerStateManager.ToVec3(intended.transform.position) : default;
                Vec3 dlVel = hasDlCue ? SeekerStateManager.ToVec3(intended.UnityVelocityVector) : default;

                float driftVal = SeekerKinematicsHelpers.RefInsDriftValue != null
                    ? SeekerKinematicsHelpers.RefInsDriftValue(missile)
                    : 0f;
                float imuRate = profile.MidCourseInsDriftDegPerMin;

                bool wasCoasting = rec.Coast.IsCoasting;
                bool wasDlCued = rec.Coast.DatalinkCued;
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
                    out bool justEnteredCoast);

                if (stillCoasting)
                {
                    if (justEnteredCoast)
                    {
                        SeekerStateManager.InsCoastEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo($"[Seeker][P2] ARH COAST START {rec.AmmoName}#{missile.UniqueID} dlCue={hasDlCue} imu={imuRate:F3}°/min");
                    }
                    if (hasDlCue && (justEnteredCoast || !wasDlCued))
                    {
                        SeekerStateManager.DatalinkCueEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo($"[Seeker][P2] ARH [DL CUE] {rec.AmmoName}#{missile.UniqueID} -> {intended?.DisplayNameShort}");
                    }
                }
                else if (wasCoasting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                {
                    SeekerPlugin.Log.LogInfo($"[Seeker][P2] ARH COAST EXPIRED {rec.AmmoName}#{missile.UniqueID}");
                }
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(ArhState __state)
        {
            if (__state.SwappedGimbal && __state.Missile != null && __state.Missile._ap != null)
                __state.Missile._ap._seekerGimbalFOV = __state.OrigGimbalFov;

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
                if (echo == null || echo._objectBase == null || echo._objectBase.IsDestroyed)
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
                bool isSinking = obj.Compartments != null && obj.Compartments._isSinking;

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
                                $"[Seeker][P2] {(profile.HasCollaborativeSwarm ? "SWARM" : "BOL GATE")} {rec.AmmoName}#{missile.UniqueID} slot={rec.SalvoSlotIndex} -> {chosen._objectBase.DisplayNameShort} (from {count} ships; vanilla strongest was {prevLocked?.DisplayNameShort ?? "none"})");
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
            if (!SeekerPlugin.IsActive || !SeekerConfig.EnableGimbalAndAntennaPhysics || __instance == null || __instance._ap == null)
                return;

            if (!SeekerStateManager.IsPhase1RfMissile(__instance))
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

            float halfBeam = narrowFOVDown ? (ap._seekerFOV / 6f) : (ap._seekerFOV * 0.5f);
            float offHead = Vector3.Angle(lookDir, to);
            float offBore = Vector3.Angle(fwd, to);
            return offHead < halfBeam && offBore < (SeekerStateManager.ActiveEffectiveGimbalHalfDeg + halfBeam);
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.CalcEstimatedTargetPosition))]
    internal static class MissileEstimatedPositionCoastPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || !SeekerConfig.EnableBlindInsCoastAndDrift || __instance == null || __instance._ap == null || __instance.IsDestroyed)
                return;

            if (__instance._flightStage == WeaponBase.FlightStage.Debris)
                return;

            if (!SeekerStateManager.IsPhase1RfMissile(__instance))
                return;

            // Never override EW terminal jamming, EW soft-kill wide-miss/lock-break, or passive HOJ.
            if (SeekerKinematicsHelpers.IsEwTerminalJammedOrSoftKilled(__instance))
                return;

            AmmunitionParameters ap = __instance._ap;
            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(__instance, in profile);
            if (rec == null)
                return;

            double now = GameTime.missionElapsedTime;
            rec.LastTouchTime = now;
            if ((now - rec.LastHojTime) < 0.05)
                return;

            // Case 1: Mid-course dead-reckoning (before TerminalApproach, while seeker is not yet active) —
            // eliminate vanilla's live VisibleAltitude peek and apply published tactical IMU gyro drift.
            bool seekerActive = __instance._seeker != null && __instance._seeker.isActive();
            if (__instance._flightStage != WeaponBase.FlightStage.TerminalApproach && !seekerActive)
            {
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
                    && !tgt.IsDestroyed;

                if (hasLiveLauncherGuidance)
                {
                    rec.Coast.UpdateMidCourseLiveTrack(
                        SeekerStateManager.ToVec3(__instance._currentKnownTargetPosition),
                        SeekerStateManager.ToVec3(__instance._lastKnownTargetVelocity),
                        now);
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

                    __instance._currentKnownTargetPosition = SeekerStateManager.ToVector3(in blindPos);
                    __instance._lastKnownTargetVelocity = SeekerStateManager.ToVector3(in blindVel);
                    if (!wasFrozen && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker][P2] MIDCOURSE BLIND INS {rec.AmmoName}#{__instance.UniqueID} frozenAlt={blindPos.Y * SpearUnits.MetersPerUnity:F0}m imu={imuRate:F3}°/min");
                }
                return;
            }

            // Case 2: Active-seeker blind 3D INS coast / [DL CUE] whenever seeker is active with no live radar echo
            // (covers both TerminalApproach and early pitbull MaintainHeight/Loft stages).
            if (rec.Coast.IsCoasting && __instance._seeker._strongestSensorEcho == null)
            {
                __instance._currentKnownTargetPosition = SeekerStateManager.ToVector3(in rec.Coast.PredictedPosU);
                __instance._lastKnownTargetVelocity = SeekerStateManager.ToVector3(in rec.Coast.FrozenVelU);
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
            if (!SeekerPlugin.IsActive || !SeekerConfig.EnableBlindInsCoastAndDrift || __instance == null || FieldStateMissile == null)
                return true;

            if (FieldStateMissile.GetValue(__instance) is not Missile missile)
                return true;

            // Never bypass vanilla's 10.0 s ConnectionLostForever guard.
            if (missile.ConnectionLostForever.Value)
                return true;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec) && rec.Coast.IsCoasting)
                return false;

            return true;
        }
    }

    [HarmonyPatch(typeof(WeaponBase), "SeekerTargetLongLost")]
    internal static class WeaponSeekerTargetLongLostPatch
    {
        [HarmonyPostfix]
        private static void Postfix(WeaponBase __instance, ref bool __result)
        {
            if (!__result || !SeekerPlugin.IsActive || !SeekerConfig.EnableBlindInsCoastAndDrift)
                return;

            if (__instance is not Missile missile || missile.ConnectionLostForever.Value)
                return;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec) && rec.Coast.IsCoasting)
                __result = false;
        }
    }

    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.onRelocate))]
    internal static class SeekerOnRelocatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SeekerBase __instance, Vector3 deltaPos)
        {
            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            if (SeekerKinematicsHelpers.RefSeekerAmmo(__instance) is Missile missile &&
                SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec))
            {
                rec.Coast.ApplyRelocation(SeekerStateManager.ToVec3(deltaPos));
            }
        }
    }
}
