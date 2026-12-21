#nullable disable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Radar.State;
using UniRx;
using Unity.Entities;
using UnityEngine;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Full-physics radar track uncertainty (direct linear 1-sigma ECS writes for VehicleTMAUpdate),
    /// sweep-1 bearing-only TMA seed (with 1.01x bestTrack tie-break guard), active FCR non-singular
    /// crisp lock &amp; coast expansion, true 2D altitude masking &amp; stale 3D altitude expiry,
    /// Vehicle.HasLiveTrack compatibility for local + CEC-shared radar TMA tracks, and native
    /// ObjectAltitudeViewModel contact HUD masking.
    /// </summary>
    [HarmonyPatch(typeof(SeaPower.Radar), "CreateRadarTrack")]
    internal static class RadarTrackAccuracyPatch
    {
        private const float VpuBearingFactor = (MathF.PI / 180f) / 3.464f;
        private const float ActiveFcrMaxAgeSec = 2.0f;

        private static readonly AccessTools.FieldRef<SearchRadar, Subject<Entity>> RefSearchSubscribers =
            AccessTools.FieldRefAccess<SearchRadar, Subject<Entity>>("_subscribersImpl");

        private static readonly AccessTools.FieldRef<FireControlRadar, Subject<Entity>> RefFcrSubscribers =
            AccessTools.FieldRefAccess<FireControlRadar, Subject<Entity>>("_subscribersImpl");

        private static readonly ComponentType[] SeedTrackComponents =
        {
            typeof(TrackComponent),
            typeof(TrackBearing)
        };

        [HarmonyPostfix]
        private static void Postfix(
            SeaPower.Radar __instance,
            SensorSystem.SensorType sensorType,
            ObjectBase target,
            Vector3 knownPosition,
            ref Entity __result)
        {
            if (!RadarPlugin.IsActive || __result == Entity.Null || __instance?._parentRadarSystem == null || target == null)
                return;

            // Pitfall #73: Skip friendly targets and AI_Marker objects.
            if (target is AI_Marker || RadarStateManager.IsFriendlyTarget(__instance._homeObject, target))
                return;

            SensorSystemRadar ssr = __instance._parentRadarSystem;
            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            bool isSlaved = profile.IsSlavedIlluminator;

            // Pitfall #63 & #61: Skip synthetic/IFF helper sensors; keep slaved CW illuminators crisp + 3D.
            if (!isSlaved && RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                return;

            Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null)
                return;

            EntityManager em = world.EntityManager;
            if (!em.Exists(__result) || !em.HasComponent<TrackComponent>(__result))
                return;

            bool isFcr = __instance is FireControlRadar || sensorType == SensorSystem.SensorType.FCR;
            RadarTargetDomain domain = RadarStateManager.ClassifyTargetDomain(target);
            bool isAirborne = domain == RadarTargetDomain.Airborne;
            RadarParameters rp = ssr._radar?._rp;
            Vector3 srcPos = ssr._mountObject != null
                ? ssr.SensorPosition
                : (__instance._homeObject != null ? __instance._homeObject.transform.position : Vector3.zero);
            float distMeters = (target.transform.position - srcPos).magnitude * SpearUnits.MetersPerUnity;
            if (distMeters < 100f) distMeters = 100f;

            float r0Meters = distMeters * 1.5f;
            float rFinalMeters = distMeters * 1.5f;
            float nomBwDeg = rp != null ? rp._beamWidth : 0f;
            float broadBwDeg = nomBwDeg;
            float rangeResM = rp != null ? rp._rangeResolution : 0f;
            bool isJammed = false;

            if (RadarStateManager.TryGetTrackEval(ssr, target, out RadarTrackEvalEntry eval))
            {
                if (eval.R0Meters > 1f) r0Meters = eval.R0Meters;
                if (eval.RFinalMeters > 1f) rFinalMeters = eval.RFinalMeters;
                if (eval.DistMeters > 10f) distMeters = eval.DistMeters;
                if (eval.BroadenedBeamWidthDeg > 0.05f) broadBwDeg = eval.BroadenedBeamWidthDeg;
                isJammed = eval.IsJammed;
            }

            bool isCoasting = false;
            float coastFrac = 0f;
            if (isFcr && !isSlaved)
                RadarStateManager.TryGetFcrCoastState(ssr, target, in profile, out isCoasting, out coastFrac);

            // Preserve vanilla damaged-radar linear error floors (Pitfall #62).
            float dmgBearDeg = 0f;
            float dmgRangeM = 0f;
            switch (ssr.CurrentDamageType)
            {
                case DamageValues.DamageType.Light: dmgBearDeg = 5f; dmgRangeM = 5f * 1851.9999f; break;
                case DamageValues.DamageType.Medium: dmgBearDeg = 10f; dmgRangeM = 10f * 1851.9999f; break;
                case DamageValues.DamageType.Severe: dmgBearDeg = 15f; dmgRangeM = 20f * 1851.9999f; break;
                case DamageValues.DamageType.Destroyed: dmgBearDeg = 20f; dmgRangeM = 115f * 1851.9999f; break;
            }

            RadarTrackingResult tr = RadarTrackingMath.EvaluateTrackUncertainty(
                in profile,
                isFcr,
                isCoasting,
                coastFrac,
                isAirborne,
                distMeters,
                r0Meters,
                rFinalMeters,
                nomBwDeg,
                broadBwDeg,
                rangeResM,
                isJammed,
                dmgBearDeg,
                dmgRangeM);

            RadarStateManager.UpdateTrackEvalUncertainty(ssr, target, in tr);

            if (RadarConfig.EnableTrackUncertainty)
            {
                // Pitfall #52: Overwrite TrackBearing & TrackRangeInMeters directly with linear 1-sigma values
                // (VehicleTMAUpdate passes .Error linearly without sqrt, bypassing Radar.cs squaring).
                if (em.HasComponent<TrackBearing>(__result))
                {
                    TrackBearing tb = em.GetComponentData<TrackBearing>(__result);
                    float origBearingDeg = tb.Estimate.Estimate;
                    tb.Estimate.Error = tr.EcsBearingErrorDeg;
                    em.SetComponentData(__result, tb);

                    // Pitfall #53, #74 & #84: First-sweep bearing-only seed so VehicleTMAUpdate immediately runs
                    // UpdateWithBearingAndRange on realEntity in the same ECS tick (1.01x error so realEntity wins bestTrack).
                    // Applies to both SearchRadar and coasting FireControlRadar tracks routed to TMA.
                    if (!tr.IsCrispLock && WillRouteToTma(distMeters, tr.EcsBearingErrorDeg, tr.EcsRangeErrorMeters))
                    {
                        TryEmitFirstSweepSeed(__instance, sensorType, __instance._homeObject, target, ssr, origBearingDeg, tr.EcsBearingErrorDeg);
                    }
                }

                if (em.HasComponent<TrackRangeInMeters>(__result))
                {
                    TrackRangeInMeters trm = em.GetComponentData<TrackRangeInMeters>(__result);
                    trm.Estimate.Error = tr.EcsRangeErrorMeters;
                    em.SetComponentData(__result, trm);
                }

                // Pitfall #56: Short MaxAge on active FCR locks for swift transition to coasting ellipse.
                if (isFcr && tr.IsCrispLock)
                {
                    TrackComponent tc = em.GetComponentData<TrackComponent>(__result);
                    tc.MaxAge = ActiveFcrMaxAgeSec;
                    em.SetComponentData(__result, tc);
                    RadarStateManager.FcrTightLockEvents++;
                }
            }

            if (RadarConfig.Enable2DAltitudeMasking && isAirborne)
            {
                if (!tr.Has3DAltitude)
                {
                    if (em.HasComponent<TrackAltitude>(__result))
                        em.RemoveComponent<TrackAltitude>(__result);
                    RadarStateManager.Altitude2DMaskedEvents++;
                }
                else if (em.HasComponent<TrackAltitude>(__result))
                {
                    float sweepPeriod = (!isFcr && ssr._radar != null)
                        ? RadarAntennaMath.ResolveEffectiveSweepPeriod(
                            in profile,
                            ssr._type == SensorSystemRadar.RadarType.DirectedSearch,
                            ssr.ScanPeriodSeconds,
                            false,
                            1f)
                        : 2.0f;
                    float offsetM = RadarTrackingMath.ComputeDeterministicAltitudeOffsetMeters(
                        target.UniqueID,
                        ssr.GetHashCode(),
                        GameTime.missionElapsedTime,
                        sweepPeriod,
                        tr.AltitudeSigmaMeters);
                    float altSigmaU = tr.AltitudeSigmaMeters * SpearUnits.UnityPerMeter;
                    em.SetComponentData(__result, new TrackAltitude
                    {
                        Estimate = new PointEstimate
                        {
                            Estimate = MathF.Max(0f, knownPosition.y + offsetM * SpearUnits.UnityPerMeter),
                            Error = altSigmaU * altSigmaU
                        }
                    });
                }
            }
        }

        private static bool WillRouteToTma(float distMeters, float ecsBearErrDeg, float ecsRangeErrM)
        {
            float crossVpu = distMeters * MathF.Sqrt(MathF.Max(ecsBearErrDeg, 0f)) * VpuBearingFactor;
            return (crossVpu * crossVpu) > 10000f || ecsRangeErrM > 10000f;
        }

        private static void TryEmitFirstSweepSeed(
            SeaPower.Radar radar,
            SensorSystem.SensorType sensorType,
            ObjectBase host,
            ObjectBase target,
            SensorSystemRadar ssr,
            float bearingDeg,
            float realBearErrDeg)
        {
            Taskforce tf = host?._taskforce;
            if (tf == null || target == null)
                return;

            // Skip seeding on mid-battle save loads where the vehicle already has an extrapolated TMA track.
            PlottingTable table = tf.PlottingTable;
            if (table != null && table.LocalVehicles.TryGetValue(target, out Vehicle existing) &&
                existing != null && existing.ExtrapolatedPosition.HasValue)
            {
                return;
            }

            if (!RadarStateManager.TryMarkTmaSeeded(tf, target.UniqueID))
                return;

            Subject<Entity> subs = null;
            if (radar is SearchRadar sr)
                subs = RefSearchSubscribers != null ? RefSearchSubscribers(sr) : null;
            else if (radar is FireControlRadar fcr)
                subs = RefFcrSubscribers != null ? RefFcrSubscribers(fcr) : null;

            Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (subs == null || world == null)
                return;

            // Pitfall #76: Use the 7-arg MakeEmptyTrack overload (sets Confidence=0f and safe MaxAge=10f
            // fallback when _dataLinkUpdateRate == 0; the 8-arg overload produces MaxAge=0).
            Entity seed = TrackComponent.MakeEmptyTrack(
                world,
                host,
                target,
                ssr.DisplayName.Value,
                sensorType,
                ssr.InstanceEntity,
                SeedTrackComponents);

            EntityManager em = world.EntityManager;
            em.SetComponentData(seed, new TrackBearing
            {
                Estimate = new PointEstimate
                {
                    Estimate = bearingDeg,
                    // Pitfall #74: strictly larger than realEntity so realEntity wins VehicleTMAUpdate.bestTrack.
                    Error = realBearErrDeg * 1.01f
                }
            });
            subs.OnNext(seed);
        }
    }

    /// <summary>
    /// Pitfall #70 &amp; #71: Ensures TMA-routed SearchRadar/FCR tracks (both local and CEC-shared via
    /// SharedSensorFix.Report.Observations) keep Vehicle.HasLiveTrack == true so vanilla OODA,
    /// Engagement Board, SPEAR.EW Auto-Crew/Shot Caller, and SPEAR.Seeker [DL CUE] stay active.
    /// ESM-only and passive-sonar-only tracks remain strictly false.
    /// </summary>
    [HarmonyPatch(typeof(Vehicle), "get_HasLiveTrack")]
    internal static class VehicleHasLiveTrackPatch
    {
        private const SensorSystem.SensorTypeSet RadarTrackMask =
            SensorSystem.SensorTypeSet.SearchRadar | SensorSystem.SensorTypeSet.FCR;

        [HarmonyPostfix]
        private static void Postfix(Vehicle __instance, ref bool __result)
        {
            if (__result || !RadarPlugin.IsActive || !RadarConfig.EnableTrackUncertainty ||
                __instance == null || __instance.IsDormant.Value || !__instance.ExtrapolatedPosition.HasValue)
            {
                return;
            }

            // Fast path: local radar track rebuilt fresh every tick by VehicleSourcesUpdate.
            if ((__instance.DetectingSensors & RadarTrackMask) != 0)
            {
                __result = true;
                return;
            }

            // CEC-shared path: zero-GC scan of SharedSensorFix.Report.Observations (FixedList512Bytes).
            Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null || __instance.Entity == Entity.Null)
                return;

            EntityManager em = world.EntityManager;
            if (!em.Exists(__instance.Entity) || !em.HasComponent<VehicleComponent>(__instance.Entity))
                return;

            Entity state = em.GetComponentData<VehicleComponent>(__instance.Entity).CurrentState;
            if (state == Entity.Null || !em.HasComponent<SharedSensorFix>(state))
                return;

            SharedSensorFix fix = em.GetComponentData<SharedSensorFix>(state);
            if (fix.HasReport == 0)
                return;

            float now = GameTime.missionSessionTime;
            float dilation = VehicleAgeOut.Dilation;
            var obs = fix.Report.Observations;
            for (int i = 0; i < obs.Length; i++)
            {
                SharedSensorObservation o = obs[i];
                if ((o.SensorType == SensorSystem.SensorType.SearchRadar || o.SensorType == SensorSystem.SensorType.FCR) &&
                    o.Epoch.AgeFrom(now) <= o.MaxAge * dilation)
                {
                    __result = true;
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Pitfall #54, #56, #57 &amp; #66:
    /// - Zeros tiny active-FCR DetectedPosition Eigpairs (&lt;= 15 m) for zero yellow ring at max zoom.
    /// - Expires stale managed _detTrackEpochLive immediately on active FCR coasting.
    /// - Clears expired/absent Vehicle.Altitude on airborne non-friendly contacts (fixes vanilla infinite carryover).
    /// </summary>
    internal static class VehicleTransferHelpers
    {
        private static readonly AccessTools.FieldRef<Vehicle, float> RefDetTrackEpochLive =
            AccessTools.FieldRefAccess<Vehicle, float>("_detTrackEpochLive");

        internal static void ApplyPostTransfer(
            Vehicle v,
            EntityManager em,
            bool hasDetectedPos,
            bool hasEstimatedPos,
            bool hasDetectedAlt)
        {
            if (!RadarPlugin.IsActive || v == null)
                return;

            // Pitfall #54: Collapse tiny non-singular active FCR Eigpairs so ErrorEllipseViewModel disposes cleanly.
            if (RadarConfig.EnableTrackUncertainty && v.DetectedPosition.HasValue)
            {
                var dp = v.DetectedPosition.Value;
                if (dp.Item2.MajorStdDev <= 15.0 && (dp.Item2.MajorStdDev > 0.0 || dp.Item2.MinorStdDev > 0.0))
                {
                    v.DetectedPosition = (dp.Item1, default(PositionEigpairs), dp.Item3);
                }
            }

            // Pitfall #56 & #77: Open yellow ring immediately when this side's FCR enters coasting.
            if (RadarConfig.EnableTrackUncertainty && !hasDetectedPos && hasEstimatedPos &&
                v.Object != null && RefDetTrackEpochLive != null &&
                RadarStateManager.IsAnyFcrCoastingOnTarget(v.ReportingSide, v.Object))
            {
                RefDetTrackEpochLive(v) = -9999f;
            }

            // Pitfall #57 & #59: Clear stale cached altitude on airborne non-friendly contacts only.
            if (RadarConfig.Enable2DAltitudeMasking && v.Object != null && v.Object.isAirTarget() &&
                !v.Object.AcceptsOrdersFromPlayer && v.CurrentRelationship() != RelationsState.Friendly)
            {
                if (!hasDetectedAlt)
                {
                    v.Altitude = null;
                    return;
                }

                if (v.Entity != Entity.Null && em.Exists(v.Entity) && em.HasComponent<VehicleComponent>(v.Entity))
                {
                    Entity state = em.GetComponentData<VehicleComponent>(v.Entity).CurrentState;
                    if (state != Entity.Null && em.HasComponent<DetectedAltitude>(state))
                    {
                        DetectedAltitude da = em.GetComponentData<DetectedAltitude>(state);
                        if (da.Epoch.AgeFrom(GameTime.missionSessionTime) > da.MaxAge * VehicleAgeOut.Dilation)
                            v.Altitude = null;
                    }
                }
            }
        }
    }

    [HarmonyPatch]
    internal static class VehicleTransferSnapshotPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(Vehicle), "TransferFromSnapshot",
                new[] { typeof(VehicleSnapshot).MakeByRefType(), typeof(EntityManager) });

        [HarmonyPostfix]
        private static void Postfix(Vehicle __instance, in VehicleSnapshot snap, EntityManager em)
        {
            VehicleTransferHelpers.ApplyPostTransfer(
                __instance,
                em,
                snap.HasDetectedPosition != 0,
                snap.HasEstimatedPosition != 0,
                snap.HasDetectedAltitude != 0);
        }
    }

    [HarmonyPatch]
    internal static class VehicleTransferComponentsPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(Vehicle), "TransferFromComponents",
                new[] { typeof(EntityManager), typeof(VehicleComponent).MakeByRefType() });

        [HarmonyPostfix]
        private static void Postfix(Vehicle __instance, EntityManager em, in VehicleComponent veh)
        {
            bool hasDetPos = veh.CurrentState != Entity.Null && em.HasComponent<DetectedPosition>(veh.CurrentState);
            bool hasEstPos = veh.CurrentState != Entity.Null && em.HasComponent<EstimatedPosition>(veh.CurrentState);
            bool hasDetAlt = veh.CurrentState != Entity.Null && em.HasComponent<DetectedAltitude>(veh.CurrentState);
            VehicleTransferHelpers.ApplyPostTransfer(__instance, em, hasDetPos, hasEstPos, hasDetAlt);
        }
    }

    /// <summary>
    /// Pitfall #58, #59 &amp; #67: Replaces ContactBaseViewModel(Vehicle)'s direct vehicle.Object.Altitude
    /// cheat with fused Vehicle.Altitude on airborne non-friendly contacts while preserving the native
    /// ObjectAltitudeViewModel concrete type required by NoesisGUI's DataTemplate.
    /// </summary>
    [HarmonyPatch]
    internal static class ContactAltitudeHudPatch
    {
        private const float UnityToFeet = 220.47266f;

        private static readonly AccessTools.FieldRef<ContactBaseViewModel, CompositeDisposable> RefDisposer =
            AccessTools.FieldRefAccess<ContactBaseViewModel, CompositeDisposable>("disposer");

        private static readonly FieldInfo FieldObjectYPos =
            AccessTools.Field(typeof(ContactBaseViewModel), "<ObjectYPositionViewModel>k__BackingField");

        private static readonly MethodInfo MethodOnPropertyChanged =
            AccessTools.Method(typeof(ContactBaseViewModel), "OnPropertyChanged", new[] { typeof(string) });

        private static readonly object[] YPosChangedArgs = { "ObjectYPositionViewModel" };

        private static readonly Type TypeObjectAltitudeVm =
            AccessTools.TypeByName("SeapowerUI.ViewModels.ObjectAltitudeViewModel");

        private static readonly FieldInfo FieldObjectAltitude =
            TypeObjectAltitudeVm != null
                ? AccessTools.Field(TypeObjectAltitudeVm, "<ObjectAltitude>k__BackingField")
                : null;

        private static MethodBase TargetMethod() =>
            AccessTools.Constructor(typeof(ContactBaseViewModel), new[] { typeof(Vehicle) });

        [HarmonyPostfix]
        private static void Postfix(ContactBaseViewModel __instance, Vehicle vehicle)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.Enable2DAltitudeMasking)
                return;

            // Pitfall #59: Never mask friendly/allied aircraft or non-airborne targets.
            if (__instance == null || vehicle?.Object == null || !vehicle.Object.isAirTarget() ||
                vehicle.CurrentRelationship() == RelationsState.Friendly)
            {
                return;
            }

            if (RefDisposer == null || FieldObjectYPos == null || FieldObjectAltitude == null ||
                MethodOnPropertyChanged == null || TypeObjectAltitudeVm == null)
            {
                return;
            }

            object currentVm = FieldObjectYPos.GetValue(__instance);
            if (currentVm == null || currentVm.GetType() != TypeObjectAltitudeVm)
                return;

            CompositeDisposable disposer = RefDisposer(__instance);
            if (disposer == null)
                return;

            // Dispose the original vehicle.Object.Altitude subscription to prevent leaks.
            if (FieldObjectAltitude.GetValue(currentVm) is IDisposable origProp)
                origProp.Dispose();

            var fusedAltFeet = new ReactiveProperty<float>(0f);
            ReadOnlyReactiveProperty<float> fusedReadOnly = fusedAltFeet.ToReadOnlyReactiveProperty();
            FieldObjectAltitude.SetValue(currentVm, fusedReadOnly);
            disposer.Add(fusedAltFeet);
            disposer.Add(fusedReadOnly);

            bool currentlyVisible = true;
            void SyncVisibility()
            {
                // Pitfall #85: Restore true altitude immediately if Unknown target is later identified as Friendly.
                if (!RadarPlugin.IsActive || !RadarConfig.Enable2DAltitudeMasking || vehicle.CurrentRelationship() == RelationsState.Friendly)
                {
                    fusedAltFeet.Value = MathF.Max(0f, vehicle.Object.getHeightInFeet());
                    if (!currentlyVisible)
                    {
                        currentlyVisible = true;
                        FieldObjectYPos.SetValue(__instance, currentVm);
                        MethodOnPropertyChanged.Invoke(__instance, YPosChangedArgs);
                    }
                    return;
                }

                if (vehicle.Altitude.HasValue)
                {
                    fusedAltFeet.Value = MathF.Max(0f, vehicle.Altitude.Value.Value.Estimate * UnityToFeet);
                    if (!currentlyVisible)
                    {
                        currentlyVisible = true;
                        FieldObjectYPos.SetValue(__instance, currentVm);
                        MethodOnPropertyChanged.Invoke(__instance, YPosChangedArgs);
                    }
                }
                else
                {
                    if (currentlyVisible)
                    {
                        currentlyVisible = false;
                        FieldObjectYPos.SetValue(__instance, null);
                        MethodOnPropertyChanged.Invoke(__instance, YPosChangedArgs);
                    }
                }
            }

            SyncVisibility();
            EventHandler<EventArgs> handler = (_, __) => SyncVisibility();
            vehicle.Updated += handler;
            disposer.Add(Disposable.Create(() => vehicle.Updated -= handler));
        }
    }

    /// <summary>
    /// Pitfall #86: Guards vanilla EngageAirContact.HighYoYo and Scissors against InvalidOperationException
    /// when a 2D-radar-tracked target has Vehicle.Altitude == null (unchecked .Altitude.Value dereference).
    /// </summary>
    [HarmonyPatch(typeof(AircraftStates.EngageAirContact.HighYoYo), "onFixedUpdate")]
    internal static class HighYoYoAltitudeGuardPatch
    {
        private static readonly AccessTools.FieldRef<AircraftStates.EngageAirContact.HighYoYo, AircraftStates.EngageAirContact> RefParent =
            AccessTools.FieldRefAccess<AircraftStates.EngageAirContact.HighYoYo, AircraftStates.EngageAirContact>("_parentState");

        [HarmonyPrefix]
        private static bool Prefix(AircraftStates.EngageAirContact.HighYoYo __instance)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.Enable2DAltitudeMasking || __instance == null || RefParent == null)
                return true;

            AircraftStates.EngageAirContact parent = RefParent(__instance);
            Vehicle tv = parent?.targetVehicle;
            if (tv == null || !tv.KnownUnityPosition.HasValue)
                return false;

            if (!tv.Altitude.HasValue)
            {
                if (__instance._aircraft?.Motioncontroller != null)
                    __instance._aircraft.Motioncontroller.CommandPosition = tv.KnownUnityPosition.Value;
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(AircraftStates.EngageAirContact.Scissors), "onFixedUpdate")]
    internal static class ScissorsAltitudeGuardPatch
    {
        private static readonly AccessTools.FieldRef<AircraftStates.EngageAirContact.Scissors, AircraftStates.EngageAirContact> RefParent =
            AccessTools.FieldRefAccess<AircraftStates.EngageAirContact.Scissors, AircraftStates.EngageAirContact>("_parentState");

        private static readonly AccessTools.FieldRef<AircraftStates.EngageAirContact.Scissors, bool> RefSnakeLeft =
            AccessTools.FieldRefAccess<AircraftStates.EngageAirContact.Scissors, bool>("_snakeLeft");

        [HarmonyPrefix]
        private static bool Prefix(AircraftStates.EngageAirContact.Scissors __instance)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.Enable2DAltitudeMasking || __instance == null || RefParent == null)
                return true;

            AircraftStates.EngageAirContact parent = RefParent(__instance);
            Vehicle tv = parent?.targetVehicle;
            if (tv == null || !tv.KnownUnityPosition.HasValue)
                return false;

            if (!tv.Altitude.HasValue)
            {
                Aircraft ac = __instance._aircraft;
                if (ac?.Motioncontroller != null && RefSnakeLeft != null)
                {
                    bool snakeLeft = RefSnakeLeft(__instance);
                    Vector3 cmdPos = Utils.RotatePointAroundPivot(
                        tv.KnownUnityPosition.Value,
                        ac.transform.position,
                        new Vector3(0f, snakeLeft ? 30f : -30f, 0f));
                    ac.Motioncontroller.CommandPosition = cmdPos;
                    if (Mathf.Abs(Utils.AngleOffAroundAxis(cmdPos - ac.transform.position, ac.transform.forward, Vector3.up)) < 2f)
                        RefSnakeLeft(__instance) = !snakeLeft;
                }
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Hides the vanilla tactical-map "\nAlt: 0 ft" line on MapUnitViewModel.ContactInfoLine3
    /// for non-friendly airborne contacts whose 2D-only radar track has Vehicle.Altitude == null.
    /// Runs at Priority.High on set_ContactInfoLine3 so tactical map mods (e.g. BetterTacMap)
    /// cache the already-masked vanilla string and append CPA/Age once without duplication.
    /// </summary>
    internal static class MapLabelAltitudeMaskState
    {
        internal sealed class MaskFlag
        {
            public bool WasMasked;
        }

        internal static readonly ConditionalWeakTable<MapUnitViewModel, MaskFlag> Flags =
            new ConditionalWeakTable<MapUnitViewModel, MaskFlag>();

        internal static readonly FieldInfo FieldAltitudeText =
            AccessTools.Field(typeof(MapUnitViewModel), "_altitudeText");

        private static string _cachedAltitudeText;

        internal static string GetAltitudePrefix()
        {
            if (!string.IsNullOrEmpty(_cachedAltitudeText))
                return _cachedAltitudeText;
            if (FieldAltitudeText != null && FieldAltitudeText.GetValue(null) is string s && !string.IsNullOrEmpty(s))
                _cachedAltitudeText = s;
            return _cachedAltitudeText;
        }

        internal static bool ShouldMask(MapUnitViewModel vm)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.Enable2DAltitudeMasking || vm == null)
                return false;

            Vehicle vehicle = vm.Unit;
            ObjectBase obj = vehicle?.BaseObject;
            if (obj == null || obj.IsDestroyed || (!obj.IsAirUnit && !obj.isWeapon()))
                return false;

            if (obj.IsPlayerObject || vehicle.CurrentRelationship() == RelationsState.Friendly)
                return false;

            return !vehicle.Altitude.HasValue;
        }
    }

    [HarmonyPatch(typeof(MapUnitViewModel), nameof(MapUnitViewModel.ContactInfoLine3), MethodType.Setter)]
    internal static class MapLabelAltitudeSetterPatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static void Prefix(MapUnitViewModel __instance, ref string value)
        {
            if (!MapLabelAltitudeMaskState.ShouldMask(__instance))
                return;

            string altPrefix = MapLabelAltitudeMaskState.GetAltitudePrefix();
            if (RadarTrackingMath.TryStripMapAltitudeLine(value, altPrefix, out string stripped))
            {
                value = stripped;
                MapLabelAltitudeMaskState.Flags.GetOrCreateValue(__instance).WasMasked = true;
            }
        }
    }

    [HarmonyPatch(typeof(MapUnitViewModel), "UpdateContactInfoLine3")]
    internal static class MapLabelAltitudeUpdatePatch
    {
        private static readonly AccessTools.FieldRef<MapUnitViewModel, bool> RefLine3Initialized =
            AccessTools.FieldRefAccess<MapUnitViewModel, bool>("_line3Initialized");

        [HarmonyPrefix]
        private static void Prefix(MapUnitViewModel __instance)
        {
            if (__instance == null || RefLine3Initialized == null)
                return;

            bool shouldMask = MapLabelAltitudeMaskState.ShouldMask(__instance);
            if (shouldMask)
            {
                string altPrefix = MapLabelAltitudeMaskState.GetAltitudePrefix();
                if (RadarTrackingMath.ContainsMapAltitudeLine(__instance.ContactInfoLine3, altPrefix))
                {
                    // Force a single clean rebuild through set_ContactInfoLine3 when transitioning to 2D
                    // or toggling Enable2DAltitudeMasking ON while range/altitude-feet cache hasn't changed.
                    RefLine3Initialized(__instance) = false;
                }
            }
            else if (MapLabelAltitudeMaskState.Flags.TryGetValue(__instance, out var flag) && flag.WasMasked)
            {
                // Force a single clean rebuild when toggling Enable2DAltitudeMasking OFF or when an
                // Unknown 2D contact is identified as Friendly while Vehicle.Altitude is still null.
                flag.WasMasked = false;
                RefLine3Initialized(__instance) = false;
            }
        }
    }
}
