#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Patches;
using DynamicEwMod.State;
using DynamicRcsMod.Core;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;
using CoreIrSeekerProfile = SPEAR.Core.IrSeekerProfile;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Single unified RF countermeasure lock gate for SPEAR (ARH, SARH, RadioCommand).
    /// Suppresses vanilla's random chaff dice rolls, 35s lockout, 300s permanent ignore list,
    /// player-only spoof caps, and SARH/Command straight-line raycast chaff triggers so physical
    /// resolution-cell competition owns all RF chaff/decoy outcomes.
    /// Strictly leaves IRSeeker, RadiationSeeker (true ARMs), TVSeeker, LaserSeeker, and torpedoes untouched.
    /// </summary>
    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.CheckCountermeasureLock), new[] { typeof(ObjectBase) })]
    internal static class RfChaffCheckCountermeasurePatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        [HarmonyPrefix]
        private static bool Prefix(SeekerBase __instance, ObjectBase obj, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || obj == null || RefSeekerAmmo == null)
                return true;

            // Handle IR/IIR seekers in the same unified gate (zero duplicate Harmony attributes).
            if (RefSeekerAmmo(__instance) is Missile irMissile && __instance is IRSeeker)
            {
                if (SeekerPlugin.YieldIrHooks || !DynamicIrMod.DynamicIrConfig.EnableDynamicIR)
                    return true;

                if (SeekerStateManager.IsTorpedoDeliveryShot(irMissile))
                {
                    __result = false;
                    return false;
                }

                if (obj._type != ObjectBase.ObjectType.Chaff && obj._type != ObjectBase.ObjectType.Decoy)
                    return true;

                CoreIrSeekerProfile irProf = SeekerStateManager.ResolveIrProfile(irMissile._ap);
                if (irProf.IsExcludedNonThermal)
                    return true;

                // QA overrides remain honored.
                if (DM._chaffOverride == 1)
                {
                    __instance._lockedOnCountermeasure = obj;
                    __instance._keepTarget = false;
                    __instance._firstLockedOnTarget = null;
                    irMissile._wasSpoofed = true;
                    irMissile._taskforce?.RecordWeaponChaffed(irMissile);
                    __result = true;
                    return false;
                }
                if (DM._chaffOverride == 2)
                {
                    __instance._lockedOnCountermeasure = null;
                    __result = false;
                    return false;
                }

                // Preserve active physical IR decoy capture until PhysicalIrFlarePatch clears it.
                if (obj == __instance._lockedOnCountermeasure)
                {
                    __result = true;
                    return false;
                }

                // Defer to zero-dice physical flare/decoy competition in PhysicalIrFlarePatch.
                __result = false;
                return false;
            }

            // Only intercept RF missile seekers; leave ARM, TV, Laser, and Torpedo seekers untouched.
            if (RefSeekerAmmo(__instance) is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return true;

            if (obj._type != ObjectBase.ObjectType.Chaff && obj._type != ObjectBase.ObjectType.Decoy)
                return true;

            // QA overrides remain honored.
            if (DM._chaffOverride == 1)
            {
                __instance._lockedOnCountermeasure = obj;
                __instance._keepTarget = false;
                __instance._firstLockedOnTarget = null;
                missile._wasSpoofed = true;
                missile._taskforce?.RecordWeaponChaffed(missile);
                DM.Log($"<color=cyan>SPOOF</color>: {missile.FullIDData()} locked onto {obj.getUIDAndName()} (chaff override)", DM.EventLogFilters.Chaff);
                __result = true;
                return false;
            }

            if (DM._chaffOverride == 2)
            {
                __instance._lockedOnCountermeasure = null;
                __result = false;
                return false;
            }

            // Preserve an active physical countermeasure capture until the physical solver clears it.
            if (obj == __instance._lockedOnCountermeasure)
            {
                __result = true;
                return false;
            }

            // Defer to physical resolution-cell competition without adding obj to _ignoredObjects or tripping 35s lockout.
            __result = false;
            return false;
        }
    }

    /// <summary>
    /// Overrides vanilla's 0-arg CheckCountermeasureLock() for RF seekers so an active physical
    /// chaff/decoy capture is maintained across the seeker's full gimbal cone rather than being
    /// prematurely wiped whenever the cloud exceeds narrow SeekerFOV/2 (e.g., +/-5 deg on Harpoon).
    /// </summary>
    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.CheckCountermeasureLock), new Type[0])]
    internal static class RfChaffMaintainLockPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SeekerBase, List<ObjectBase>> RefPotentialContacts =
            AccessTools.FieldRefAccess<SeekerBase, List<ObjectBase>>("_potentialContacts");

        [HarmonyPrefix]
        private static bool Prefix(SeekerBase __instance, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || RefSeekerAmmo == null || RefPotentialContacts == null)
                return true;

            if (__instance._lockedOnCountermeasure == null)
                return true;

            // Preserve IR physical decoy lock across full gimbal cone without clearing CurrentIntendedTargetObject
            // for LOAL/INS IR missiles (fixes vanilla SeekerBase.cs:629 bug).
            if (RefSeekerAmmo(__instance) is Missile irMissile && __instance is IRSeeker)
            {
                if (SeekerPlugin.YieldIrHooks || !DynamicIrMod.DynamicIrConfig.EnableDynamicIR)
                    return true;

                if (SeekerStateManager.IsTorpedoDeliveryShot(irMissile))
                {
                    SeekerStateManager.StandDownIrSeekerForTorpedoDelivery(irMissile, __instance as IRSeeker);
                    __result = false;
                    return false;
                }

                if (__instance._lockedOnCountermeasure is not ChaffCloud irCloud)
                    return true;

                CoreIrSeekerProfile irProf = SeekerStateManager.ResolveIrProfile(irMissile._ap);
                if (irProf.IsExcludedNonThermal)
                    return true;

                if (PhysicalIrFlarePatch.IsDecoyStillMaintainable(irCloud, irMissile, in irProf, out _, out _))
                {
                    List<ObjectBase> contacts = RefPotentialContacts(__instance);
                    if (contacts != null)
                        contacts.Add(irCloud);
                    __result = true;
                    return false;
                }

                __instance._lockedOnCountermeasure = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnTarget = null;
                // Do NOT wipe irMissile.CurrentIntendedTargetObject for LOAL/INS IR missiles.
                __result = false;
                return false;
            }

            if (RefSeekerAmmo(__instance) is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return true;

            if (__instance._lockedOnCountermeasure is not ChaffCloud lockedCloud)
                return true;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec != null && rec.BallisticAbortActive)
            {
                __instance._lockedOnCountermeasure = null;
                __result = false;
                return false;
            }

            bool isSarh = __instance._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming;
            float maxRangeU = isSarh ? missile._ap._seekerPassiveRange : missile._ap._seekerActiveRange;

            if (PhysicalChaffHelpers.IsCloudStillMaintainable(lockedCloud, missile, in profile, maxRangeU, out _))
            {
                List<ObjectBase> contacts = RefPotentialContacts(__instance);
                if (contacts != null)
                    contacts.Add(lockedCloud);
                __result = true;
                return false;
            }

            // Cloud decayed, passed CPA, or left gimbal cone -> drop cleanly and sever/abort if target is passed or out of cone.
            PhysicalChaffHelpers.DropCountermeasureAndCheckAbort(
                __instance, missile, lockedCloud, rec, in profile, GameTime.missionElapsedTime, isSarh);
            __result = false;
            return false;
        }
    }

    internal static class PhysicalChaffHelpers
    {
        internal const int MaxCandidates = 16;
        internal const float IlluminatorBeamHalfDeg = 4.5f;

        internal static void QueryEwTerminalState(
            Missile missile,
            ObjectBase target,
            SeekerTelemetryRecord rec,
            double now,
            out float deceptionPull,
            out float noiseDeg,
            out bool inPassiveHoj)
        {
            deceptionPull = 0f;
            noiseDeg = 0f;
            inPassiveHoj = (now - rec.LastHojTime) < 0.05;

            if (EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord ewRec))
            {
                deceptionPull = ewRec.DeceptionPullLevel;
                noiseDeg = ewRec.NoiseDegradationLevel;
                if (ewRec.InHojFallback)
                    inPassiveHoj = true;
            }

            // If target defensive ECM is actively transmitting co-band before TerminalApproach ramps up,
            // grant a generation-scaled synergy floor (older seekers are more easily pulled by basic DECM).
            if (target != null && ChaffSynergyPatch.HasActiveCoBandDefensiveEcm(target, missile))
            {
                float genFloor = rec.Profile.Generation switch
                {
                    RfSeekerGeneration.ConicalScan => 0.22f,
                    RfSeekerGeneration.EarlyMonopulsePd => 0.16f,
                    RfSeekerGeneration.ModernMonopulsePd => 0.10f,
                    RfSeekerGeneration.AesaDigital => 0.05f,
                    _ => 0.10f
                };
                if (deceptionPull < genFloor)
                {
                    deceptionPull = genFloor;
                }
            }
        }

        internal static float ResolveLiveTargetRcsSqm(ObjectBase target, Vector3 sensorPos, Missile missile)
        {
            if (target == null)
                return 1f;

            float baseRcs = target._sensorData != null && target._sensorData._maxRCS > 0.001f
                ? target._sensorData._maxRCS
                : (target.isAirTarget() ? 10f : 5000f);

            float liveRcs = DynamicRcsManager.EvaluateDynamicRcs(
                target, sensorPos, baseRcs, baseRcs, "SeekerChaff", missile);
            return liveRcs > 0.001f ? liveRcs : baseRcs;
        }

        internal static float ResolveCompetitionTargetRcsSqm(ObjectBase target, float liveTargetRcsSqm)
        {
            if (target == null || target.isAirTarget())
                return liveTargetRcsSqm;

            float baseRcs = target._sensorData != null && target._sensorData._maxRCS > 0.001f
                ? target._sensorData._maxRCS
                : 100f;
            return ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(baseRcs, liveTargetRcsSqm);
        }

        internal static bool IsCloudStillMaintainable(
            ChaffCloud cloud,
            Missile missile,
            in RfSeekerProfile profile,
            float maxSeekerRangeU,
            out float effectiveRcsSqm)
        {
            effectiveRcsSqm = 0f;
            if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                return false;

            double now = GameTime.missionElapsedTime;
            Vec3 cloudVelU = default;
            if (ChaffCloudManager.TryGetEntry(cloud.UniqueID, out ChaffCloudEntry entry))
            {
                float age = (float)Math.Max(0.0, now - entry.State.LaunchTime);
                effectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, age);
                float minMaintain = entry.State.IsAirborne ? 1.5f : 350f;
                if (effectiveRcsSqm < minMaintain)
                    return false;
                cloudVelU = entry.State.VelocityU;
            }
            else
            {
                return false;
            }

            Vector3 toCloud = cloud.transform.position - missile.transform.position;
            float distU = toCloud.magnitude;
            if (maxSeekerRangeU > 0f && distU > maxSeekerRangeU)
                return false;

            bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
            float chaffEdge = SeekerKinematicsMath.ComputeChaffGimbalEdgeDeg(
                profile.EffectiveGimbalHalfDeg, missile._ap._seekerFOV);
            return !SeekerKinematicsMath.HasPassedCountermeasureCpa(
                SeekerStateManager.ToVec3(missile.transform.position),
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                SeekerStateManager.ToVec3(missile.transform.forward),
                SeekerStateManager.ToVec3(cloud.transform.position),
                in cloudVelU,
                chaffEdge,
                horizontalOnly: isPop);
        }

        internal static void DropCountermeasureAndCheckAbort(
            SeekerBase seeker,
            Missile missile,
            ChaffCloud droppedCloud,
            SeekerTelemetryRecord rec,
            in RfSeekerProfile profile,
            double now,
            bool isSarh)
        {
            if (droppedCloud != null && rec != null)
                rec.MarkChaffPassed(droppedCloud.UniqueID);

            if (seeker != null)
            {
                seeker._lockedOnCountermeasure = null;
                seeker._strongestSensorEcho = null;
                seeker._lockedOnTarget = null;
            }

            if (rec != null)
            {
                rec.LockedCountermeasureActive = false;
                rec.LockedCountermeasureIsRepeater = false;
                rec.LockedCountermeasureEwAssisted = false;
                rec.LockedCountermeasureUid = 0;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
            }

            ObjectBase origTarget = (rec != null ? rec.OriginalTargetBeforeChaff : null)
                ?? missile.CurrentIntendedTargetObject;
            bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
            float hardEdge = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(
                profile.EffectiveGimbalHalfDeg, missile._ap._seekerFOV);

            bool shouldAbort = false;
            string abortReason = "chaff pass";
            if (!SeekerKinematicsHelpers.IsRadarTrackableTarget(origTarget))
            {
                if (missile._isTargetAirborne)
                {
                    shouldAbort = true;
                    abortReason = "chaff pass with no airborne target";
                }
            }
            else
            {
                if (SeekerKinematicsHelpers.IsTargetBehindBeam(missile, origTarget, isPop))
                {
                    shouldAbort = true;
                    abortReason = "chaff pass, target behind 90° beam";
                }
                else if (missile._isTargetAirborne && !isSarh && profile.PostPitbullDatalink == PostPitbullDatalinkKind.None)
                {
                    float offBore = SeekerKinematicsHelpers.ComputeOffBoresightDeg(
                        missile, origTarget.transform.position, isPop);
                    if (offBore >= hardEdge)
                    {
                        shouldAbort = true;
                        abortReason = $"chaff pass, target outside ±{hardEdge:F0}° gimbal with no post-pitbull DL";
                    }
                }
            }

            if (shouldAbort && rec != null)
            {
                SeekerKinematicsHelpers.TriggerBallisticAbort(missile, rec, now, abortReason);
            }
            else if (isSarh && seeker is SemiActiveRadarSeeker sarhSeeker && SeekerKinematicsHelpers.IsRadarTrackableTarget(origTarget))
            {
                sarhSeeker.setCurrentTarget(origTarget);
            }
            else if (!isSarh)
            {
                // Push unlocked ARH aimpoint straight ahead along boresight (zero-cheat forward search,
                // no peeking at origTarget) so TerminalApproach does not trip a spurious 180 deg yaw
                // target-lost on the passed chaff cloud or pull the search beam backward.
                Vector3 forwardAim = missile.transform.position + missile.transform.forward * 500f;
                missile._currentKnownTargetPosition = forwardAim;
                missile._lastKnownTargetVelocity = Vector3.zero;
                missile.AimPointGeoPosition = new GeoPosition(forwardAim);
            }
        }

        internal static void LogCentroidPullIfVerbose(
            string guidanceKind,
            Missile missile,
            ObjectBase target,
            ChaffCloud cloud,
            SeekerTelemetryRecord rec,
            float weight01,
            Vector3 offsetWorld,
            double now,
            bool entering)
        {
            if (!SeekerConfig.VerboseLogging || SeekerPlugin.Log == null || missile == null || rec == null)
                return;
            if (!entering && (now - rec.LastCentroidLogTime) < 1.0)
                return;

            rec.LastCentroidLogTime = now;
            float offsetM = offsetWorld.magnitude * SpearUnits.MetersPerUnity;
            float rangeNm = target != null
                ? (target.transform.position - missile.transform.position).magnitude * SpearUnits.NmiPerUnity
                : 0f;
            string tgtName = target != null ? target.DisplayNameShort : "none";
            int cloudUid = cloud != null ? cloud.UniqueID : 0;
            SeekerPlugin.Log.LogInfo(
                $"[Seeker] {guidanceKind} CENTROID PULL {rec.AmmoName}#{missile.UniqueID} -> {tgtName} offset={offsetM:F1}m w={weight01:F2} cloud=#{cloudUid} rng={rangeNm:F2}nm");
        }

        internal static void LogCentroidClearIfVerbose(
            string guidanceKind,
            Missile missile,
            ObjectBase target,
            SeekerTelemetryRecord rec,
            double now)
        {
            if (!SeekerConfig.VerboseLogging || SeekerPlugin.Log == null || missile == null || rec == null)
                return;
            rec.LastCentroidLogTime = now;
            float rangeNm = target != null
                ? (target.transform.position - missile.transform.position).magnitude * SpearUnits.NmiPerUnity
                : 0f;
            string tgtName = target != null ? target.DisplayNameShort : "none";
            SeekerPlugin.Log.LogInfo(
                $"[Seeker] {guidanceKind} CENTROID CLEAR {rec.AmmoName}#{missile.UniqueID} -> {tgtName} rng={rangeNm:F2}nm");
        }

        internal static SensorEcho BuildCloudEcho(ChaffCloud cloud, Missile missile, float effectiveRcsSqm)
        {
            SensorEcho echo = Globals._sensorEchoes.getFreeInstance();
            echo._objectUID = cloud.UniqueID;
            echo._objectBase = cloud;
            echo._unityPosition = cloud.transform.position;
            echo._unitySpeedVector = ChaffCloudManager.TryGetEntry(cloud.UniqueID, out var entry)
                ? SeekerStateManager.ToVector3(in entry.State.VelocityU)
                : Vector3.zero;
            float distU = (cloud.transform.position - missile.transform.position).magnitude;
            echo._distanceToSensorInM = distU * SpearUnits.MetersPerUnity;
            echo._rcs = effectiveRcsSqm;
            echo._signalValue = effectiveRcsSqm;
            return echo;
        }

        internal static void RecordCaptureAndLog(
            Missile missile,
            SeekerTelemetryRecord rec,
            ChaffCloud cloud,
            in ChaffCompetitionResult res,
            string guidanceKind)
        {
            bool newCapture = !rec.LockedCountermeasureActive || rec.LockedCountermeasureUid != cloud.UniqueID;
            rec.LockedCountermeasureActive = true;
            rec.LockedCountermeasureIsRepeater = res.IsActiveRepeater;
            rec.LockedCountermeasureEwAssisted = res.EwAssisted;
            rec.LockedCountermeasureUid = cloud.UniqueID;
            rec.CentroidActive = false;
            rec.CentroidOffsetWorld = Vector3.zero;

            if (!newCapture)
                return;

            if (res.IsActiveRepeater)
                SeekerStateManager.ActiveRepeaterCaptureEvents++;
            else
                SeekerStateManager.ChaffCaptureEvents++;

            if (res.EwAssisted)
            {
                SeekerStateManager.EwAssistedChaffEvents++;
                EwTerminalState.TotalChaffSynergySpoofs++;
            }

            missile._taskforce?.RecordWeaponChaffed(missile);

            string tag = res.EwAssisted
                ? "<color=cyan>JAM+CHAFF SEDUCTION</color>"
                : (res.IsActiveRepeater ? "<color=cyan>RF DECOY</color>" : "<color=cyan>CHAFF</color>");

            DM.Log(
                $"{tag}: {missile.FullIDData()} ({guidanceKind}) captured by {cloud.getUIDAndName()} " +
                $"(sig {res.BestCloudEffectiveReturn:0.##E+0} > tgt {res.TargetEffectiveReturn:0.##E+0})",
                DM.EventLogFilters.Chaff);

            if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] {guidanceKind} {(res.IsActiveRepeater ? "DECOY" : "CHAFF")} CAPTURE " +
                    $"{rec.AmmoName}#{missile.UniqueID} -> {cloud.getUIDAndName()} (ew={res.EwAssisted}, sigRatio={res.BestCloudEffectiveReturn / Math.Max(1e-12f, res.TargetEffectiveReturn):F2}x)");
            }
        }

        internal static int GatherCandidates(
            Missile missile,
            SeekerTelemetryRecord rec,
            in RfSeekerProfile profile,
            Vector3 seekerPos,
            float maxRangeU,
            Vector3 trackedTargetDirUnit,
            Vector3? illumPos,
            Vector3? illumAxisUnit,
            float illumHalfDeg,
            double now,
            Span<ChaffCandidate> candidates,
            Span<int> cloudIndices)
        {
            IReadOnlyList<ChaffCloudEntry> active = ChaffCloudManager.ActiveClouds;
            int count = 0;
            bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
            float chaffEdge = SeekerKinematicsMath.ComputeChaffGimbalEdgeDeg(
                profile.EffectiveGimbalHalfDeg, missile._ap._seekerFOV);
            float antennaBeamHalfDeg = Mathf.Clamp(missile._ap._seekerFOV * 0.5f, 5.0f, 12.0f);
            bool hasTrackedDir = trackedTargetDirUnit.sqrMagnitude > 0.5f;
            Vec3 missilePosV = SeekerStateManager.ToVec3(missile.transform.position);
            Vec3 missileVelV = SeekerStateManager.ToVec3(missile.UnityVelocityVector);
            Vec3 missileFwdV = SeekerStateManager.ToVec3(missile.transform.forward);

            for (int i = 0; i < active.Count && count < candidates.Length; i++)
            {
                ChaffCloudEntry entry = active[i];
                ChaffCloud cloud = entry.Cloud;
                if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                    continue;
                if (!entry.State.Profile.HasRfReturn)
                    continue;
                if (rec != null && rec.IsChaffPassed(cloud.UniqueID))
                    continue;

                float age = (float)Math.Max(0.0, now - entry.State.LaunchTime);
                float rcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, age);
                if (rcsSqm <= 0.1f)
                    continue;

                Vector3 cloudPos = cloud.transform.position;
                Vector3 toCloud = cloudPos - seekerPos;
                float distU = toCloud.magnitude;
                if (distU < 1e-5f || (maxRangeU > 0f && distU > maxRangeU))
                    continue;

                // Seeker gimbal + CPA + active antenna beam cone check around the tracked target
                // (prevents drop-and-recapture oscillation and prevents orbiting stationary chaff clouds).
                if (missile._seeker != null && missile._seeker._guidanceType != AmmunitionParameters.GuidanceType.None)
                {
                    if (SeekerKinematicsMath.HasPassedCountermeasureCpa(
                        in missilePosV,
                        in missileVelV,
                        in missileFwdV,
                        SeekerStateManager.ToVec3(cloudPos),
                        in entry.State.VelocityU,
                        chaffEdge,
                        horizontalOnly: isPop))
                    {
                        continue;
                    }

                    if (hasTrackedDir)
                    {
                        Vector3 toCloudForBeam = toCloud;
                        Vector3 targetDirForBeam = trackedTargetDirUnit;
                        if (isPop)
                        {
                            toCloudForBeam.y = 0f;
                            targetDirForBeam.y = 0f;
                        }
                        if (toCloudForBeam.sqrMagnitude > 1e-6f && targetDirForBeam.sqrMagnitude > 1e-6f &&
                            Vector3.Angle(targetDirForBeam, toCloudForBeam) > antennaBeamHalfDeg)
                        {
                            continue;
                        }
                    }
                }
                else
                {
                    // Pure RadioCommand: never capture a chaff cloud the missile has already flown past.
                    if (SeekerKinematicsMath.HasPassedCountermeasureCpa(
                        in missilePosV,
                        in missileVelV,
                        in missileFwdV,
                        SeekerStateManager.ToVec3(cloudPos),
                        in entry.State.VelocityU,
                        chaffEdge,
                        horizontalOnly: false))
                    {
                        continue;
                    }
                }

                // Guiding illuminator beam cone check for SARH and RadioCommand.
                if (illumPos.HasValue && illumAxisUnit.HasValue)
                {
                    Vector3 fromIllum = cloudPos - illumPos.Value;
                    if (fromIllum.sqrMagnitude < 1e-6f)
                        continue;
                    float beamAngle = Vector3.Angle(illumAxisUnit.Value, fromIllum);
                    if (beamAngle > illumHalfDeg)
                        continue;
                }

                candidates[count] = new ChaffCandidate(
                    entry.CloudUid,
                    SeekerStateManager.ToVec3(cloudPos),
                    in entry.State.VelocityU,
                    rcsSqm,
                    entry.State.Profile.DopplerMatchFactor,
                    entry.State.Profile.IsActiveRepeater);
                cloudIndices[count] = i;
                count++;
            }

            return count;
        }
    }

    /// <summary>
    /// Runs zero-dice physical chaff/decoy resolution-cell competition for ActiveRadarSeeker
    /// right before ActiveRadarSeekerKinematicsPatch evaluates coast/reacquire.
    /// </summary>
    [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
    internal static class ArhPhysicalChaffCompetitionPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void Postfix(ActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            if (DM._chaffOverride == 2)
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec == null || rec.BallisticAbortActive)
                return;

            if (missile._ap._antiChaffBonus >= 0.999f && DM._chaffOverride != 1)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            double now = GameTime.missionElapsedTime;
            rec.LastChaffEvalTime = now;
            ChaffCloudManager.PruneDead();

            // 1. If already locked onto a physical chaff/decoy cloud, maintain lock until cloud decays, passes CPA, or leaves gimbal cone.
            if (__instance._lockedOnCountermeasure is ChaffCloud lockedCloud)
            {
                if (PhysicalChaffHelpers.IsCloudStillMaintainable(
                    lockedCloud, missile, in profile, missile._ap._seekerActiveRange, out float cloudRcs))
                {
                    SensorEcho cloudEcho = PhysicalChaffHelpers.BuildCloudEcho(lockedCloud, missile, cloudRcs);
                    __instance._strongestSensorEcho = cloudEcho;
                    __instance._lockedOnTarget = lockedCloud;
                    rec.LockedCountermeasureActive = true;
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                    return;
                }

                PhysicalChaffHelpers.DropCountermeasureAndCheckAbort(
                    __instance, missile, lockedCloud, rec, in profile, now, isSarh: false);
                return;
            }

            rec.LockedCountermeasureActive = false;
            rec.LockedCountermeasureUid = 0;

            if (ChaffCloudManager.ActiveCloudCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            SensorEcho targetEcho = __instance._strongestSensorEcho;
            if (targetEcho == null || !SeekerKinematicsHelpers.IsRadarTrackableTarget(targetEcho._objectBase))
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            ObjectBase target = targetEcho._objectBase;
            if (target is ChaffCloud)
                return;

            // Recover unscaled live RCS (ActiveRadarSeeker.cs:165 divided _rcs by rangeNm^2).
            float rangeNm = targetEcho._distanceToSensorInM / 1000f * 0.5399568f;
            float liveTargetRcs = (rangeNm > 0.01f && targetEcho._rcs > 0f)
                ? targetEcho._rcs * rangeNm * rangeNm
                : PhysicalChaffHelpers.ResolveLiveTargetRcsSqm(target, missile.transform.position, missile);

            Vector3 toTarget = target.transform.position - missile.transform.position;
            Vector3 trackedDir = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : missile.transform.forward;

            Span<ChaffCandidate> candidates = stackalloc ChaffCandidate[PhysicalChaffHelpers.MaxCandidates];
            Span<int> cloudIndices = stackalloc int[PhysicalChaffHelpers.MaxCandidates];
            int candidateCount = PhysicalChaffHelpers.GatherCandidates(
                missile, rec, in profile, missile.transform.position, missile._ap._seekerActiveRange,
                trackedDir, illumPos: null, illumAxisUnit: null, illumHalfDeg: 0f, now, candidates, cloudIndices);

            if (candidateCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            PhysicalChaffHelpers.QueryEwTerminalState(
                missile, target, rec, now, out float pull, out float noise, out bool inHoj);

            ChaffCompetitionResult res = ChaffPhysicsMath.EvaluateCellCompetition(
                in profile,
                SeekerStateManager.ToVec3(missile.transform.position),
                illumPosU: null,
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                SeekerStateManager.ToVec3(target.transform.position),
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                PhysicalChaffHelpers.ResolveCompetitionTargetRcsSqm(target, liveTargetRcs),
                target.isAirTarget(),
                candidates.Slice(0, candidateCount),
                pull,
                noise,
                inHoj,
                missile.UniqueID);

            if (res.Outcome == ChaffCompetitionOutcome.Target || res.BestCandidateIndex < 0)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                if (wasCentroid)
                    PhysicalChaffHelpers.LogCentroidClearIfVerbose("ARH", missile, target, rec, now);
                return;
            }

            ChaffCloudEntry winnerEntry = ChaffCloudManager.ActiveClouds[cloudIndices[res.BestCandidateIndex]];
            ChaffCloud winnerCloud = winnerEntry.Cloud;

            if (res.Outcome == ChaffCompetitionOutcome.CentroidPull)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = true;
                rec.CentroidOffsetWorld = (winnerCloud.transform.position - target.transform.position) * res.CentroidWeight01;
                if (!wasCentroid)
                    SeekerStateManager.CentroidPullEvents++;
                PhysicalChaffHelpers.LogCentroidPullIfVerbose(
                    "ARH", missile, target, winnerCloud, rec, res.CentroidWeight01, rec.CentroidOffsetWorld, now, !wasCentroid);
                return;
            }

            // Countermeasure captured the seeker gate.
            rec.OriginalTargetBeforeChaff = target;
            rec.WasChaffCaptured = true;
            __instance._lockedOnCountermeasure = winnerCloud;
            __instance._keepTarget = false;
            __instance._firstLockedOnTarget = null;
            __instance._strongestSensorEcho = PhysicalChaffHelpers.BuildCloudEcho(
                winnerCloud, missile, candidates[res.BestCandidateIndex].EffectiveRcsSqm);
            __instance._lockedOnTarget = winnerCloud;
            missile._wasSpoofed = true;
            rec.Coast.CancelCoast(clearPriorLock: true);
            rec.ClearTerminalGeoAnchors(clearPriorLock: true);
            PhysicalChaffHelpers.RecordCaptureAndLog(missile, rec, winnerCloud, in res, "ARH");
        }
    }

    /// <summary>
    /// Bistatic illumination resolution-cell chaff competition for SemiActiveRadarSeeker.
    /// Honors SPEAR.CEC Forward-Pass illuminators via missile._guidingRadarSystem.
    /// </summary>
    [HarmonyPatch(typeof(SemiActiveRadarSeeker), "searchForTarget")]
    internal static class SarhPhysicalChaffCompetitionPatch
    {
        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, ObjectBase> RefTargetObject =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, ObjectBase>("_targetObject");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, SensorSystemRadar> RefGuidingRadar =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, SensorSystemRadar>("_guidingRadar");

        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void Postfix(SemiActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            if (DM._chaffOverride == 2 || missile.ConnectionLost.Value)
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
            if (rec == null || rec.BallisticAbortActive)
                return;

            if (missile._ap._antiChaffBonus >= 0.999f && DM._chaffOverride != 1)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            double now = GameTime.missionElapsedTime;
            rec.LastChaffEvalTime = now;
            ChaffCloudManager.PruneDead();

            SensorSystemRadar illum = RefGuidingRadar != null ? RefGuidingRadar(__instance) : missile._guidingRadarSystem;
            if (illum == null)
                illum = missile._guidingRadarSystem;
            Vector3 illumPos = illum != null
                ? illum.SensorPosition
                : (missile._launchPlatform != null ? missile._launchPlatform.transform.position : missile.transform.position);

            // 1. Maintain existing physical capture until cloud decays, passes CPA, or leaves gimbal cone.
            if (__instance._lockedOnCountermeasure is ChaffCloud lockedCloud)
            {
                if (PhysicalChaffHelpers.IsCloudStillMaintainable(
                    lockedCloud, missile, in profile, missile._ap._seekerPassiveRange, out float cloudRcs))
                {
                    __instance._strongestSensorEcho = PhysicalChaffHelpers.BuildCloudEcho(lockedCloud, missile, cloudRcs);
                    __instance._lockedOnTarget = lockedCloud;
                    rec.LockedCountermeasureActive = true;
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                    return;
                }

                PhysicalChaffHelpers.DropCountermeasureAndCheckAbort(
                    __instance, missile, lockedCloud, rec, in profile, now, isSarh: true);
                return;
            }

            rec.LockedCountermeasureActive = false;
            rec.LockedCountermeasureUid = 0;

            if (ChaffCloudManager.ActiveCloudCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            ObjectBase target = __instance._strongestSensorEcho?._objectBase
                ?? (RefTargetObject != null ? RefTargetObject(__instance) : missile.CurrentIntendedTargetObject);
            if (!SeekerKinematicsHelpers.IsRadarTrackableTarget(target) || target is ChaffCloud || __instance._strongestSensorEcho == null)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            Vector3 illumToTarget = target.transform.position - illumPos;
            if (illumToTarget.sqrMagnitude < 1e-6f)
                return;
            Vector3 illumAxis = illumToTarget.normalized;

            Vector3 toTarget = target.transform.position - missile.transform.position;
            Vector3 trackedDir = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : missile.transform.forward;

            Span<ChaffCandidate> candidates = stackalloc ChaffCandidate[PhysicalChaffHelpers.MaxCandidates];
            Span<int> cloudIndices = stackalloc int[PhysicalChaffHelpers.MaxCandidates];
            int candidateCount = PhysicalChaffHelpers.GatherCandidates(
                missile, rec, in profile, missile.transform.position, missile._ap._seekerPassiveRange,
                trackedDir, illumPos, illumAxis, PhysicalChaffHelpers.IlluminatorBeamHalfDeg, now, candidates, cloudIndices);

            if (candidateCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            float liveTargetRcs = PhysicalChaffHelpers.ResolveLiveTargetRcsSqm(target, missile.transform.position, missile);
            PhysicalChaffHelpers.QueryEwTerminalState(
                missile, target, rec, now, out float pull, out float noise, out bool inHoj);

            ChaffCompetitionResult res = ChaffPhysicsMath.EvaluateCellCompetition(
                in profile,
                SeekerStateManager.ToVec3(missile.transform.position),
                SeekerStateManager.ToVec3(illumPos),
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                SeekerStateManager.ToVec3(target.transform.position),
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                PhysicalChaffHelpers.ResolveCompetitionTargetRcsSqm(target, liveTargetRcs),
                target.isAirTarget(),
                candidates.Slice(0, candidateCount),
                pull,
                noise,
                inHoj,
                missile.UniqueID);

            if (res.Outcome == ChaffCompetitionOutcome.Target || res.BestCandidateIndex < 0)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                if (wasCentroid)
                    PhysicalChaffHelpers.LogCentroidClearIfVerbose("SARH", missile, target, rec, now);
                return;
            }

            ChaffCloudEntry winnerEntry = ChaffCloudManager.ActiveClouds[cloudIndices[res.BestCandidateIndex]];
            ChaffCloud winnerCloud = winnerEntry.Cloud;

            if (res.Outcome == ChaffCompetitionOutcome.CentroidPull)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = true;
                rec.CentroidOffsetWorld = (winnerCloud.transform.position - target.transform.position) * res.CentroidWeight01;
                if (!wasCentroid)
                    SeekerStateManager.CentroidPullEvents++;
                PhysicalChaffHelpers.LogCentroidPullIfVerbose(
                    "SARH", missile, target, winnerCloud, rec, res.CentroidWeight01, rec.CentroidOffsetWorld, now, !wasCentroid);
                return;
            }

            rec.OriginalTargetBeforeChaff = target;
            rec.WasChaffCaptured = true;
            __instance._lockedOnCountermeasure = winnerCloud;
            __instance._keepTarget = false;
            __instance._firstLockedOnTarget = null;
            __instance.setCurrentTarget(winnerCloud);
            __instance._strongestSensorEcho = PhysicalChaffHelpers.BuildCloudEcho(
                winnerCloud, missile, candidates[res.BestCandidateIndex].EffectiveRcsSqm);
            __instance._lockedOnTarget = winnerCloud;
            missile._wasSpoofed = true;
            rec.Coast.CancelCoast(clearPriorLock: true);
            rec.ClearTerminalGeoAnchors(clearPriorLock: true);
            PhysicalChaffHelpers.RecordCaptureAndLog(missile, rec, winnerCloud, in res, "SARH");
        }
    }

    /// <summary>
    /// Guiding-radar beam-cell chaff competition for pure RadioCommand SAMs.
    /// </summary>
    [HarmonyPatch(typeof(Missile), "CheckRadioConnection")]
    internal static class RadioCommandPhysicalChaffPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance.IsDestroyed || __instance.ConnectionLost.Value)
                return;
            if (__instance._seeker == null || __instance._ap == null || DM._chaffOverride == 2)
                return;

            bool isPureCmd = __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.None
                && __instance._ap._midCourseCorrection != null
                && __instance._ap._midCourseCorrection.IsRadioCommand;
            if (!isPureCmd)
                return;

            SensorSystemRadar fcr = __instance._guidingRadarSystem;
            if (fcr == null || fcr._radar == null || fcr._radar._rp == null)
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance._ap);
            SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(__instance, in profile);
            if (rec == null || rec.BallisticAbortActive)
                return;

            // Honor explicit AntiCountermeasuresBonus >= 0.999 immunity (e.g., visually tracked MCLOS wp_as-7 / usn_agm-12b).
            if (__instance._ap._antiChaffBonus >= 0.999f && DM._chaffOverride != 1)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            double now = GameTime.missionElapsedTime;
            rec.LastChaffEvalTime = now;
            ChaffCloudManager.PruneDead();

            Vector3 fcrPos = fcr.SensorPosition;
            float fcrMaxRangeU = fcr._radar._rp._maxRange;

            // Maintain existing physical capture until cloud decays, exits FCR range, or passes CPA / missile beam.
            if (__instance._seeker._lockedOnCountermeasure is ChaffCloud lockedCloud)
            {
                float chaffEdge = SeekerKinematicsMath.ComputeChaffGimbalEdgeDeg(
                    profile.EffectiveGimbalHalfDeg, __instance._ap._seekerFOV);
                bool stillValid = !lockedCloud.IsDestroyed && lockedCloud.isLaunched()
                    && ChaffCloudManager.TryGetEntry(lockedCloud.UniqueID, out var lockedEntry)
                    && ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in lockedEntry.State, (float)Math.Max(0.0, now - lockedEntry.State.LaunchTime)) >= (lockedEntry.State.IsAirborne ? 1.5f : 350f)
                    && (lockedCloud.transform.position - fcrPos).magnitude <= fcrMaxRangeU
                    && !SeekerKinematicsMath.HasPassedCountermeasureCpa(
                        SeekerStateManager.ToVec3(__instance.transform.position),
                        SeekerStateManager.ToVec3(__instance.UnityVelocityVector),
                        SeekerStateManager.ToVec3(__instance.transform.forward),
                        SeekerStateManager.ToVec3(lockedCloud.transform.position),
                        in lockedEntry.State.VelocityU,
                        chaffEdge,
                        horizontalOnly: false);

                if (stillValid)
                {
                    __instance.CurrentIntendedTargetObject = lockedCloud;
                    rec.LockedCountermeasureActive = true;
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                    return;
                }

                rec.MarkChaffPassed(lockedCloud.UniqueID);
                __instance._seeker._lockedOnCountermeasure = null;
                ObjectBase origCmdTarget = rec.OriginalTargetBeforeChaff;
                bool cmdTargetPassed = !SeekerKinematicsHelpers.IsRadarTrackableTarget(origCmdTarget)
                    || SeekerKinematicsHelpers.IsTargetBehindBeam(__instance, origCmdTarget, SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(__instance));
                if (cmdTargetPassed)
                {
                    SeekerKinematicsHelpers.TriggerBallisticAbort(__instance, rec, now, "CMD chaff pass, target behind 90° beam");
                }
                else
                {
                    __instance.CurrentIntendedTargetObject = origCmdTarget;
                    rec.LockedCountermeasureActive = false;
                    rec.LockedCountermeasureIsRepeater = false;
                    rec.LockedCountermeasureEwAssisted = false;
                    rec.LockedCountermeasureUid = 0;
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                }
                return;
            }

            if (ChaffCloudManager.ActiveCloudCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            ObjectBase target = __instance.CurrentIntendedTargetObject;
            if (!SeekerKinematicsHelpers.IsRadarTrackableTarget(target) || target is ChaffCloud)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            Vector3 fcrToTarget = target.transform.position - fcrPos;
            if (fcrToTarget.sqrMagnitude < 1e-6f)
                return;

            Span<ChaffCandidate> candidates = stackalloc ChaffCandidate[PhysicalChaffHelpers.MaxCandidates];
            Span<int> cloudIndices = stackalloc int[PhysicalChaffHelpers.MaxCandidates];
            int candidateCount = PhysicalChaffHelpers.GatherCandidates(
                __instance, rec, in profile, fcrPos, fcrMaxRangeU,
                Vector3.zero, fcrPos, fcrToTarget.normalized, PhysicalChaffHelpers.IlluminatorBeamHalfDeg, now, candidates, cloudIndices);

            if (candidateCount == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                return;
            }

            ObjectBase radarHost = fcr._baseObject != null ? fcr._baseObject : __instance._launchPlatform;
            Vector3 hostVel = radarHost != null ? radarHost.UnityVelocityVector : Vector3.zero;
            float liveTargetRcs = PhysicalChaffHelpers.ResolveLiveTargetRcsSqm(target, fcrPos, __instance);
            PhysicalChaffHelpers.QueryEwTerminalState(
                __instance, target, rec, now, out float pull, out float noise, out bool inHoj);

            ChaffCompetitionResult res = ChaffPhysicsMath.EvaluateCellCompetition(
                in profile,
                SeekerStateManager.ToVec3(fcrPos),
                illumPosU: null,
                SeekerStateManager.ToVec3(hostVel),
                SeekerStateManager.ToVec3(target.transform.position),
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                PhysicalChaffHelpers.ResolveCompetitionTargetRcsSqm(target, liveTargetRcs),
                target.isAirTarget(),
                candidates.Slice(0, candidateCount),
                pull,
                noise,
                inHoj,
                __instance.UniqueID);

            if (res.Outcome == ChaffCompetitionOutcome.Target || res.BestCandidateIndex < 0)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                if (wasCentroid)
                    PhysicalChaffHelpers.LogCentroidClearIfVerbose("CMD", __instance, target, rec, now);
                return;
            }

            ChaffCloudEntry winnerEntry = ChaffCloudManager.ActiveClouds[cloudIndices[res.BestCandidateIndex]];
            ChaffCloud winnerCloud = winnerEntry.Cloud;

            if (res.Outcome == ChaffCompetitionOutcome.CentroidPull)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = true;
                rec.CentroidOffsetWorld = (winnerCloud.transform.position - target.transform.position) * res.CentroidWeight01;
                if (!wasCentroid)
                    SeekerStateManager.CentroidPullEvents++;
                PhysicalChaffHelpers.LogCentroidPullIfVerbose(
                    "CMD", __instance, target, winnerCloud, rec, res.CentroidWeight01, rec.CentroidOffsetWorld, now, !wasCentroid);
                return;
            }

            rec.OriginalTargetBeforeChaff = target;
            rec.WasChaffCaptured = true;
            __instance._seeker._lockedOnCountermeasure = winnerCloud;
            __instance.CurrentIntendedTargetObject = winnerCloud;
            __instance._wasSpoofed = true;
            PhysicalChaffHelpers.RecordCaptureAndLog(__instance, rec, winnerCloud, in res, "CMD");
        }
    }
}
