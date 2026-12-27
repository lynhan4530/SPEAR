#nullable disable
using System;
using System.Collections.Generic;
using DynamicIrMod;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;
using CoreIrSeekerProfile = SPEAR.Core.IrSeekerProfile;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Zero-dice physical IR/IIR countermeasure, slew-rate/gimbal tracking, sun/DIRCM break-lock,
    /// and blind coast controller inside IRSeeker.searchForTarget().
    /// Eliminates vanilla's magic 2.0 s echo memory and never prematurely destroys ChaffCloud objects.
    /// </summary>
    [HarmonyPatch(typeof(IRSeeker), "searchForTarget")]
    internal static class PhysicalIrFlarePatch
    {
        private const int MaxIrDecoyCandidates = 16;
        private const float LoblBallisticCoastMaxSec = 3.0f;
        private const float LoalInsCoastMaxSec = 10.0f;

        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SeekerBase, double> RefTargetLastSeenTime =
            AccessTools.FieldRefAccess<SeekerBase, double>("_targetLastSeenTime");

        private struct IrSearchState
        {
            public bool Active;
            public Missile Missile;
            public CoreIrSeekerProfile Profile;
            public SeekerStateManager.IrMissileRecord Record;
            public bool SwappedGimbal;
            public float OrigGimbalFov;
        }

        [HarmonyPrefix]
        private static void Prefix(IRSeeker __instance, out IrSearchState __state)
        {
            __state = default;
            if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                return;

            if (__instance == null || RefSeekerAmmo == null)
                return;

            if (RefSeekerAmmo(__instance) is not Missile missile || missile._ap == null)
                return;

            if (SeekerStateManager.IsTorpedoDeliveryShot(missile))
            {
                SeekerStateManager.StandDownIrSeekerForTorpedoDelivery(missile, __instance);
                return;
            }

            CoreIrSeekerProfile profile = SeekerStateManager.ResolveIrProfile(missile._ap);
            if (profile.IsExcludedNonThermal)
                return;

            SeekerStateManager.IrMissileRecord rec = SeekerStateManager.GetOrCreateIrRecord(missile, in profile);
            if (rec == null)
                return;

            __state.Active = true;
            __state.Missile = missile;
            __state.Profile = profile;
            __state.Record = rec;

            // Enforce clamped physical gimbal half-angle (fixes Workshop 300° typos such as dts_aim-9x -> 90°).
            __state.OrigGimbalFov = missile._ap._seekerGimbalFOV;
            missile._ap._seekerGimbalFOV = profile.EffectiveGimbalHalfDeg * 2f;
            __state.SwappedGimbal = true;

            // Suppress vanilla's flat 2.0 s magic echo memory so break-lock transitions immediately to coast.
            if (RefTargetLastSeenTime != null)
                RefTargetLastSeenTime(__instance) = -1000.0;
        }

        [HarmonyPostfix]
        private static void Postfix(IRSeeker __instance, IrSearchState __state)
        {
            if (!__state.Active || __instance == null)
                return;

            Missile missile = __state.Missile;
            CoreIrSeekerProfile profile = __state.Profile;
            SeekerStateManager.IrMissileRecord rec = __state.Record;
            double now = GameTime.missionElapsedTime;
            float dt = rec.LastSearchTime > 0.0 ? Mathf.Clamp((float)(now - rec.LastSearchTime), 0f, 0.5f) : 0.05f;
            rec.LastSearchTime = now;

            Vector3 mPos = missile.getUnityPosition();
            Vector3 mFwd = missile.transform.forward;

            // 1. Slew-rate limit look vector toward active target/intended target (no instantaneous snaps).
            ObjectBase desiredObj = __instance._lockedOnCountermeasure
                ?? __instance._strongestSensorEcho?._objectBase
                ?? missile.CurrentIntendedTargetObject;
            Vector3 desiredDir = SeekerKinematicsHelpers.IsIrTrackableTarget(desiredObj)
                ? (desiredObj.transform.position - mPos)
                : mFwd;
            Vec3 boreV = SeekerStateManager.ToVec3(mFwd);
            Vec3 curLookV = rec.HasLookDir ? rec.LookDirWorld : boreV;
            Vec3 nextLookV = SeekerKinematicsMath.StepLookDirection(
                in curLookV,
                SeekerStateManager.ToVec3(desiredDir),
                in boreV,
                profile.SlewRateDegPerSec,
                profile.EffectiveGimbalHalfDeg,
                dt);
            rec.LookDirWorld = nextLookV;
            rec.HasLookDir = true;
            Vector3 lookDirWorld = SeekerStateManager.ToVector3(in nextLookV);
            if (__instance.SeekerLookDirection != null)
            {
                __instance.SeekerLookDirection.Value = Quaternion.FromToRotation(Vector3.forward, lookDirWorld).eulerAngles.y;
            }

            // 2. Hard gimbal limit check on real target echoes.
            if (__instance._strongestSensorEcho != null
                && __instance._strongestSensorEcho._objectBase != null
                && __instance._strongestSensorEcho._objectBase is not ChaffCloud)
            {
                Vector3 toEcho = __instance._strongestSensorEcho._objectBase.transform.position - mPos;
                float offBore = toEcho.sqrMagnitude > 1e-6f ? Vector3.Angle(mFwd, toEcho) : 0f;
                rec.OffBoresightDeg = offBore;
                rec.SlantRangeNm = toEcho.magnitude * ThermalPhysicsMath.UnityToNM;
                if (offBore > profile.EffectiveGimbalHalfDeg)
                {
                    __instance._strongestSensorEcho = null;
                    __instance._lockedOnTarget = null;
                    rec.GimbalLimited = true;
                }
                else
                {
                    rec.GimbalLimited = false;
                }
            }

            // 3. Sun chase override (Gen 1–3 only).
            if (IrSunAndDircmPatch.TryGetActiveSunChaseDirection(missile, out Vector3 dirToSun))
            {
                __instance._lockedOnTarget = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnCountermeasure = null;
                rec.DecoyCaptured = false;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                if (__instance.SeekerLookDirection != null)
                {
                    __instance.SeekerLookDirection.Value = Quaternion.FromToRotation(Vector3.forward, dirToSun).eulerAngles.y;
                }
                return;
            }

            // 4. Active closed-loop laser DIRCM / legacy reticle IRCM break-lock evaluation.
            ObjectBase dircmCandidate = __instance._strongestSensorEcho?._objectBase is ChaffCloud
                ? rec.OriginalTarget
                : (__instance._strongestSensorEcho?._objectBase ?? missile.CurrentIntendedTargetObject);
            if (IrSunAndDircmPatch.UpdateDircmState(missile, dircmCandidate, rec, now, dt, out _))
            {
                __instance._lockedOnTarget = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnCountermeasure = null;
                rec.DecoyCaptured = false;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                BeginOrStepCoast(__instance, missile, rec, in profile, dircmCandidate, now);
                return;
            }

            // 5. Maintain existing flare / ship IR decoy lock until burnout or gimbal exit.
            if (__instance._lockedOnCountermeasure is ChaffCloud lockedCloud)
            {
                if (IsDecoyStillMaintainable(lockedCloud, missile, in profile, out Vector3 decoyPos, out Vector3 decoyVel))
                {
                    __instance._strongestSensorEcho = BuildDecoyEcho(lockedCloud, missile, decoyPos, decoyVel);
                    __instance._lockedOnTarget = lockedCloud;
                    rec.DecoyCaptured = true;
                    rec.LockedDecoyUid = lockedCloud.UniqueID;
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                    return;
                }

                // Flare burned out or left gimbal cone — preserve CurrentIntendedTargetObject for LOAL/INS missiles!
                __instance._lockedOnCountermeasure = null;
                __instance._strongestSensorEcho = null;
                __instance._lockedOnTarget = null;
                rec.DecoyCaptured = false;
                rec.LockedDecoyUid = 0;
                rec.DecoyIsShip = false;
                if (!profile.HasInsLoalMemory)
                {
                    // Unguided LOBL missile keeps coasting ballistically without magical target memory.
                    BeginOrStepCoast(__instance, missile, rec, in profile, rec.OriginalTarget, now);
                }
                else
                {
                    BeginOrStepCoast(__instance, missile, rec, in profile, rec.OriginalTarget ?? missile.CurrentIntendedTargetObject, now);
                }
                return;
            }

            rec.DecoyCaptured = false;
            rec.LockedDecoyUid = 0;

            // 6. Zero-dice physical flare / ship IR decoy competition against locked real target.
            SensorEcho strongest = __instance._strongestSensorEcho;
            if (strongest != null && SeekerKinematicsHelpers.IsIrTrackableTarget(strongest._objectBase) && strongest._objectBase is not ChaffCloud)
            {
                ObjectBase target = strongest._objectBase;
                rec.OriginalTarget = target;
                rec.TargetName = target.DisplayNameShort ?? string.Empty;
                rec.HadPriorIrLock = true;
                rec.WasDecoyCaptured = false;
                rec.BallisticCoastActive = false;

                bool wasInsCoasting = rec.Coast.IsCoasting;
                rec.Coast.BeginOrUpdateLock(
                    SeekerStateManager.ToVec3(target.transform.position),
                    SeekerStateManager.ToVec3(target.UnityVelocityVector));
                rec.CoastFrozenGeoPos = new GeoPosition(target.transform.position);
                rec.HasCoastFrozenGeoPos = true;
                if (wasInsCoasting)
                {
                    rec.LastReacquireTime = now;
                    SeekerStateManager.ReacquireSuccessEvents++;
                }

                if (DM._chaffOverride != 2 && ChaffCloudManager.ActiveCloudCount > 0)
                {
                    EvaluateDecoyCompetition(__instance, missile, target, rec, in profile, mPos, now);
                }
                else
                {
                    rec.CentroidActive = false;
                    rec.CentroidOffsetWorld = Vector3.zero;
                    rec.CentroidWeight = 0f;
                }
                return;
            }

            // 7. Target lost — clear echo immediately and enter INS coast (LOAL/INS) or ballistic coast (LOBL).
            rec.CentroidActive = false;
            rec.CentroidOffsetWorld = Vector3.zero;
            rec.CentroidWeight = 0f;
            __instance._strongestSensorEcho = null;
            __instance._lockedOnTarget = null;
            BeginOrStepCoast(__instance, missile, rec, in profile, rec.OriginalTarget ?? missile.CurrentIntendedTargetObject, now);
        }

        [HarmonyFinalizer]
        private static void Finalizer(IrSearchState __state)
        {
            if (__state.SwappedGimbal && __state.Missile != null && __state.Missile._ap != null)
                __state.Missile._ap._seekerGimbalFOV = __state.OrigGimbalFov;
        }

        internal static bool IsDecoyStillMaintainable(
            ChaffCloud cloud,
            Missile missile,
            in CoreIrSeekerProfile profile,
            out Vector3 decoyPosWorld,
            out Vector3 decoyVelWorld)
        {
            decoyPosWorld = Vector3.zero;
            decoyVelWorld = Vector3.zero;

            if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                return false;

            if (!ChaffCloudManager.TryGetEntry(cloud.UniqueID, out ChaffCloudEntry entry))
                return false;

            if (!entry.IrProfile.HasIrReturn)
                return false;

            float totalIr = entry.LastEffectiveIrMwir + entry.LastEffectiveIrLwir;
            float minMaintain = entry.IrProfile.IsShipDecoy ? 0.25f : 0.12f;
            if (totalIr < minMaintain)
                return false;

            decoyPosWorld = SeekerStateManager.ToVector3(in entry.IrPositionU);
            decoyVelWorld = SeekerStateManager.ToVector3(in entry.IrVelocityU);

            Vector3 toDecoy = decoyPosWorld - missile.transform.position;
            float distU = toDecoy.magnitude;
            if (missile._ap._seekerPassiveRange > 0f && distU > missile._ap._seekerPassiveRange * 1.5f)
                return false;

            if (Vector3.Dot(toDecoy, missile.transform.forward) <= 0f)
                return false;

            return Vector3.Angle(missile.transform.forward, toDecoy) <= profile.EffectiveGimbalHalfDeg;
        }

        private static void EvaluateDecoyCompetition(
            IRSeeker seeker,
            Missile missile,
            ObjectBase target,
            SeekerStateManager.IrMissileRecord rec,
            in CoreIrSeekerProfile profile,
            Vector3 seekerPos,
            double now)
        {
            Vector3 tgtPos = target.transform.position;
            Vector3 toTarget = tgtPos - seekerPos;
            float tgtRangeU = toTarget.magnitude;
            if (tgtRangeU < 1e-4f)
                return;
            Vector3 tgtDir = toTarget / tgtRangeU;
            float tgtRangeM = tgtRangeU * ThermalPhysicsMath.UnityToMeters;
            Vector3 tgtVelMps = target.UnityVelocityVector * ThermalPhysicsMath.UnityToMeters;

            IReadOnlyList<ChaffCloudEntry> active = ChaffCloudManager.ActiveClouds;
            Span<IrDecoyCandidate> candidates = stackalloc IrDecoyCandidate[MaxIrDecoyCandidates];
            Span<int> cloudIndices = stackalloc int[MaxIrDecoyCandidates];
            int count = 0;

            for (int i = 0; i < active.Count && count < MaxIrDecoyCandidates; i++)
            {
                ChaffCloudEntry entry = active[i];
                ChaffCloud cloud = entry.Cloud;
                if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                    continue;

                // Strict realism: Nulka (RfOnlyDecoy) and chaff_dircm (InvalidDircmHack) have HasIrReturn == false.
                if (!entry.IrProfile.HasIrReturn)
                    continue;

                float mwir = entry.LastEffectiveIrMwir;
                float lwir = entry.LastEffectiveIrLwir;
                if (mwir + lwir <= 0.02f)
                    continue;

                Vector3 dPos = SeekerStateManager.ToVector3(in entry.IrPositionU);
                Vector3 toDecoy = dPos - seekerPos;
                float dRangeU = toDecoy.magnitude;
                if (dRangeU < 1e-4f)
                    continue;

                if (Vector3.Dot(toDecoy, missile.transform.forward) <= 0f)
                    continue;

                if (Vector3.Angle(missile.transform.forward, toDecoy) > profile.EffectiveGimbalHalfDeg)
                    continue;

                float angToTarget = Vector3.Angle(tgtDir, toDecoy);
                if (angToTarget > Math.Max(profile.TrackIfovHalfDeg * 4.5f, 12f))
                    continue;

                Vector3 dVelMps = SeekerStateManager.ToVector3(in entry.IrVelocityU) * ThermalPhysicsMath.UnityToMeters;
                float relSpeedMps = (dVelMps - tgtVelMps).magnitude;
                float dRangeM = dRangeU * ThermalPhysicsMath.UnityToMeters;

                candidates[count] = new IrDecoyCandidate(
                    entry.CloudUid,
                    angToTarget,
                    dRangeM,
                    relSpeedMps,
                    entry.IrBurnAgeSec,
                    mwir,
                    lwir,
                    entry.IrProfile.RiseSec,
                    entry.IrProfile.IsShipDecoy);
                cloudIndices[count] = i;
                count++;
            }

            if (count == 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                rec.CentroidWeight = 0f;
                return;
            }

            ThermalBreakdown tb = TargetThermalEngine.EvaluateTarget(target, seekerPos);
            IrFlareCompetitionResult res = IrSeekerPhysicsMath.EvaluateFlareCompetition(
                in profile,
                tb.MwirIntensity,
                tb.LwirIntensity,
                tgtRangeM,
                rec.EffectiveAntiCmNorm,
                candidates.Slice(0, count));

            if (res.Outcome == IrFlareCompetitionOutcome.Target || res.BestCandidateIndex < 0)
            {
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                rec.CentroidWeight = res.CentroidWeight01;
                return;
            }

            ChaffCloudEntry winner = active[cloudIndices[res.BestCandidateIndex]];
            Vector3 winPos = SeekerStateManager.ToVector3(in winner.IrPositionU);
            Vector3 winVel = SeekerStateManager.ToVector3(in winner.IrVelocityU);

            if (res.Outcome == IrFlareCompetitionOutcome.CentroidPull)
            {
                bool wasCentroid = rec.CentroidActive;
                rec.CentroidActive = true;
                rec.CentroidWeight = res.CentroidWeight01;
                rec.CentroidOffsetWorld = (winPos - tgtPos) * res.CentroidWeight01;
                if (!wasCentroid)
                    SeekerStateManager.IrCentroidPullEvents++;
                return;
            }

            // Hard capture (w >= 0.70)
            rec.DecoyCaptured = true;
            rec.LockedDecoyUid = winner.CloudUid;
            rec.DecoyIsShip = winner.IrProfile.IsShipDecoy;
            rec.CentroidActive = false;
            rec.CentroidOffsetWorld = Vector3.zero;
            rec.CentroidWeight = res.CentroidWeight01;
            seeker._lockedOnCountermeasure = winner.Cloud;
            seeker._keepTarget = false;
            seeker._firstLockedOnTarget = null;
            seeker._strongestSensorEcho = BuildDecoyEcho(winner.Cloud, missile, winPos, winVel);
            seeker._lockedOnTarget = winner.Cloud;
            missile._wasSpoofed = true;
            rec.WasDecoyCaptured = true;
            rec.Coast.CancelCoast(clearPriorLock: !profile.HasInsLoalMemory);
            rec.BallisticCoastActive = false;

            if (!rec.LoggedDecoyCapture)
            {
                rec.LoggedDecoyCapture = true;
                if (winner.IrProfile.IsShipDecoy)
                    SeekerStateManager.AsuwDecoyCaptureEvents++;
                else
                    SeekerStateManager.FlareCaptureEvents++;

                missile._taskforce?.RecordWeaponChaffed(missile);
                string tag = winner.IrProfile.IsShipDecoy ? "IR DECOY" : "FLARE";
                try
                {
                    DM.Log($"<color=cyan>{tag}</color>: {missile.FullIDData()} captured by {winner.Cloud.getUIDAndName()} (w={res.CentroidWeight01:F2})", DM.EventLogFilters.Chaff);
                }
                catch
                {
                    // Ignore DM.Log issues during early/headless teardown.
                }
            }
        }

        private static void BeginOrStepCoast(
            IRSeeker seeker,
            Missile missile,
            SeekerStateManager.IrMissileRecord rec,
            in CoreIrSeekerProfile profile,
            ObjectBase origTarget,
            double now)
        {
            IrCoastMode coastMode = IrSeekerPhysicsMath.ResolveIrCoastMode(
                isTorpedoDeliveryShot: SeekerStateManager.IsTorpedoDeliveryShot(missile),
                hasActiveLauncherGuidance: SeekerStateManager.HasActiveIrLauncherGuidance(missile),
                hasInsLoalMemory: profile.HasInsLoalMemory,
                hasPriorIrLock: rec.Coast.HasPriorLock,
                hadPriorIrLock: rec.HadPriorIrLock,
                wasDecoyCaptured: rec.WasDecoyCaptured,
                isDircmBroken: rec.IsDircmBroken && now < rec.DircmBreakEndTime);

            if (coastMode == IrCoastMode.None)
            {
                rec.Coast.CancelCoast(clearPriorLock: false);
                rec.HasCoastPredictedGeoPos = false;
                rec.BallisticCoastActive = false;
                return;
            }

            if (coastMode == IrCoastMode.InsCoast)
            {
                if (rec.HasCoastFrozenGeoPos)
                    rec.Coast.FrozenPosU = SeekerStateManager.ToVec3(rec.CoastFrozenGeoPos.ToUnity());

                bool still = rec.Coast.StepTerminalCoast(
                    now,
                    SeekerStateManager.ToVec3(missile.transform.position),
                    SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                    SeekerStateManager.ToVec3(missile._launchPosition.ToUnity()),
                    0f,
                    profile.InsDriftDegPerMin,
                    false,
                    default,
                    default,
                    LoalInsCoastMaxSec,
                    missile._isTargetAirborne,
                    out _,
                    PostPitbullDatalinkKind.None,
                    0f,
                    profile.EffectiveGimbalHalfDeg,
                    missile.UniqueID,
                    0f,
                    0f);
                if (still)
                {
                    rec.CoastPredictedGeoPos = new GeoPosition(SeekerStateManager.ToVector3(in rec.Coast.PredictedPosU));
                    rec.HasCoastPredictedGeoPos = true;
                    return;
                }
                rec.HasCoastPredictedGeoPos = false;
                return;
            }

            // Unguided LOBL missile: pure straight-line ballistic coast (no INS prediction!).
            if (!rec.BallisticCoastActive)
            {
                rec.BallisticCoastActive = true;
                rec.BallisticCoastStartTime = now;
                rec.BallisticCoastPosU = missile.transform.position;
                rec.BallisticCoastVelU = missile.UnityVelocityVector;
            }
            else if (now - rec.BallisticCoastStartTime > LoblBallisticCoastMaxSec)
            {
                missile._targetLost = true;
                if (missile._targetLostTime <= 0.0)
                    missile._targetLostTime = now;
            }
        }

        private static SensorEcho BuildDecoyEcho(ChaffCloud cloud, Missile missile, Vector3 decoyPos, Vector3 decoyVel)
        {
            SensorEcho echo = Globals._sensorEchoes.getFreeInstance();
            echo._objectUID = cloud.UniqueID;
            echo._objectBase = cloud;
            echo._unityPosition = decoyPos;
            echo._unitySpeedVector = decoyVel;
            float distU = (decoyPos - missile.transform.position).magnitude;
            echo._distanceToSensorInM = distU * SpearUnits.MetersPerUnity;
            echo._rcs = 0f;
            echo._signalValue = 1f;
            echo._irEmission = 1f;
            return echo;
        }
    }

    [HarmonyPatch(typeof(IRSeeker), "createListOfPotentialContacts")]
    internal static class IrSeekerFloatingWreckContactPatch
    {
        private const float DirectLosHeightOffsetUnity = 0.0453571f;
        private const int TerrainLayerMask = 1024;

        [HarmonyPostfix]
        private static void Postfix(IRSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                return;

            if (__instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || missile._ap == null)
                return;

            if (SeekerStateManager.IsTorpedoDeliveryShot(missile))
                return;

            CoreIrSeekerProfile profile = SeekerStateManager.ResolveIrProfile(missile._ap);
            if (profile.IsExcludedNonThermal)
                return;

            AmmunitionParameters ap = missile._ap;
            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW)
                return;

            if (__instance._mode == Ammunition.SeekerMode.LandUnit)
                return;

            TryRestoreFloatingWreck(__instance, missile, ap, missile.CurrentIntendedTargetObject);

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
            IRSeeker seeker,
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

            // IRSeeker overrides isInRange(ObjectBase); the Vector3 overload always returns false.
            if (!seeker.isInRange(wreck))
                return;

            Vector3 p1 = missile.transform.position;
            Vector3 p2 = wreck.transform.position;
            float distU = (p2 - p1).magnitude;
            p1.y += DirectLosHeightOffsetUnity;
            p2.y += DirectLosHeightOffsetUnity;
            if (distU > 1e-4f && Physics.Raycast(p1, p2 - p1, distU * 0.999f, TerrainLayerMask))
                return;

            seeker._potentialContacts.Add(wreck);
        }
    }

    /// <summary>
    /// Prevents vanilla Missile.Container_Launch from prematurely activating an anti-ship IR seeker
    /// on torpedo-delivery ASW shots inside TerminalApproachDist (e.g. wp_ss-n-14b &lt; 17 nm).
    /// Avoids the spurious 3% _seekerReliability malfunction kill and keeps WeaponBase.CurrentTarget
    /// live for radio-command updates against moving submarines.
    /// </summary>
    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.setActive))]
    internal static class TorpedoDeliveryIrSeekerActivationPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        [HarmonyPrefix]
        private static bool Prefix(SeekerBase __instance, bool active)
        {
            if (!active || !SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks)
                return true;

            if (__instance is not IRSeeker || RefSeekerAmmo == null)
                return true;

            if (RefSeekerAmmo(__instance) is not Missile missile)
                return true;

            if (!SeekerStateManager.IsTorpedoDeliveryShot(missile))
                return true;

            return false;
        }
    }
}
