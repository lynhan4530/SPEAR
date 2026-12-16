#nullable disable
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
    internal static class ActiveSeekerSearchScopePatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        internal struct SearchContextState
        {
            public Missile PrevMissile;
            public RfSeekerProfile PrevProfile;
            public EnvironmentSnapshot PrevEnv;
        }

        [HarmonyPrefix]
        private static void Prefix(ActiveRadarSeeker __instance, out SearchContextState __state)
        {
            __state.PrevMissile = SeekerStateManager.ActiveSeekerMissile;
            __state.PrevProfile = SeekerStateManager.ActiveSeekerProfile;
            __state.PrevEnv = SeekerStateManager.ActiveSeekerEnv;

            if (!SeekerPlugin.IsActive || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsPhase1RfMissile(missile))
                return;

            SeekerStateManager.ActiveSeekerMissile = missile;
            SeekerStateManager.ActiveSeekerProfile = SeekerStateManager.ResolveProfile(missile._ap);
            SeekerStateManager.ActiveSeekerEnv = SeekerStateManager.CaptureEnvironmentSnapshot();
        }

        [HarmonyFinalizer]
        private static void Finalizer(SearchContextState __state)
        {
            SeekerStateManager.ActiveSeekerMissile = __state.PrevMissile;
            SeekerStateManager.ActiveSeekerProfile = __state.PrevProfile;
            SeekerStateManager.ActiveSeekerEnv = __state.PrevEnv;
        }
    }

    [HarmonyPatch]
    internal static class ActiveSeekerRadarEchoPatch
    {
        private static MethodBase TargetMethod()
        {
            MethodInfo[] methods = typeof(RadarCalculator).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != nameof(RadarCalculator.createRadarEcho))
                    continue;

                ParameterInfo[] ps = m.GetParameters();
                for (int j = 0; j < ps.Length; j++)
                {
                    if (ps[j].ParameterType == typeof(Globals.Frequency) && ps[j].Name == "frequency")
                        return m;
                }
            }
            return null;
        }

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(
            Vector3 sourcePosition,
            ObjectBase potentialContact,
            ref SensorEcho sensorEcho,
            ref bool __result)
        {
            Missile missile = SeekerStateManager.ActiveSeekerMissile;
            if (missile == null || !SeekerPlugin.IsActive || !__result || sensorEcho == null || potentialContact == null)
                return;

            RfSeekerProfile profile = SeekerStateManager.ActiveSeekerProfile;
            EnvironmentSnapshot env = SeekerStateManager.ActiveSeekerEnv;

            // Phase 2: Flat-plate AESA off-boresight aperture projection cos^0.625(theta)
            // applies to ALL targets (airborne and surface). Mechanical dishes tilt their full aperture.
            if (SeekerConfig.EnableGimbalAndAntennaPhysics)
            {
                Vector3 fwd = missile.transform.forward;
                Vector3 toTarget = potentialContact.transform.position - sourcePosition;
                if (missile._poppingUp || missile._hasPoppedUp)
                {
                    fwd.y = 0f;
                    toTarget.y = 0f;
                }

                float offBoresightDeg = toTarget.sqrMagnitude > 1e-6f ? Vector3.Angle(fwd, toTarget) : 0f;
                float scanMult = profile.Antenna == AntennaKind.ElectronicallySteered
                    ? SeekerKinematicsMath.ComputeAesaScanLossRangeMult(offBoresightDeg)
                    : 1f;

                bool isTrackedContact = potentialContact == missile.CurrentIntendedTargetObject
                    || missile.CurrentIntendedTargetObject == null;
                if (isTrackedContact)
                {
                    SeekerTelemetryRecord rec = SeekerStateManager.GetOrCreateRecord(missile, in profile);
                    if (rec != null)
                    {
                        rec.LastOffBoresightDeg = offBoresightDeg;
                        rec.LastAesaScanLossMult = scanMult;
                        bool scanLossActive = profile.Antenna == AntennaKind.ElectronicallySteered && scanMult < 0.95f;
                        if (scanLossActive && !rec.PrevAesaScanLoss)
                        {
                            SeekerStateManager.AesaScanLossEvents++;
                            if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                                SeekerPlugin.Log.LogInfo($"[Seeker][P2] AESA SCAN LOSS {rec.AmmoName}#{missile.UniqueID} offBore={offBoresightDeg:F1}° mult={scanMult:F3}");
                        }
                        rec.PrevAesaScanLoss = scanLossActive;
                    }
                }

                if (scanMult < 0.9999f)
                {
                    sensorEcho._maxDetectionRange *= scanMult;
                    sensorEcho._minBurnThroughRange *= scanMult;
                    if (sensorEcho._distanceToSensorInM * SpearUnits.UnityPerMeter > sensorEcho._minBurnThroughRange)
                    {
                        __result = false;
                        return;
                    }
                }
            }

            // Surface vessels, submarines, land units, and chaff are never Doppler-notched or sea-skimmer multipathed.
            if (!potentialContact.isAirTarget())
                return;

            float terrainAltU = Utils.TerrainAltForHorizon(missile, potentialContact);
            bool isOverLand = potentialContact.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = potentialContact.AltitudeOverClutter * SpearUnits.MetersPerUnity;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                SeekerStateManager.ToVec3(sourcePosition),
                illumPosU: null,
                SeekerStateManager.ToVec3(potentialContact.transform.position),
                potentialContact.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(potentialContact.UnityVelocityVector),
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                isOverLand,
                isTargetAirborne: true,
                missile.UniqueID,
                potentialContact.UniqueID,
                SeekerConfig.EnableLookdownAndDoppler,
                SeekerConfig.EnableSeaSkimmerMultipath,
                SeekerConfig.EnableWaveShadowing);

            bool shouldRecord = potentialContact == missile.CurrentIntendedTargetObject
                || missile.CurrentIntendedTargetObject == null;
            if (shouldRecord)
            {
                SeekerStateManager.RecordEval(
                    missile, potentialContact, in profile, in eval, isBistatic: false, lockBlocked: eval.IsLockBlocked);
            }

            if (eval.CombinedRangeMultiplier < 0.9999f)
            {
                sensorEcho._maxDetectionRange *= eval.CombinedRangeMultiplier;
                sensorEcho._minBurnThroughRange *= eval.CombinedRangeMultiplier;
            }

            if (eval.IsLockBlocked || (sensorEcho._distanceToSensorInM * SpearUnits.UnityPerMeter > sensorEcho._minBurnThroughRange))
            {
                __result = false;
            }
        }
    }
}
