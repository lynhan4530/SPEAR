#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game.Chaff;
using SPEAR.Radar;
using SPEAR.Radar.State;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(SemiActiveRadarSeeker), "searchForTarget")]
    internal static class SarhSearchKinematicsPatch
    {
        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, ObjectBase> RefTargetObject =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, ObjectBase>("_targetObject");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, SensorSystemRadar> RefGuidingRadar =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, SensorSystemRadar>("_guidingRadar");

        private struct SarhState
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
        private static void Prefix(SemiActiveRadarSeeker __instance, out SarhState __state)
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

            if (SeekerKinematicsHelpers.RefTargetLastSeenTime != null)
                SeekerKinematicsHelpers.RefTargetLastSeenTime(__instance) = -1000.0;

            {
                bool isPop = SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile);
                Vector3 missilePos = missile.getUnityPosition();
                Vector3 desiredLook;
                bool hasTrackedOrCoastLook = false;

                ObjectBase lockedObj = __instance._strongestSensorEcho?._objectBase;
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
                    ObjectBase cmdTarget = RefTargetObject != null ? RefTargetObject(__instance) : missile.CurrentIntendedTargetObject;
                    if (SeekerKinematicsHelpers.IsRadarTrackableTarget(cmdTarget) && !missile.ConnectionLost.Value)
                        desiredLook = cmdTarget.transform.position - missilePos;
                    else
                        desiredLook = missile.transform.forward;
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
        private static void Postfix(SemiActiveRadarSeeker __instance, SarhState __state)
        {
            SeekerStateManager.ActiveAntennaScopeActive = __state.PrevScopeActive;
            if (!__state.Active || __instance == null)
                return;

            Missile missile = __state.Missile;
            RfSeekerProfile profile = __state.Profile;
            SeekerTelemetryRecord rec = __state.Record;
            double now = GameTime.missionElapsedTime;
            rec.LastTouchTime = now;
            rec.LastEvalTime = now;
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

            ObjectBase inspectTarget = __instance._strongestSensorEcho?._objectBase
                ?? (RefTargetObject != null ? RefTargetObject(__instance) : null)
                ?? missile.CurrentIntendedTargetObject
                ?? missile.CurrentTarget;
            if (SeekerKinematicsHelpers.IsRadarTrackableTarget(inspectTarget))
            {
                SeekerStateManager.UpdateTargetTelemetry(rec, missile, inspectTarget, isPop);
                SeekerKinematicsHelpers.ObserveTargetForwardAspect(missile, rec, inspectTarget);
            }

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

            if (SeekerKinematicsHelpers.IsRadarTrackableTarget(inspectTarget))
            {
                float offBore = rec.LastOffBoresightDeg;

                float gimbalEdge = hardGimbalEdge;
                bool gimbalLim = __instance._strongestSensorEcho == null
                    && offBore >= gimbalEdge;
                if (gimbalLim && !rec.PrevIsGimbalLimited)
                {
                    SeekerStateManager.GimbalLimitEvents++;
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] SARH GIMBAL LIMIT {rec.AmmoName}#{missile.UniqueID} offBore={offBore:F1}° >= {gimbalEdge:F1}° (±{profile.EffectiveGimbalHalfDeg:F0}° {profile.GimbalProvenance})");
                }
                rec.IsGimbalLimited = gimbalLim;
                rec.PrevIsGimbalLimited = gimbalLim;
            }
            else
            {
                rec.IsGimbalLimited = false;
                rec.PrevIsGimbalLimited = false;
            }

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
                        SeekerPlugin.Log.LogInfo($"[Seeker] SARH REACQ {rec.AmmoName}#{missile.UniqueID} -> {locked.DisplayNameShort}");
                }

                // Fix vanilla SemiActiveRadarSeeker bug: Missile.cs:1259 requires _firstLockedOnTarget != null to clear _targetLost.
                if (__instance._firstLockedOnTarget == null)
                    __instance._firstLockedOnTarget = locked;
            }
            else
            {
                ObjectBase intended = rec.OriginalTargetBeforeChaff ?? missile.CurrentIntendedTargetObject;
                // If an unlocked active SARH missile has already flown past its target's 90° beam
                // (in any flight stage), latch ballistic abort immediately so vanilla steering cannot pull a 180° U-turn.
                if (intended != null
                    && SeekerKinematicsHelpers.IsRadarTrackableTarget(intended)
                    && !rec.LockedCountermeasureActive
                    && (rec.HasEverBeenAheadOfTarget || rec.WasChaffCaptured || missile._flightStage == WeaponBase.FlightStage.TerminalApproach)
                    && SeekerKinematicsHelpers.IsTargetBehindBeam(missile, intended, isPop))
                {
                    SeekerKinematicsHelpers.TriggerBallisticAbort(missile, rec, now, "SARH target behind 90° beam");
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

                // SARH coasting requires an active, operable ship/aircraft illuminator; abort immediately if illuminator turns OFF.
                SensorSystemRadar illum = RefGuidingRadar != null ? RefGuidingRadar(__instance) : missile._guidingRadarSystem;
                if (illum == null)
                    illum = missile._guidingRadarSystem;

                bool illumAlive = illum != null
                    && illum.IsOn.Value
                    && !illum.Inoperable.Value
                    && !missile.ConnectionLostForever.Value;

                if (!illumAlive)
                {
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] SARH ILLUM DROP ABORT {rec.AmmoName}#{missile.UniqueID} (illumOn={illum != null && illum.IsOn.Value}, inop={illum != null && illum.Inoperable.Value}, lostForever={missile.ConnectionLostForever.Value})");
                    rec.Coast.CancelCoast(clearPriorLock: true);
                    rec.ClearTerminalGeoAnchors(clearPriorLock: true);
                    return;
                }

                float driftVal = SeekerKinematicsHelpers.RefInsDriftValue != null
                    ? SeekerKinematicsHelpers.RefInsDriftValue(missile)
                    : 0f;
                float imuRate = profile.MidCourseInsDriftDegPerMin;

                bool wasCoasting = rec.Coast.IsCoasting;
                rec.SyncTerminalFrozenAnchorFromGeo();
                bool stillCoasting = rec.Coast.StepTerminalCoast(
                    now,
                    SeekerStateManager.ToVec3(missile.transform.position),
                    SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                    SeekerStateManager.ToVec3(missile._launchPosition.ToUnity()),
                    driftVal,
                    imuRate,
                    hasDatalinkCue: false,
                    dlCuePosU: default,
                    dlCueVelU: default,
                    SeekerKinematicsMath.DefaultAntennaCoastTimeSec,
                    missile._isTargetAirborne,
                    out bool justEnteredCoast);

                if (stillCoasting)
                {
                    rec.SaveTerminalPredictedGeoAnchor();
                    if (justEnteredCoast)
                    {
                        SeekerStateManager.InsCoastEvents++;
                        if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                            SeekerPlugin.Log.LogInfo($"[Seeker] SARH COAST START {rec.AmmoName}#{missile.UniqueID} imu={imuRate:F3}°/min");
                    }
                }
                else
                {
                    rec.ClearTerminalGeoAnchors(clearPriorLock: !rec.Coast.HasPriorLock);
                    if (wasCoasting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                        SeekerPlugin.Log.LogInfo($"[Seeker] SARH COAST EXPIRED {rec.AmmoName}#{missile.UniqueID}");
                }
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(SarhState __state)
        {
            if (__state.SwappedGimbal && __state.Missile != null && __state.Missile._ap != null)
                __state.Missile._ap._seekerGimbalFOV = __state.OrigGimbalFov;

            SeekerStateManager.ActiveAntennaScopeActive = __state.PrevScopeActive;
            SeekerStateManager.ActiveAntennaMissile = __state.PrevScopeMissile;
            SeekerStateManager.ActiveLookDirWorld = __state.PrevLookDir;
            SeekerStateManager.ActiveEffectiveGimbalHalfDeg = __state.PrevGimbalHalf;
            SeekerStateManager.ActiveIsPoppingUp = __state.PrevPoppingUp;
        }
    }

    [HarmonyPatch(typeof(SemiActiveRadarSeeker), "createListOfPotentialContacts")]
    internal static class SarhFloatingWreckContactPatch
    {
        private const float DirectLosHeightOffsetUnity = 0.0453571f;
        private const int TerrainLayerMask = 1024;

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, ObjectBase> RefTargetObject =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, ObjectBase>("_targetObject");

        [HarmonyPostfix]
        private static void Postfix(SemiActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || SeekerKinematicsHelpers.RefSeekerAmmo == null || RefTargetObject == null)
                return;

            WeaponBase wb = SeekerKinematicsHelpers.RefSeekerAmmo(__instance);
            if (wb is not Missile missile || missile._ap == null || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            if (missile.ConnectionLost.Value)
                return;

            AmmunitionParameters ap = missile._ap;
            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW)
                return;

            if (__instance._mode == Ammunition.SeekerMode.LandUnit)
                return;

            ObjectBase target = RefTargetObject(__instance);
            if (!SeekerKinematicsHelpers.IsFloatingSurfaceWreck(target))
                return;

            if (ReferenceEquals(target, missile) || target._sensorData == null)
                return;

            if (ap._canNotAttackTypes.Contains(target._type))
                return;

            if (__instance._mode == 0 && ap._defaultIgnoredTypes.Contains(target._type))
                return;

            if (target._obp != null && (target._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco)
                || target._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)))
                return;

            if (__instance._ignoredObjects.Contains(target) || __instance._potentialContacts.Contains(target))
                return;

            if (!__instance.isInRange(target.getUnityPosition()))
                return;

            Vector3 p1 = missile.transform.position;
            Vector3 p2 = target.transform.position;
            float distU = (p2 - p1).magnitude;
            p1.y += DirectLosHeightOffsetUnity;
            p2.y += DirectLosHeightOffsetUnity;
            if (distU > 1e-4f && Physics.Raycast(p1, p2 - p1, distU * 0.999f, TerrainLayerMask))
                return;

            __instance._potentialContacts.Add(target);
        }
    }

    [HarmonyPatch(typeof(SemiActiveRadarSeeker), "TryToLockOnTarget")]
    internal static class SarhTryLockPropagationPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, SensorSystemRadar> RefGuidingRadar =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, SensorSystemRadar>("_guidingRadar");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, ObjectBase> RefTargetObject =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, ObjectBase>("_targetObject");

        [HarmonyPrefix]
        private static bool Prefix(SemiActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || RefSeekerAmmo == null || RefTargetObject == null)
                return true;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return true;

            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord abortRec)
                && abortRec.BallisticAbortActive)
            {
                return false;
            }

            ObjectBase target = RefTargetObject(__instance);
            if (target == null || target.IsDestroyed || !target.isAirTarget())
                return true;

            SensorSystemRadar guidingRadar = RefGuidingRadar != null ? RefGuidingRadar(__instance) : missile._guidingRadarSystem;
            if (guidingRadar == null)
                guidingRadar = missile._guidingRadarSystem;

            Vector3 illumPos = guidingRadar != null
                ? guidingRadar.SensorPosition
                : (missile._launchPlatform != null ? missile._launchPlatform.transform.position : missile.transform.position);

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            if (guidingRadar != null && guidingRadar._radar != null && guidingRadar._radar._rp != null &&
                guidingRadar._radar._rp._waveLength > 0.001f)
            {
                profile = profile.WithWavelengthOverride(guidingRadar._radar._rp._waveLength);
            }

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            float terrainAltU = Utils.TerrainAltForHorizon(missile, target);
            bool isOverLand = target.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                SeekerStateManager.ToVec3(missile.transform.position),
                SeekerStateManager.ToVec3(illumPos),
                SeekerStateManager.ToVec3(target.transform.position),
                target.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                isOverLand,
                isTargetAirborne: true,
                missile.UniqueID,
                target.UniqueID);

            float illumAttenDb = 0f;
            float missileAttenDb = 0f;
            float chaffLegMult = 1f;
            if (ChaffCloudRegistry.EnableChaffClutter && ChaffCloudRegistry.PassiveSnapshotCount > 0)
            {
                RfBand illumBand = profile.Band;
                if (guidingRadar != null)
                {
                    RfBand catBand = RadarPlugin.IsActive
                        ? RadarStateManager.ResolveProfile(guidingRadar).Band
                        : RfBand.Unknown;
                    if (catBand != RfBand.Unknown)
                        illumBand = catBand;
                    else if (guidingRadar._radar?._rp != null && guidingRadar._radar._rp._waveLength > 0.001f)
                        illumBand = RadarChaffMath.ClassifyBandFromWavelength(guidingRadar._radar._rp._waveLength);
                }

                Vec3 illumVec = SeekerStateManager.ToVec3(illumPos);
                Vec3 missileVec = SeekerStateManager.ToVec3(missile.transform.position);
                Vec3 targetVec = SeekerStateManager.ToVec3(target.transform.position);
                illumAttenDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                    ChaffCloudRegistry.PassiveSnapshots,
                    ChaffCloudRegistry.PassiveSnapshotCount,
                    in illumVec,
                    in targetVec,
                    illumBand,
                    excludeTargetCellMarginMeters: 0f);
                // Exclude target-self cell on missile->target leg so PhysicalChaffPatch owns terminal seduction.
                missileAttenDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                    ChaffCloudRegistry.PassiveSnapshots,
                    ChaffCloudRegistry.PassiveSnapshotCount,
                    in missileVec,
                    in targetVec,
                    illumBand,
                    excludeTargetCellMarginMeters: 150f);
                chaffLegMult = RadarChaffMath.ConvertOneWayDbToLegRangeMult(illumAttenDb, minMult: 0.15f)
                    * RadarChaffMath.ConvertOneWayDbToLegRangeMult(missileAttenDb, minMult: 0.15f);
            }

            float distU = (target.transform.position - missile.transform.position).magnitude;
            float seekerMaxU = missile._ap._seekerPassiveRange > 0f ? missile._ap._seekerPassiveRange : 550f;
            bool deepNotch = eval.Lookdown.IsNotched
                && eval.Lookdown.NotchDepth01 >= 0.70f;
            bool beyondDegradedRange = distU > seekerMaxU * eval.CombinedRangeMultiplier * chaffLegMult;
            bool blocked = eval.IsLockBlocked || deepNotch || beyondDegradedRange;

            SeekerStateManager.RecordEval(
                missile, target, in profile, in eval, isBistatic: true, lockBlocked: eval.IsLockBlocked);
            if (SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord illumRec))
                illumRec.IllumChaffAttenDb = illumAttenDb + missileAttenDb;

            return !blocked;
        }
    }

    [HarmonyPatch(typeof(Missile), "CheckRadioConnection")]
    internal static class SarhAndCommandConnectionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance.IsDestroyed || __instance.ConnectionLost.Value)
                return;

            if (__instance._seeker == null || __instance._ap == null)
                return;

            bool isSarh = __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming;
            bool isCmd = __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.None
                && __instance._ap._midCourseCorrection != null
                && __instance._ap._midCourseCorrection.IsRadioCommand;
            if (!isSarh && !isCmd)
                return;

            SensorSystemRadar guidingRadar = __instance._guidingRadarSystem;
            ObjectBase target = __instance.CurrentIntendedTargetObject;
            if (guidingRadar == null || guidingRadar._radar == null || guidingRadar._radar._rp == null ||
                target == null || target.IsDestroyed || !target.isAirTarget())
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance._ap);
            if (guidingRadar._radar._rp._waveLength > 0.001f)
                profile = profile.WithWavelengthOverride(guidingRadar._radar._rp._waveLength);

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vector3 radarPos = guidingRadar.SensorPosition;
            ObjectBase radarHost = guidingRadar._baseObject != null ? guidingRadar._baseObject : __instance._launchPlatform;
            float terrainAltU = radarHost != null ? Utils.TerrainAltForHorizon(radarHost, target) : 0f;
            bool isOverLand = target.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;
            Vector3 hostVel = radarHost != null ? radarHost.UnityVelocityVector : Vector3.zero;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                SeekerStateManager.ToVec3(radarPos),
                illumPosU: null,
                SeekerStateManager.ToVec3(target.transform.position),
                target.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                SeekerStateManager.ToVec3(hostVel),
                isOverLand,
                isTargetAirborne: true,
                __instance.UniqueID,
                target.UniqueID);

            float uplinkAttenDb = 0f;
            float targetLegAttenDb = 0f;
            float chaffConnMult = 1f;
            if (ChaffCloudRegistry.EnableChaffClutter && ChaffCloudRegistry.PassiveSnapshotCount > 0)
            {
                RfBand guidingBand = RadarPlugin.IsActive
                    ? RadarStateManager.ResolveProfile(guidingRadar).Band
                    : RfBand.Unknown;
                if (guidingBand == RfBand.Unknown && guidingRadar._radar._rp._waveLength > 0.001f)
                    guidingBand = RadarChaffMath.ClassifyBandFromWavelength(guidingRadar._radar._rp._waveLength);

                Vec3 radarVec = SeekerStateManager.ToVec3(radarPos);
                Vec3 missileVec = SeekerStateManager.ToVec3(__instance.transform.position);
                Vec3 targetVec = SeekerStateManager.ToVec3(target.transform.position);
                uplinkAttenDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                    ChaffCloudRegistry.PassiveSnapshots,
                    ChaffCloudRegistry.PassiveSnapshotCount,
                    in radarVec,
                    in missileVec,
                    guidingBand,
                    excludeTargetCellMarginMeters: 0f);
                targetLegAttenDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                    ChaffCloudRegistry.PassiveSnapshots,
                    ChaffCloudRegistry.PassiveSnapshotCount,
                    in radarVec,
                    in targetVec,
                    guidingBand,
                    excludeTargetCellMarginMeters: 150f);
                float uplinkMult = RadarChaffMath.ConvertOneWayDbToSymmetricRangeMult(uplinkAttenDb, minMult: 0.40f);
                float targetLegMult = RadarChaffMath.ConvertOneWayDbToLegRangeMult(targetLegAttenDb, minMult: 0.15f);
                chaffConnMult = uplinkMult * targetLegMult;
            }

            if (isCmd || (isSarh && !__instance._seeker.isActive()))
            {
                SeekerStateManager.RecordEval(
                    __instance, target, in profile, in eval, isBistatic: false, lockBlocked: eval.IsLockBlocked);
            }
            if (SeekerStateManager.TryGetRecord(__instance.UniqueID, out SeekerTelemetryRecord connRec))
                connRec.IllumChaffAttenDb = uplinkAttenDb + targetLegAttenDb;

            float fcrMaxU = guidingRadar._radar._rp._maxRange;
            if (fcrMaxU <= 0f)
                return;

            float distU = (target.transform.position - radarPos).magnitude;
            bool deepNotch = eval.Lookdown.IsNotched
                && eval.Lookdown.NotchDepth01 >= 0.75f
                && distU > fcrMaxU * 0.25f;

            if (isCmd)
            {
                SeekerTelemetryRecord cmdRec = SeekerStateManager.GetOrCreateRecord(__instance, in profile);
                if (cmdRec != null)
                {
                    if (cmdRec.BallisticAbortActive)
                    {
                        __instance.ConnectionLost.Value = true;
                        __instance.ConnectionLostForever.Value = true;
                        return;
                    }
                    SeekerKinematicsHelpers.ObserveTargetForwardAspect(__instance, cmdRec, target);
                    // Pure RadioCommand SAMs must not pull a 180° boomerang turn after passing target.
                    if ((cmdRec.HasEverBeenAheadOfTarget || cmdRec.WasChaffCaptured || __instance._flightStage == WeaponBase.FlightStage.TerminalApproach)
                        && __instance._seeker._lockedOnCountermeasure == null
                        && Vector3.Dot(target.transform.position - __instance.transform.position, __instance.transform.forward) <= 0f)
                    {
                        SeekerKinematicsHelpers.TriggerBallisticAbort(__instance, cmdRec, GameTime.missionElapsedTime, "CMD target behind 90° beam");
                        return;
                    }
                }
            }

            bool baseLinkLost = eval.IsLockBlocked || deepNotch || distU > fcrMaxU * eval.CombinedRangeMultiplier;
            if (baseLinkLost)
            {
                __instance.ConnectionLost.Value = true;
                return;
            }

            // Soft 3.0 s hysteresis on chaff-only connection loss so a single transient frame
            // crossing a fresh chaff cloud does not instantly sever an in-flight SARH/CMD missile.
            bool chaffLinkExceeded = distU > fcrMaxU * eval.CombinedRangeMultiplier * chaffConnMult;
            SeekerTelemetryRecord hysteresisRec = SeekerStateManager.GetOrCreateRecord(__instance, in profile);
            double now = GameTime.missionElapsedTime;
            if (chaffLinkExceeded && hysteresisRec != null)
            {
                if (hysteresisRec.LastChaffCheckTime > 0.0 && now >= hysteresisRec.LastChaffCheckTime)
                {
                    float dt = (float)System.Math.Min(now - hysteresisRec.LastChaffCheckTime, 0.5);
                    hysteresisRec.ChaffLossAccumSec += dt;
                }
                hysteresisRec.LastChaffCheckTime = now;
                if (hysteresisRec.ChaffLossAccumSec >= 3.0f)
                    __instance.ConnectionLost.Value = true;
            }
            else if (hysteresisRec != null)
            {
                hysteresisRec.ChaffLossAccumSec = 0f;
                hysteresisRec.LastChaffCheckTime = now;
            }
        }
    }
}
