#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class UnitPodAndSurgeState
    {
        internal ObjectBase UnitRef;
        internal SensorSystemECM PrimaryJammer;
        internal SensorSystemECM SecondaryJammer;
        internal int TotalOffensivePods;
        internal int CorridorPodCount;
        internal int SecondaryPodCount;
        internal int CombinedSimultaneousBands = 1;
        internal float EffectiveCoverRangeNm;
        internal int ScreenedFriendlyCount;
        internal uint Tier1ThreatMask;
        internal uint Tier2ThreatMask;
        internal uint FocusedBandMask;
        internal float NearestHostileSamNm = 999f;

        internal float Heat;
        internal bool IsSurging;
        internal bool IsOverheated;
        internal double LastThermalTime = -1.0;
        internal double LastSenseTime = -10.0;
        internal double LastUnscaledSenseTime = -10.0;
        internal double LastTickTime = -1.0;
        internal double LastSecondaryAcquireTime = -10.0;
        internal bool ForceSenseDirty;

        // Phase 5 Airborne Power, 3D Geometry & MultiBeamAESA State (zero-GC value fields)
        internal EcmArchitecture PrimaryArchitecture = EcmArchitecture.Barrage;
        internal JammerPowerSource PrimaryPowerSource = JammerPowerSource.ShipOrLand;
        internal AirframeEwBusClass BusClass = AirframeEwBusClass.None;
        internal float LiveRatPowerMult = 1.0f;
        internal float LiveFuelDragMult = 1.0f;
        internal float LiveAltCoolPct;
        internal float LiveBankRollDeg;
        internal float LiveBankMaskMult = 1.0f;
        internal bool LiveQuietJamming;
        internal int ActiveVirtualBeamCount;
        internal int UncoveredThreatBearingCount;
        internal ObjectBase VirtualBeam2Target;
        internal Vector3 VirtualBeam2Dir3D;
        internal float VirtualBeam2HeadingDeg;
        internal string VirtualBeam2Label = string.Empty;
        internal ObjectBase VirtualBeam3Target;
        internal Vector3 VirtualBeam3Dir3D;
        internal float VirtualBeam3HeadingDeg;
        internal string VirtualBeam3Label = string.Empty;
    }

    internal static class EwMultiPodAndSurgeManager
    {
        private struct ThreatCluster
        {
            internal ObjectBase Representative;
            internal Vector3 Dir3D;
            internal float HeadingDeg;
            internal float BestScore;
            internal bool Active;
        }

        private const float RadToDeg = 57.29578f;

        private static readonly ThreatCluster[] _threatClusters = new ThreatCluster[16];

        private static readonly Dictionary<int, UnitPodAndSurgeState> _statesByUnitId =
            new Dictionary<int, UnitPodAndSurgeState>(64);

        private static readonly HashSet<SensorSystemECM> _managedSecondaryPods =
            new HashSet<SensorSystemECM>();

        internal static void ResetMission()
        {
            _statesByUnitId.Clear();
            _managedSecondaryPods.Clear();
            Array.Clear(_threatClusters, 0, _threatClusters.Length);
        }

        internal static bool IsManagedSecondaryPod(SensorSystemECM ecm)
        {
            return ecm != null && _managedSecondaryPods.Contains(ecm);
        }

        internal static void OnEcmUpdate(SensorSystemECM ecm)
        {
            if (!EwConfig.EnableMod || ecm == null || ecm._baseObject == null || ecm._baseObject.IsDestroyed)
                return;

            ObjectBase unit = ecm._baseObject;
            int uid = unit.UniqueID;
            if (!_statesByUnitId.TryGetValue(uid, out UnitPodAndSurgeState st))
            {
                st = new UnitPodAndSurgeState { UnitRef = unit };
                _statesByUnitId[uid] = st;
            }
            st.UnitRef = unit;

            double now = GameTime.missionElapsedTime;
            bool isPaused = GameTime.IsPaused();
            bool radiating = HasAnyRadiatingOffensiveOrUniversalPod(unit);

            // Keep Phase 5 live telemetry fresh even while paused
            st.BusClass = EwUnitStateManager.ClassifyAirframeBusClass(unit);
            if (st.PrimaryJammer?._ecm?._ep != null)
            {
                CachedEcmMeta pMeta = EwUnitStateManager.GetOrCreateEcmMeta(st.PrimaryJammer._ecm._ep);
                if (pMeta != null)
                {
                    st.PrimaryArchitecture = pMeta.Profile.Architecture;
                    st.PrimaryPowerSource = EwUnitStateManager.ResolveEffectivePowerSource(unit, in pMeta.Profile);
                }
            }
            else if (ecm._ecm?._ep != null &&
                     (ecm._ecm._ep._type == ECMParameters.ECMType.Offensive ||
                      ecm._ecm._ep._type == ECMParameters.ECMType.Universal))
            {
                CachedEcmMeta pMeta = EwUnitStateManager.GetOrCreateEcmMeta(ecm._ecm._ep);
                if (pMeta != null)
                {
                    st.PrimaryArchitecture = pMeta.Profile.Architecture;
                    st.PrimaryPowerSource = EwUnitStateManager.ResolveEffectivePowerSource(unit, in pMeta.Profile);
                }
            }

            float altFeet = 0f;
            float speedKts = 0f;
            if (unit is Aircraft ac)
            {
                altFeet = ac.getHeightInFeet();
                speedKts = ac._velocityInKnots;
                float clampedUpY = Mathf.Clamp(ac.transform.up.y, -1f, 1f);
                st.LiveBankRollDeg = Mathf.Acos(clampedUpY) * RadToDeg;
                if (EwConfig.Enable3DJammingVectors && st.PrimaryJammer != null && st.LiveBankRollDeg > 35f)
                {
                    Vector3 aimDir = GetJammerAimDir3D(st.PrimaryJammer, ac);
                    st.LiveBankMaskMult = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(
                        ac.transform.up.y, ac.transform.right.x, ac.transform.right.y, ac.transform.right.z,
                        aimDir.x, aimDir.y, aimDir.z,
                        st.PrimaryArchitecture);
                }
                else
                {
                    st.LiveBankMaskMult = 1.0f;
                }
            }
            else
            {
                st.LiveBankRollDeg = 0f;
                st.LiveBankMaskMult = 1.0f;
            }

            bool noseRadarOn = EwUnitStateManager.HasActiveNoseRadar(unit);
            st.LiveQuietJamming = st.BusClass == AirframeEwBusClass.TacticalFighterBus && !noseRadarOn;

            float altHeatMult = 1.0f;
            float altCoolMult = 1.0f;
            float busHeatMult = 1.0f;
            float busCoolMult = 1.0f;
            if (EwConfig.EnableAirbornePowerManagement && unit is Aircraft)
            {
                AirborneAnd3DEwMath.ComputeAltitudeCoolingModifiers(altFeet, out altHeatMult, out altCoolMult);
                AirborneAnd3DEwMath.ComputeBusThermalModifiers(st.BusClass, noseRadarOn, out busHeatMult, out busCoolMult);
                st.LiveAltCoolPct = (altCoolMult - 1.0f) * 100f;
                st.LiveRatPowerMult = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(st.PrimaryPowerSource, speedKts);
                AirbornePodStrategy podStrat = EwUnitStateManager.GetEffectivePodStrategy(unit);
                int activePods = Math.Max(1, st.CorridorPodCount + st.SecondaryPodCount);
                st.LiveFuelDragMult = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(
                    st.PrimaryPowerSource, radiating, podStrat, st.IsSurging && !st.IsOverheated, activePods);
            }
            else
            {
                st.LiveAltCoolPct = 0f;
                st.LiveRatPowerMult = 1.0f;
                st.LiveFuelDragMult = 1.0f;
            }

            if (!isPaused && Math.Abs(now - st.LastTickTime) >= 1e-5)
            {
                st.LastTickTime = now;

                if (st.LastThermalTime < 0.0 || now < st.LastThermalTime)
                    st.LastThermalTime = now;

                float dt = (float)(now - st.LastThermalTime);
                st.LastThermalTime = now;

                bool prevSurging = st.IsSurging;
                if (!EwConfig.EnableJammerSurge || !radiating)
                {
                    st.IsSurging = false;
                }

                bool prevOverheated = st.IsOverheated;
                EscortAndSurgeMath.StepThermalState(
                    ref st.Heat,
                    ref st.IsSurging,
                    ref st.IsOverheated,
                    radiating && EwConfig.EnableJammerSurge,
                    dt,
                    st.PrimaryArchitecture,
                    altHeatMult * busHeatMult,
                    altCoolMult * busCoolMult);

                if ((prevOverheated != st.IsOverheated || prevSurging != st.IsSurging) && unit.IsPlayerObject)
                {
                    EwUnitStateManager.NotifyMapOverlayChanged();
                }
            }

            double unscaledNow = UnityEngine.Time.unscaledTime;
            if (st.ForceSenseDirty || unscaledNow - st.LastUnscaledSenseTime >= 0.35 || unscaledNow < st.LastUnscaledSenseTime)
            {
                st.ForceSenseDirty = false;
                st.LastSenseTime = now;
                st.LastUnscaledSenseTime = unscaledNow;
                RefreshMultiPodAndThreatSensing(unit, st);
            }
        }

        internal static void MarkSenseDirtyAndRefreshFuel(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed)
                return;

            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                st.ForceSenseDirty = true;
                bool radiating = HasAnyRadiatingOffensiveOrUniversalPod(unit);
                if (EwConfig.EnableAirbornePowerManagement && unit is Aircraft)
                {
                    AirbornePodStrategy podStrat = EwUnitStateManager.GetEffectivePodStrategy(unit);
                    int activePods = Math.Max(1, st.CorridorPodCount + st.SecondaryPodCount);
                    st.LiveFuelDragMult = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(
                        st.PrimaryPowerSource, radiating, podStrat, st.IsSurging && !st.IsOverheated, activePods);
                }
                else
                {
                    st.LiveFuelDragMult = 1.0f;
                }
            }

            Patches.AircraftFuelDragPatch.RefreshAircraftFuelDisplayImmediate(unit);
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void OnJamTaskExecuted(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || unit == null || unit.IsDestroyed)
                return;

            if (!_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                st = new UnitPodAndSurgeState { UnitRef = unit };
                _statesByUnitId[unit.UniqueID] = st;
            }
            st.UnitRef = unit;
            st.ForceSenseDirty = true;
            st.LastUnscaledSenseTime = UnityEngine.Time.unscaledTime;
            RefreshMultiPodAndThreatSensing(unit, st);
            MarkSenseDirtyAndRefreshFuel(unit);
        }

        internal static void OnPodCeaseJam(SensorSystemECM pod)
        {
            if (pod == null)
                return;


            ObjectBase unit = pod._baseObject;
            if (unit == null)
                return;

            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                if (_managedSecondaryPods.Remove(pod) && st.SecondaryJammer == pod)
                {
                    st.SecondaryJammer = null;
                    st.SecondaryPodCount = 0;
                    st.ForceSenseDirty = true;
                    return;
                }
                if (st.PrimaryJammer == pod || !HasAnyRadiatingOffensiveOrUniversalPod(unit))
                {
                    ReleaseSecondaryPod(st);
                    st.PrimaryJammer = null;
                    st.IsSurging = false;
                    st.ScreenedFriendlyCount = 0;
                    st.Tier1ThreatMask = 0u;
                    st.Tier2ThreatMask = 0u;
                    st.FocusedBandMask = 0u;
                    MarkSenseDirtyAndRefreshFuel(unit);
                }
            }
        }

        internal static void OnUnitEmconEnabled(ObjectBase unit)
        {
            if (unit == null)
                return;

            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                st.IsSurging = false;
                ReleaseSecondaryPod(st);
                st.PrimaryJammer = null;
                st.ScreenedFriendlyCount = 0;
                st.Tier1ThreatMask = 0u;
                st.Tier2ThreatMask = 0u;
                st.FocusedBandMask = 0u;
            }
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                if (st.SecondaryJammer != null)
                    _managedSecondaryPods.Remove(st.SecondaryJammer);
                _statesByUnitId.Remove(unit.UniqueID);
            }

            var ecms = unit._obp?._ecmSystems;
            if (ecms != null)
            {
                for (int i = 0; i < ecms.Count; i++)
                {
                    if (ecms[i] != null)
                        _managedSecondaryPods.Remove(ecms[i]);
                }
            }
        }

        internal static float GetUnitSurgePowerMult(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableJammerSurge || unit == null)
                return 1.0f;
            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
                return EscortAndSurgeMath.GetThermalPowerMultiplier(st.IsSurging, st.IsOverheated, st.PrimaryArchitecture);
            return 1.0f;
        }

        internal static bool IsUnitActivelyOffensivelyJamming(ObjectBase unit)
        {
            return unit != null && HasAnyRadiatingOffensiveOrUniversalPod(unit);
        }

        internal static float GetUnitFuelDragMultiplier(Aircraft aircraft)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableAirbornePowerManagement || aircraft == null)
                return 1.0f;

            if (_statesByUnitId.TryGetValue(aircraft.UniqueID, out UnitPodAndSurgeState st))
                return st.LiveFuelDragMult > 1.0f ? st.LiveFuelDragMult : 1.0f;

            return 1.0f;
        }

        internal static float GetUnitCombinedPowerMult(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            in EcmEwProfile profile,
            Vector3 victimPos,
            bool includeBankAnd3D,
            out float clampedPeakPowerKw)
        {
            clampedPeakPowerKw = jammer?._ecm?._ep != null ? jammer._ecm._ep._peakPower : 0f;
            if (jammer?._ecm?._ep == null)
                return 1.0f;

            ECMParameters ep = jammer._ecm._ep;
            bool isAirborne = jamHost is Aircraft || jamHost is Helicopter;

            if (EwConfig.EnableWorkshopErpClamping)
            {
                clampedPeakPowerKw = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(
                    ep._peakPower, ep._gainFactor, isAirborne, profile.Architecture);
            }

            float mult = GetUnitSurgePowerMult(jamHost);

            if (EwConfig.EnableAirbornePowerManagement && isAirborne)
            {
                JammerPowerSource ps = EwUnitStateManager.ResolveEffectivePowerSource(jamHost, in profile);
                float speedKts = jamHost is Aircraft ac ? ac._velocityInKnots : 350f;
                mult *= AirborneAnd3DEwMath.ComputeRatPowerMultiplier(ps, speedKts);

                AirbornePodStrategy strat = EwUnitStateManager.GetEffectivePodStrategy(jamHost);
                mult *= AirborneAnd3DEwMath.ComputePodStrategyPowerMultiplier(strat);
            }

            if (EwConfig.EnableMultiBeamAndSalvoSaturation &&
                profile.Architecture == EcmArchitecture.MultiBeamAESA &&
                jamHost != null &&
                _statesByUnitId.TryGetValue(jamHost.UniqueID, out UnitPodAndSurgeState st) &&
                (st.PrimaryJammer == jammer || SameArray(st.PrimaryJammer, jammer)) &&
                st.ActiveVirtualBeamCount > 1)
            {
                mult *= AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(st.ActiveVirtualBeamCount);
            }

            if (includeBankAnd3D && EwConfig.Enable3DJammingVectors && jamHost != null)
            {
                Vector3 delta = victimPos - jammer.SensorPosition;
                float distSq = delta.sqrMagnitude;
                if (distSq > 1e-4f)
                {
                    mult *= AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(
                        delta.x, delta.y, delta.z, isAirborne, profile.Architecture);

                    if (isAirborne)
                    {
                        float invDist = 1.0f / Mathf.Sqrt(distSq);
                        Vector3 up = jamHost.transform.up;
                        Vector3 right = jamHost.transform.right;
                        float bankMask = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(
                            up.y, right.x, right.y, right.z,
                            delta.x * invDist, delta.y * invDist, delta.z * invDist,
                            profile.Architecture);
                        mult *= bankMask;
                    }
                }
            }

            return mult;
        }

        internal static float GetUnitEsmEmissionScale(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            in EcmEwProfile profile,
            out float clampedPeakPowerKw)
        {
            clampedPeakPowerKw = jammer?._ecm?._ep != null ? jammer._ecm._ep._peakPower : 0f;
            if (jammer?._ecm?._ep == null)
                return 1.0f;

            ECMParameters ep = jammer._ecm._ep;
            bool isAirborne = jamHost is Aircraft || jamHost is Helicopter;
            if (EwConfig.EnableWorkshopErpClamping)
            {
                clampedPeakPowerKw = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(
                    ep._peakPower, ep._gainFactor, isAirborne, profile.Architecture);
            }

            float mult = GetUnitSurgeEsmMult(jamHost);
            if (EwConfig.EnableAirbornePowerManagement && isAirborne)
            {
                JammerPowerSource ps = EwUnitStateManager.ResolveEffectivePowerSource(jamHost, in profile);
                float speedKts = jamHost is Aircraft ac ? ac._velocityInKnots : 350f;
                mult *= AirborneAnd3DEwMath.ComputeRatPowerMultiplier(ps, speedKts);
                mult *= AirborneAnd3DEwMath.ComputePodStrategyPowerMultiplier(EwUnitStateManager.GetEffectivePodStrategy(jamHost));
            }
            return mult;
        }

        internal static bool TryMatchAnyBeamForVictim(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            Vector3 victimPos,
            float halfFovDeg,
            out Vector3 matchedAimDir3D,
            out float matchedAngleDeg)
        {
            matchedAimDir3D = GetJammerAimDir3D(jammer, jamHost);
            matchedAngleDeg = 0f;
            if (jammer == null)
                return false;

            Vector3 toVictim = victimPos - jammer.SensorPosition;
            float sqrMag = toVictim.sqrMagnitude;
            if (sqrMag <= 1e-4f)
                return true;

            Vector3 dirToVictim = toVictim / Mathf.Sqrt(sqrMag);
            Vector3 dirToVictimH = new Vector3(toVictim.x, 0f, toVictim.z);
            float hMagSq = dirToVictimH.sqrMagnitude;
            Vector3 horizDir = hMagSq > 1e-4f ? dirToVictimH / Mathf.Sqrt(hMagSq) : dirToVictim;

            Vector3 primH = new Vector3(matchedAimDir3D.x, 0f, matchedAimDir3D.z);
            if (primH.sqrMagnitude > 1e-4f) primH.Normalize();
            else primH = matchedAimDir3D;

            float bestAngle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(primH, horizDir), -1f, 1f)) * RadToDeg;

            if (EwConfig.EnableMultiBeamAndSalvoSaturation &&
                jamHost != null &&
                _statesByUnitId.TryGetValue(jamHost.UniqueID, out UnitPodAndSurgeState st) &&
                st.PrimaryJammer == jammer &&
                st.ActiveVirtualBeamCount >= 2)
            {
                if (st.VirtualBeam2Target != null)
                {
                    Vector3 b2H = new Vector3(st.VirtualBeam2Dir3D.x, 0f, st.VirtualBeam2Dir3D.z);
                    if (b2H.sqrMagnitude > 1e-4f) b2H.Normalize();
                    float ang2 = Mathf.Acos(Mathf.Clamp(Vector3.Dot(b2H, horizDir), -1f, 1f)) * RadToDeg;
                    if (ang2 < bestAngle)
                    {
                        bestAngle = ang2;
                        matchedAimDir3D = st.VirtualBeam2Dir3D;
                    }
                }
                if (st.ActiveVirtualBeamCount >= 3 && st.VirtualBeam3Target != null)
                {
                    Vector3 b3H = new Vector3(st.VirtualBeam3Dir3D.x, 0f, st.VirtualBeam3Dir3D.z);
                    if (b3H.sqrMagnitude > 1e-4f) b3H.Normalize();
                    float ang3 = Mathf.Acos(Mathf.Clamp(Vector3.Dot(b3H, horizDir), -1f, 1f)) * RadToDeg;
                    if (ang3 < bestAngle)
                    {
                        bestAngle = ang3;
                        matchedAimDir3D = st.VirtualBeam3Dir3D;
                    }
                }
            }

            matchedAngleDeg = bestAngle;
            return bestAngle <= halfFovDeg;
        }

        internal static float GetBestBeamAngleDeg(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            Vector3 victimPos,
            bool use3DAngle)
        {
            if (jammer == null)
                return 0f;

            Vector3 toVictim = victimPos - jammer.SensorPosition;
            float sqrMag = toVictim.sqrMagnitude;
            if (sqrMag <= 1e-4f)
                return 0f;

            bool eval3D = use3DAngle && EwConfig.Enable3DJammingVectors;
            Vector3 dirToVictim3D = toVictim / Mathf.Sqrt(sqrMag);
            Vector3 horizDir = dirToVictim3D;
            if (!eval3D)
            {
                Vector3 h = new Vector3(toVictim.x, 0f, toVictim.z);
                float hMagSq = h.sqrMagnitude;
                if (hMagSq > 1e-4f)
                    horizDir = h / Mathf.Sqrt(hMagSq);
            }

            Vector3 prim3D = GetJammerAimDir3D(jammer, jamHost);
            Vector3 primCmp = prim3D;
            if (eval3D)
            {
                float pSq = prim3D.sqrMagnitude;
                if (pSq > 1e-4f) primCmp = prim3D / Mathf.Sqrt(pSq);
            }
            else
            {
                Vector3 primH = new Vector3(prim3D.x, 0f, prim3D.z);
                primCmp = primH.sqrMagnitude > 1e-4f ? primH.normalized : prim3D;
            }

            Vector3 victimCmp = eval3D ? dirToVictim3D : horizDir;
            float bestAngle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(primCmp, victimCmp), -1f, 1f)) * RadToDeg;

            if (EwConfig.EnableMultiBeamAndSalvoSaturation &&
                jamHost != null &&
                _statesByUnitId.TryGetValue(jamHost.UniqueID, out UnitPodAndSurgeState st) &&
                st.PrimaryJammer == jammer &&
                st.ActiveVirtualBeamCount >= 2)
            {
                if (st.VirtualBeam2Target != null)
                {
                    Vector3 b2Cmp = st.VirtualBeam2Dir3D;
                    if (!eval3D)
                    {
                        Vector3 b2H = new Vector3(b2Cmp.x, 0f, b2Cmp.z);
                        if (b2H.sqrMagnitude > 1e-4f) b2Cmp = b2H.normalized;
                    }
                    else if (b2Cmp.sqrMagnitude > 1e-4f)
                    {
                        b2Cmp.Normalize();
                    }
                    float ang2 = Mathf.Acos(Mathf.Clamp(Vector3.Dot(b2Cmp, victimCmp), -1f, 1f)) * RadToDeg;
                    if (ang2 < bestAngle)
                        bestAngle = ang2;
                }
                if (st.ActiveVirtualBeamCount >= 3 && st.VirtualBeam3Target != null)
                {
                    Vector3 b3Cmp = st.VirtualBeam3Dir3D;
                    if (!eval3D)
                    {
                        Vector3 b3H = new Vector3(b3Cmp.x, 0f, b3Cmp.z);
                        if (b3H.sqrMagnitude > 1e-4f) b3Cmp = b3H.normalized;
                    }
                    else if (b3Cmp.sqrMagnitude > 1e-4f)
                    {
                        b3Cmp.Normalize();
                    }
                    float ang3 = Mathf.Acos(Mathf.Clamp(Vector3.Dot(b3Cmp, victimCmp), -1f, 1f)) * RadToDeg;
                    if (ang3 < bestAngle)
                        bestAngle = ang3;
                }
            }

            return bestAngle;
        }

        internal static float GetUnitSurgeEsmMult(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableJammerSurge || unit == null)
                return 1.0f;
            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
                return EscortAndSurgeMath.GetThermalEsmMultiplier(st.IsSurging, st.IsOverheated);
            return 1.0f;
        }

        internal static float GetUnitSurgeDeceptionMult(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableJammerSurge || unit == null)
                return 1.0f;
            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
                return EscortAndSurgeMath.GetThermalDeceptionMultiplier(st.IsSurging, st.IsOverheated);
            return 1.0f;
        }

        internal static void GetThermalState(ObjectBase unit, out float heat, out bool isSurging, out bool isOverheated)
        {
            heat = 0f;
            isSurging = false;
            isOverheated = false;
            if (unit == null)
                return;
            if (_statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st))
            {
                heat = st.Heat;
                isSurging = st.IsSurging;
                isOverheated = st.IsOverheated;
            }
        }

        internal static bool TogglePlayerSurge(ObjectBase unit)
        {
            GetThermalState(unit, out _, out bool active, out _);
            return SetUnitSurge(unit, !active);
        }

        // Returns the resulting state. Automation never starts a transmission.
        internal static bool SetUnitSurge(ObjectBase unit, bool active)
        {
            if (unit == null || unit.IsDestroyed) return false;
            _statesByUnitId.TryGetValue(unit.UniqueID, out var st);
            if (active && (!EwConfig.EnableJammerSurge || st?.IsOverheated == true ||
                !HasAnyRadiatingOffensiveOrUniversalPod(unit))) active = false;
            if ((st?.IsSurging ?? false) == active) return active;
            if (st == null)
                _statesByUnitId[unit.UniqueID] = st = new UnitPodAndSurgeState { UnitRef = unit };
            st.IsSurging = active;
            MarkSenseDirtyAndRefreshFuel(unit);
            return active;
        }

        internal static int GetActiveVirtualBeamCount(ObjectBase unit)
        {
            if (unit == null)
                return 0;
            return _statesByUnitId.TryGetValue(unit.UniqueID, out UnitPodAndSurgeState st)
                ? st.ActiveVirtualBeamCount
                : 0;
        }

        internal static bool GetPodAndEscortSummary(ObjectBase unit, out UnitPodAndSurgeState state)
        {
            state = null;
            return unit != null && _statesByUnitId.TryGetValue(unit.UniqueID, out state);
        }

        internal static void CopyActiveStatesForOverlay(List<UnitPodAndSurgeState> into, int maxCount)
        {
            into.Clear();
            foreach (var kv in _statesByUnitId)
            {
                UnitPodAndSurgeState st = kv.Value;
                if (st.UnitRef == null || st.UnitRef.IsDestroyed)
                    continue;
                if (st.PrimaryJammer == null && !st.IsSurging && !st.IsOverheated && st.Heat < 0.01f)
                    continue;
                into.Add(st);
                if (into.Count >= maxCount)
                    break;
            }
        }

        internal static bool TryGetEscortBubbleInfo(SensorSystemECM jammer, out float coverRangeNm)
        {
            coverRangeNm = 0f;
            if (!EwConfig.EnableMod || !EwConfig.EnableEscortCoverBubbles || jammer == null || jammer._ecm?._ep == null)
                return false;

            if (EwUnitStateManager.GetEffectiveEaMode(jammer._baseObject) == AirborneEaMode.C2Attack)
                return false;

            if (!EwUnitStateManager.IsSensorEffectivelyOn(jammer) ||
                (!jammer.Jams.Value && jammer._associatedTarget == null && !jammer._geoPositionTargeted))
                return false;

            ECMParameters ep = jammer._ecm._ep;
            bool isOffOrUni = ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal;
            if (!isOffOrUni)
                return false;

            CachedEcmMeta meta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
            EcmEwProfile profile = meta != null ? meta.Profile : EcmEwProfile.FromArchitecture(EcmArchitecture.Barrage, 1, 6.0f);
            float iniCoverNm = ep._coverRange / EscortAndSurgeMath.UnityPerNmi;
            coverRangeNm = EcmEwProfile.ResolveEffectiveCoverRangeNm(iniCoverNm, in profile, isOffensiveOrUniversal: true);
            return coverRangeNm > 0.1f;
        }

        internal static bool IsDomainCompatibleForEscort(ObjectBase jamHost, ObjectBase target)
        {
            if (jamHost == null || target == null)
                return false;

            bool hostAir = jamHost._type == ObjectBase.ObjectType.Aircraft || jamHost._type == ObjectBase.ObjectType.Helicopter;
            bool targetAir = target._type == ObjectBase.ObjectType.Aircraft || target._type == ObjectBase.ObjectType.Helicopter;
            if (hostAir)
                return targetAir;

            if (jamHost._type == ObjectBase.ObjectType.Vessel)
                return target._type == ObjectBase.ObjectType.Vessel;

            return false;
        }

        internal static bool IsJammerFocusedOnBand(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            Globals.Frequency freq)
        {
            if (jammer == null || jammer._ecm?._ep == null)
                return true;

            ECMParameters ep = jammer._ecm._ep;
            bool c2Only = EwUnitStateManager.GetEffectiveEaMode(jamHost) == AirborneEaMode.C2Attack;
            if (c2Only && !EwUnitStateManager.IsPrimaryC2Frequency(freq))
                return false;

            int totalBands = 0;
            if (ep._frequencies != null)
            {
                if (c2Only)
                {
                    for (int i = 0; i < ep._frequencies.Count; i++)
                    {
                        if (EwUnitStateManager.IsPrimaryC2Frequency(ep._frequencies[i]))
                            totalBands++;
                    }
                }
                else
                {
                    totalBands = ep._frequencies.Count;
                }
            }
            if (totalBands <= 1)
                return true;

            if (EwUnitStateManager.GetEffectiveJammerMode(jamHost) == JammerEnergyMode.Wide)
                return true;

            JammerFocusBand focusBand = EwUnitStateManager.GetEffectiveJammerFocusBand(jamHost);
            if ((focusBand == JammerFocusBand.Auto || c2Only) &&
                jamHost != null &&
                _statesByUnitId.TryGetValue(jamHost.UniqueID, out UnitPodAndSurgeState st) &&
                st.FocusedBandMask != 0u)
            {
                return (st.FocusedBandMask & EwBands.Mask(freq)) != 0u;
            }

            return EwUnitStateManager.DoesFrequencyMatchFocusBand(freq, focusBand);
        }

        internal static float GetBandPowerFactorForJammer(
            SensorSystemECM jammer,
            ObjectBase jamHost,
            Globals.Frequency freq,
            in EcmEwProfile profile)
        {
            if (jammer == null || jammer._ecm?._ep == null)
                return 1.0f;

            ECMParameters ep = jammer._ecm._ep;
            bool c2Only = EwUnitStateManager.GetEffectiveEaMode(jamHost) == AirborneEaMode.C2Attack;
            if (c2Only && !EwUnitStateManager.IsPrimaryC2Frequency(freq))
                return 0f;

            int totalBands = 0;
            if (ep._frequencies != null)
            {
                if (c2Only)
                {
                    for (int i = 0; i < ep._frequencies.Count; i++)
                    {
                        if (EwUnitStateManager.IsPrimaryC2Frequency(ep._frequencies[i]))
                            totalBands++;
                    }
                }
                else
                {
                    totalBands = ep._frequencies.Count;
                }
            }
            if (totalBands < 1) totalBands = 1;

            JammerEnergyMode mode = EwUnitStateManager.GetEffectiveJammerMode(jamHost);
            JammerFocusBand focusBand = EwUnitStateManager.GetEffectiveJammerFocusBand(jamHost);

            if (!EwConfig.EnableSmartMultiPodFocusing || jamHost == null || !_statesByUnitId.TryGetValue(jamHost.UniqueID, out UnitPodAndSurgeState st))
            {
                bool legacyFocus = totalBands <= 1 || (c2Only
                    ? EwUnitStateManager.IsPrimaryC2Frequency(freq) : EwUnitStateManager.DoesFrequencyMatchFocusBand(freq, focusBand));
                return EwPhysicsMath.ComputeBandPowerFactor(totalBands, in profile, mode, legacyFocus);
            }

            bool isSecondary = _managedSecondaryPods.Contains(jammer) || SameArray(st.SecondaryJammer, jammer);
            int corridorPods = isSecondary ? 1 : Math.Max(1, st.CorridorPodCount);
            int combinedSim = isSecondary ? profile.SimultaneousBands : Math.Max(profile.SimultaneousBands, st.CombinedSimultaneousBands);
            uint freqBit = EwBands.Mask(freq);

            bool isFocused;
            int activeThreatCount = EscortAndSurgeMath.CountBits(st.FocusedBandMask);
            if (totalBands <= 1)
            {
                isFocused = true;
            }
            else if (focusBand == JammerFocusBand.Auto || c2Only)
            {
                isFocused = st.FocusedBandMask == 0u || (st.FocusedBandMask & freqBit) != 0u;
            }
            else
            {
                isFocused = EwUnitStateManager.DoesFrequencyMatchFocusBand(freq, focusBand);
            }

            return EscortAndSurgeMath.ComputeSmartBandPowerFactor(
                totalBands,
                combinedSim,
                corridorPods,
                in profile,
                mode,
                isFocused,
                activeThreatCount);
        }

        private static bool SameArray(SensorSystemECM a, SensorSystemECM b)
        {
            if (a?._ecm?._ep == null || b?._ecm?._ep == null) return false;
            var p = EwUnitStateManager.GetOrCreateEcmMeta(a._ecm._ep).Profile;
            return p.HasArrayGroup && string.Equals(p.ArrayGroup,
                EwUnitStateManager.GetOrCreateEcmMeta(b._ecm._ep).Profile.ArrayGroup, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsCanonicalArrayGroupJammer(SensorSystemECM jammer, ObjectBase jamHost)
        {
            if (jammer?._ecm?._ep == null || jamHost == null) return false;
            if (!EwUnitStateManager.GetOrCreateEcmMeta(jammer._ecm._ep).Profile.HasArrayGroup) return true;
            var slots = jamHost._obp?._ecmSystems;
            if (slots == null) return false;
            SensorSystemECM first = null, standby = null;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot == null || slot.IsDestroyed || slot.Inoperable.Value || !SameArray(jammer, slot)) continue;
                if (standby == null) standby = slot;
                if (!EwUnitStateManager.IsJammerRadiatingNoise(slot) || EwReceiverModel.InPause(slot)) continue;
                // A tasked slot owns the beam even if an earlier face is self-screening.
                if (slot.Jams.Value) return slot == jammer;
                if (first == null) first = slot;
            }
            return (first ?? standby) == jammer;
        }

        internal static bool TryResolveEffectiveArrayFace(SensorSystemECM radiatingJammer, ObjectBase jamHost,
            Vector3 victimPos, out SensorSystemECM activeFace, out ECMParameters faceEp,
            out EcmEwProfile faceProfile, out bool isDuplicateArraySlot, bool enforceRange = true)
        {
            activeFace = radiatingJammer;
            faceEp = radiatingJammer?._ecm?._ep;
            faceProfile = default;
            isDuplicateArraySlot = false;
            if (faceEp == null || jamHost == null || radiatingJammer.IsDestroyed || radiatingJammer.Inoperable.Value) return false;
            faceProfile = EwUnitStateManager.GetOrCreateEcmMeta(faceEp).Profile;
            if (faceProfile.HasArrayGroup || faceProfile.HasBodySector)
            {
                if (!IsCanonicalArrayGroupJammer(radiatingJammer, jamHost))
                {
                    isDuplicateArraySlot = true;
                    return false;
                }
                Vector3 f = jamHost.transform.forward;
                Vector3 d = victimPos - jamHost.transform.position;
                float az = C2AttackMath.ComputeRelativeAzimuthDeg(f.x, f.z, d.x, d.z);
                if (faceProfile.HasArrayGroup)
                {
                    var slots = jamHost._obp._ecmSystems;
                    activeFace = null;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        var candidate = slots[i];
                        if (candidate == null || candidate.IsDestroyed || candidate.Inoperable.Value ||
                            !SameArray(radiatingJammer, candidate)) continue;
                        var ep = candidate._ecm._ep;
                        var profile = EwUnitStateManager.GetOrCreateEcmMeta(ep).Profile;
                        if (profile.HasBodySector && !C2AttackMath.IsAngleInSector(az, profile.SectorMinDeg, profile.SectorMaxDeg))
                            continue;
                        activeFace = candidate;
                        faceEp = ep;
                        faceProfile = profile;
                        break;
                    }
                    if (activeFace == null) return false;
                }
                else if (!C2AttackMath.IsAngleInSector(az, faceProfile.SectorMinDeg, faceProfile.SectorMaxDeg)) return false;
            }
            return !enforceRange || faceEp._maxRange <= 0f ||
                (victimPos - activeFace.SensorPosition).sqrMagnitude <= faceEp._maxRange * faceEp._maxRange;
        }

        private static bool IsPodActivelyTasked(SensorSystemECM e)
        {
            return e != null &&
                EwUnitStateManager.IsSensorEffectivelyOn(e) &&
                (e.Jams.Value || e._associatedTarget != null || e._geoPositionTargeted);
        }

        internal static bool HasRadiatingCrewJammer(ObjectBase unit) =>
            HasAnyRadiatingOffensiveOrUniversalPod(unit, requireNoise: true);

        private static bool HasAnyRadiatingOffensiveOrUniversalPod(ObjectBase unit, bool requireNoise = false)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e._ecm?._ep == null)
                    continue;
                ECMParameters.ECMType t = e._ecm._ep._type;
                if ((t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal) &&
                    IsPodActivelyTasked(e) && (!requireNoise || EwUnitStateManager.IsJammerRadiatingNoise(e)))
                {
                    return true;
                }
            }
            return false;
        }

        private static void RefreshMultiPodAndThreatSensing(ObjectBase unit, UnitPodAndSurgeState st)
        {
            var ecms = unit._obp?._ecmSystems;
            if (ecms == null || ecms.Count == 0)
                return;

            int totalOff = 0;
            SensorSystemECM primary = null;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null)
                    continue;
                ECMParameters.ECMType t = e._ecm._ep._type;
                if (t != ECMParameters.ECMType.Offensive && t != ECMParameters.ECMType.Universal)
                    continue;

                bool counted = false;
                if (EwUnitStateManager.GetOrCreateEcmMeta(e._ecm._ep).Profile.HasArrayGroup)
                    for (int j = 0; j < i; j++)
                    {
                        var previous = ecms[j];
                        if (previous == null || previous.IsDestroyed || previous.Inoperable.Value ||
                            previous._ecm?._ep?._type == ECMParameters.ECMType.Defensive || !SameArray(e, previous)) continue;
                        counted = true;
                        break;
                    }
                if (!counted) totalOff++;
                if (!IsCanonicalArrayGroupJammer(e, unit)) continue;
                if (primary == null && !_managedSecondaryPods.Contains(e) && IsPodActivelyTasked(e))
                {
                    primary = e;
                }
            }

            st.TotalOffensivePods = totalOff;
            st.PrimaryJammer = primary;
            if (st.SecondaryJammer != null &&
                (st.SecondaryJammer.IsDestroyed || st.SecondaryJammer.Inoperable.Value ||
                 !ecms.Contains(st.SecondaryJammer) || SameArray(primary, st.SecondaryJammer)))
                ReleaseSecondaryPod(st, primaryStillActive: true);

            if (primary == null)
            {
                ReleaseSecondaryPod(st);
                st.CorridorPodCount = 0;
                st.SecondaryPodCount = 0;
                st.CombinedSimultaneousBands = 1;
                st.EffectiveCoverRangeNm = 0f;
                st.ScreenedFriendlyCount = 0;
                st.Tier1ThreatMask = 0u;
                st.Tier2ThreatMask = 0u;
                st.FocusedBandMask = 0u;
                st.NearestHostileSamNm = 999f;
                st.ActiveVirtualBeamCount = 0;
                st.UncoveredThreatBearingCount = 0;
                st.VirtualBeam2Target = null;
                st.VirtualBeam3Target = null;
                st.VirtualBeam2Label = string.Empty;
                st.VirtualBeam3Label = string.Empty;
                return;
            }

            ECMParameters primEp = primary._ecm._ep;
            CachedEcmMeta primMeta = EwUnitStateManager.GetOrCreateEcmMeta(primEp);
            EcmEwProfile primProfile = primMeta != null
                ? primMeta.Profile
                : EcmEwProfile.FromArchitecture(EcmArchitecture.Barrage, 1, 6.0f);
            st.PrimaryArchitecture = primProfile.Architecture;
            st.PrimaryPowerSource = EwUnitStateManager.ResolveEffectivePowerSource(unit, in primProfile);
            AirbornePodStrategy podStrat = EwUnitStateManager.GetEffectivePodStrategy(unit);

            TryGetEscortBubbleInfo(primary, out float coverNm);
            st.EffectiveCoverRangeNm = coverNm;
            float coverUnitySq = (coverNm * EscortAndSurgeMath.UnityPerNmi) * (coverNm * EscortAndSurgeMath.UnityPerNmi);

            Vector3 jamPos = primary.SensorPosition;
            float halfFov;
            var eaMode = EwUnitStateManager.GetEffectiveEaMode(unit);
            var contacts = unit._taskforce?.PlottingTable?.LocalVehicles;
            Vector3 aimDirH = GetJammerAimDirHorizontal(primary, unit);

            for (int c = 0; c < _threatClusters.Length; c++)
                _threatClusters[c].Active = false;
            int clusterCount = 0;

            int screenedCount = 0;
            uint t1Mask = 0u;
            uint t2Mask = 0u;
            float nearestSamNm = 999f;
            ObjectBase bestSecondaryTarget = null;
            GeoPosition secondaryPosition = default;
            float bestSecondaryScore = -1f;

            List<ObjectBase> allObjs = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (allObjs != null)
            {
                for (int i = 0; i < allObjs.Count; i++)
                {
                    ObjectBase obj = allObjs[i];
                    if (obj == null || obj == unit || obj.IsDestroyed)
                        continue;

                    if (obj._taskforce == unit._taskforce)
                    {
                        if (coverNm > 0.1f && IsDomainCompatibleForEscort(unit, obj))
                        {
                            float dSq = (obj.transform.position - jamPos).sqrMagnitude;
                            if (dSq <= coverUnitySq)
                                screenedCount++;
                        }
                        continue;
                    }

                    if (obj is Missile missile)
                    {
                        ObjectBase tgt = missile.CurrentIntendedTargetObject;
                        if (tgt != null && tgt._taskforce == unit._taskforce)
                        {
                            bool protectsTgt = tgt == unit ||
                                (coverNm > 0.1f && IsDomainCompatibleForEscort(unit, tgt) &&
                                 (tgt.transform.position - jamPos).sqrMagnitude <= coverUnitySq);
                            if (protectsTgt &&
                                EwTerminalState.IsStrictRfMissile(missile) &&
                                !EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                            {
                                Globals.Frequency mFreq = ResolveMissileThreatFrequency(missile);
                                if (mFreq != Globals.Frequency.Undefined)
                                    t1Mask |= EwBands.Mask(mFreq);
                            }
                        }
                        continue;
                    }

                    if (obj._obp == null || obj.isSubmerged() ||
                        obj._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                        obj._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine))
                    {
                        continue;
                    }

                    // Automatic pod assignment must use the same picture as the operator.
                    if (contacts == null || !contacts.TryGetValue(obj, out var track) || track == null ||
                        !track.HasLiveTrack || track.CurrentRelationship() != RelationsState.Hostile ||
                        !track.PositionEstimate.HasValue || (obj is Aircraft ac && !ac._isInFlight) ||
                        (obj is Helicopter helo && !helo._isInFlight)) continue;
                    GeoPosition position = track.PositionEstimate.Value.Item1;
                    Vector3 observed = Utils.longLatToLocalV3(position, Globals._currentCenterTile);
                    if (track.Altitude.HasValue) observed.y = track.Altitude.Value.Value.Estimate;
                    Vector3 delta = observed - jamPos;
                    float distSq = delta.sqrMagnitude;
                    bool identified = track.Identified?.Value == true;
                    int aaw = identified ? obj._obp._aawCapability : 0;

                    if (!TryResolveEffectiveArrayFace(primary, unit, observed, out _, out var selectedEp, out _, out _))
                        continue;

                    float distUnity = Mathf.Sqrt(distSq);
                    float horizon = RadarCalculator.getRadarHorizon(
                        jamPos.y, observed.y, visual: false, Utils.TerrainAltForHorizon(unit, obj));
                    if (distUnity > horizon)
                        continue;

                    float distNm = distUnity / EscortAndSurgeMath.UnityPerNmi;
                    bool hasActiveTgt = eaMode != AirborneEaMode.C2Attack &&
                        HasActiveRadarsAndCollectBands(obj._obp._targetingRadarSystems, ref t1Mask, out _);
                    bool hasActiveSrc = eaMode != AirborneEaMode.C2Attack &&
                        HasActiveRadarsAndCollectBands(obj._obp._searchRadarSystems, ref t2Mask, out _);

                    if ((hasActiveTgt || aaw > 0) && distNm < nearestSamNm)
                        nearestSamNm = distNm;

                    halfFov = (selectedEp._jamConeFov > 1f ? selectedEp._jamConeFov : 30f) * .5f;
                    float yawDeg = Mathf.Abs(Utils.calculateYawToTarget(aimDirH, jamPos, observed));
                    bool inPrimaryCone = yawDeg <= halfFov;

                    if (inPrimaryCone)
                    {
                        // Already collected bands above; keep both masks.
                    }
                    else if (podStrat != AirbornePodStrategy.FullCorridor)
                    {
                        float score = (hasActiveTgt ? 100f : (hasActiveSrc ? 40f : 10f))
                            + aaw * 5f
                            - distNm * 0.25f;
                        if (eaMode != AirborneEaMode.RadarEa)
                        {
                            float c2Score = (identified && obj._obp._flightDeck != null ? 120f :
                                identified && ReactionTime.IsDatalinkSource(obj) ? 100f : identified && obj.IsFormationLeader ? 75f :
                                aaw > 0 ? 55f : 25f) - distNm * .25f;
                            score = eaMode == AirborneEaMode.Hybrid ? .5f * (score + c2Score) : c2Score;
                        }

                        if (EwConfig.EnableSmartMultiPodFocusing && totalOff >= 2 && score > bestSecondaryScore)
                        {
                            bestSecondaryScore = score;
                            bestSecondaryTarget = obj;
                            secondaryPosition = position;
                        }

                        if (EwConfig.EnableMultiBeamAndSalvoSaturation &&
                            primProfile.Architecture == EcmArchitecture.MultiBeamAESA)
                        {
                            Vector3 d3 = (observed - jamPos);
                            float dLen = d3.magnitude;
                            if (dLen > 1e-4f)
                            {
                                d3 /= dLen;
                                float hdg = Mathf.Atan2(d3.x, d3.z) * RadToDeg;
                                if (hdg < 0f) hdg += 360f;

                                bool merged = false;
                                for (int c = 0; c < clusterCount; c++)
                                {
                                    if (Mathf.Abs(Mathf.DeltaAngle(hdg, _threatClusters[c].HeadingDeg)) <= halfFov)
                                    {
                                        if (score > _threatClusters[c].BestScore)
                                        {
                                            _threatClusters[c].BestScore = score;
                                            _threatClusters[c].Representative = obj;
                                            _threatClusters[c].Dir3D = d3;
                                            _threatClusters[c].HeadingDeg = hdg;
                                        }
                                        merged = true;
                                        break;
                                    }
                                }
                                if (!merged && clusterCount < _threatClusters.Length)
                                {
                                    _threatClusters[clusterCount++] = new ThreatCluster
                                    {
                                        Representative = obj,
                                        Dir3D = d3,
                                        HeadingDeg = hdg,
                                        BestScore = score,
                                        Active = true
                                    };
                                }
                            }
                        }
                    }
                }
            }

            st.ScreenedFriendlyCount = screenedCount;
            st.NearestHostileSamNm = nearestSamNm;

            bool dcmSuppressSplit = Compat.DcmEwBridge.ShouldSuppressOffAxisSecondarySplit(unit, count: true);
            if (!dcmSuppressSplit && podStrat != AirbornePodStrategy.FullCorridor &&
                EwConfig.EnableSmartMultiPodFocusing && totalOff >= 2 && bestSecondaryTarget != null)
            {
                SensorSystemECM prevSec = st.SecondaryJammer;
                SensorSystemECM secPod = AcquireOrReuseSecondaryPod(unit, st, primary);
                if (secPod != null)
                {
                    if (!secPod.IsOn.Value)
                        secPod.Enable(allowMessage: false);
                    secPod.IsOn.Value = true;
                    secPod._associatedTarget?._ECMSystemsTryingToJamMe?.Remove(secPod);
                    secPod._associatedTarget = null;
                    secPod._geoPositionTargeted = true;
                    secPod._associatedTargetPosition = secondaryPosition;
                    secPod.Jams.Value = true;
                    float secHeading = unit._geoPosition.HeadingRangeMeters(secondaryPosition).heading;
                    secPod.HeadingOfJam.Value = secHeading;

                    st.SecondaryPodCount = 1;
                    st.CorridorPodCount = Math.Max(1, totalOff - 1);
                    if (prevSec != secPod)
                    {
                        st.LastSecondaryAcquireTime = GameTime.missionElapsedTime;
                        string primName = primary._associatedTarget != null
                            ? primary._associatedTarget.DisplayNameShort
                            : "GeoBearing";
                        EwPlugin.Log?.LogInfo(
                            $"[DynamicEW][MultiPod] {unit.DisplayNameShort}: split pod {totalOff} -> '{bestSecondaryTarget.DisplayNameShort}' (hdg={secHeading:0}°), primary -> '{primName}' ({st.CorridorPodCount} pods).");
                        if (unit.IsPlayerObject)
                            EwUnitStateManager.NotifyMapOverlayChanged();
                    }
                }
                else
                {
                    st.SecondaryPodCount = 0;
                    st.CorridorPodCount = totalOff;
                }
            }
            else
            {
                bool hadSec = st.SecondaryJammer != null;
                if (!dcmSuppressSplit && hadSec && EwConfig.EnableSmartMultiPodFocusing && totalOff >= 2 &&
                    podStrat != AirbornePodStrategy.FullCorridor &&
                    EwCoordinationRules.HoldSecondary(GameTime.missionElapsedTime, st.LastSecondaryAcquireTime))
                {
                    st.SecondaryPodCount = 1;
                    st.CorridorPodCount = Math.Max(1, totalOff - 1);
                }
                else
                {
                    ReleaseSecondaryPod(st, primaryStillActive: true);
                    st.SecondaryPodCount = 0;
                    st.CorridorPodCount = totalOff;
                    if (hadSec)
                    {
                        EwPlugin.Log?.LogInfo(
                            $"[DynamicEW][MultiPod] {unit.DisplayNameShort}: released secondary pod back to primary corridor ({totalOff} pods).");
                        if (unit.IsPlayerObject)
                            EwUnitStateManager.NotifyMapOverlayChanged();
                    }
                }
            }

            st.Tier1ThreatMask = t1Mask;
            st.Tier2ThreatMask = t2Mask;
            st.CombinedSimultaneousBands = Math.Max(1, st.CorridorPodCount) * primProfile.SimultaneousBands;
            if (eaMode == AirborneEaMode.C2Attack)
            {
                t1Mask = t2Mask = 0;
                var bands = primEp._frequencies;
                for (int i = 0; bands != null && i < bands.Count; i++)
                {
                    if (EwUnitStateManager.IsPrimaryC2Frequency(bands[i])) t1Mask |= EwBands.Mask(bands[i]);
                }
            }
            st.FocusedBandMask = EscortAndSurgeMath.SelectPriorityBandsBitmask(
                t1Mask,
                t2Mask,
                st.CombinedSimultaneousBands);

            // Phase 5 Single-Pod MultiBeamAESA virtual beam splitting (up to 3 independent beams)
            st.VirtualBeam2Target = null;
            st.VirtualBeam3Target = null;
            st.VirtualBeam2Label = string.Empty;
            st.VirtualBeam3Label = string.Empty;
            if (EwConfig.EnableMultiBeamAndSalvoSaturation &&
                primProfile.Architecture == EcmArchitecture.MultiBeamAESA &&
                podStrat != AirbornePodStrategy.FullCorridor &&
                clusterCount > 0)
            {
                int b2Idx = -1;
                int b3Idx = -1;
                float b2Score = -1e6f;
                float b3Score = -1e6f;
                for (int c = 0; c < clusterCount; c++)
                {
                    if (!_threatClusters[c].Active) continue;
                    float sc = _threatClusters[c].BestScore;
                    if (sc > b2Score)
                    {
                        b3Score = b2Score;
                        b3Idx = b2Idx;
                        b2Score = sc;
                        b2Idx = c;
                    }
                    else if (sc > b3Score)
                    {
                        b3Score = sc;
                        b3Idx = c;
                    }
                }

                int beams = 1;
                if (b2Idx >= 0)
                {
                    beams++;
                    st.VirtualBeam2Target = _threatClusters[b2Idx].Representative;
                    st.VirtualBeam2Dir3D = _threatClusters[b2Idx].Dir3D;
                    st.VirtualBeam2HeadingDeg = _threatClusters[b2Idx].HeadingDeg;
                    st.VirtualBeam2Label = EwShotCallerManager.ContactLabel(unit, st.VirtualBeam2Target);
                }
                if (b3Idx >= 0)
                {
                    beams++;
                    st.VirtualBeam3Target = _threatClusters[b3Idx].Representative;
                    st.VirtualBeam3Dir3D = _threatClusters[b3Idx].Dir3D;
                    st.VirtualBeam3HeadingDeg = _threatClusters[b3Idx].HeadingDeg;
                    st.VirtualBeam3Label = EwShotCallerManager.ContactLabel(unit, st.VirtualBeam3Target);
                }

                st.ActiveVirtualBeamCount = beams;
                st.UncoveredThreatBearingCount = clusterCount > 2 ? (clusterCount - 2) : 0;
            }
            else
            {
                st.ActiveVirtualBeamCount = primProfile.Architecture == EcmArchitecture.MultiBeamAESA ? 1 : 0;
                st.UncoveredThreatBearingCount = 0;
            }

            // Symmetrical AI Jammer Surge decision
            if (!unit.IsPlayerObject && !(EwConfig.EnableAutoEwCrew && EwConfig.EnableAiAutoEwCrew) &&
                EwConfig.EnableJammerSurge && st.PrimaryJammer != null)
            {
                bool urgentThreat = t1Mask != 0u || (screenedCount > 0 && nearestSamNm <= 35f);
                if (!st.IsSurging && !st.IsOverheated && st.Heat <= 0.25f && urgentThreat)
                {
                    st.IsSurging = true;
                }
                else if (st.IsSurging && !urgentThreat && screenedCount == 0)
                {
                    st.IsSurging = false;
                }
            }
        }

        private static SensorSystemECM AcquireOrReuseSecondaryPod(ObjectBase unit, UnitPodAndSurgeState st, SensorSystemECM primary)
        {
            if (st.SecondaryJammer != null &&
                !st.SecondaryJammer.IsDestroyed &&
                !st.SecondaryJammer.Inoperable.Value &&
                st.SecondaryJammer != primary && !SameArray(st.SecondaryJammer, primary))
            {
                _managedSecondaryPods.Add(st.SecondaryJammer);
                return st.SecondaryJammer;
            }

            var ecms = unit._obp._ecmSystems;
            for (int i = ecms.Count - 1; i >= 0; i--)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e == primary || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null || SameArray(e, primary))
                    continue;
                ECMParameters.ECMType t = e._ecm._ep._type;
                if (t != ECMParameters.ECMType.Offensive && t != ECMParameters.ECMType.Universal)
                    continue;

                // Vanilla JamTask assigns ALL pods to the primary target at once, so borrow a spare pod cleanly.
                if (e._associatedTarget != null)
                {
                    e._associatedTarget._ECMSystemsTryingToJamMe.Remove(e);
                    e._associatedTarget = null;
                }

                st.SecondaryJammer = e;
                _managedSecondaryPods.Add(e);
                return e;
            }

            return null;
        }

        private static void ReleaseSecondaryPod(UnitPodAndSurgeState st, bool primaryStillActive = false)
        {
            if (st?.SecondaryJammer == null)
                return;

            SensorSystemECM sec = st.SecondaryJammer;
            st.SecondaryJammer = null;
            _managedSecondaryPods.Remove(sec);
            if (!sec.IsDestroyed && !sec.Inoperable.Value && sec._ecm != null && st.UnitRef?._obp?._ecmSystems?.Contains(sec) == true)
            {
                if (primaryStillActive && st.PrimaryJammer != null && st.UnitRef != null && !st.UnitRef.Emcon.Value)
                {
                    sec._associatedTarget = st.PrimaryJammer._associatedTarget;
                    sec._geoPositionTargeted = st.PrimaryJammer._geoPositionTargeted;
                    sec._associatedTargetPosition = st.PrimaryJammer._associatedTargetPosition;
                    if (sec._associatedTarget != null && !sec._associatedTarget._ECMSystemsTryingToJamMe.Contains(sec))
                        sec._associatedTarget._ECMSystemsTryingToJamMe.Add(sec);
                }
                else
                {
                    sec._ecm.ceaseOffensiveJam();
                    if (st.UnitRef != null && st.UnitRef.Emcon.Value)
                    {
                        if (TerminalEwMath.ShouldDisableEcmInEmcon(CarrierLaunchStandby.IsOffensiveCapable(sec)))
                            sec.Disable();
                        else
                            CarrierLaunchStandby.Mark(sec);
                    }
                }
            }
        }

        internal static Vector3 GetJammerAimDir3D(SensorSystemECM ecm, ObjectBase owner)
        {
            if (ecm._geoPositionTargeted)
            {
                Vector3 dir = GeoPosition.getDirection(ecm._associatedTargetPosition, owner._geoPosition);
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }
            else if (ecm._associatedTarget != null && !ecm._associatedTarget.IsDestroyed)
            {
                Vector3 dir = ecm._associatedTarget.transform.position - ecm.SensorPosition;
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }

            float rad = ecm.HeadingOfJam.Value * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        internal static Vector3 GetJammerAimDirHorizontal(SensorSystemECM ecm, ObjectBase owner)
        {
            if (ecm._geoPositionTargeted)
            {
                Vector3 dir = GeoPosition.getDirection(ecm._associatedTargetPosition, owner._geoPosition);
                dir.y = 0f;
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }
            else if (ecm._associatedTarget != null && !ecm._associatedTarget.IsDestroyed)
            {
                Vector3 dir = ecm._associatedTarget.transform.position - ecm.SensorPosition;
                dir.y = 0f;
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }

            float rad = ecm.HeadingOfJam.Value * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private static bool HasActiveRadarsAndCollectBands(List<SensorSystemRadar> list, ref uint mask, out bool anyActive)
        {
            anyActive = false;
            if (list == null)
                return false;

            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                    continue;
                Globals.Frequency freq = r._radar._rp._frequency;
                if (freq != Globals.Frequency.Undefined)
                {
                    mask |= EwBands.Mask(freq);
                    anyActive = true;
                }
            }
            return anyActive;
        }

        private static Globals.Frequency ResolveMissileThreatFrequency(Missile missile)
        {
            if (missile?._seeker?._ap != null &&
                missile._seeker._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
            {
                return missile._seeker._ap._frequency;
            }
            if (missile?._guidingRadarSystem?._radar?._rp != null)
            {
                return missile._guidingRadarSystem._radar._rp._frequency;
            }
            return Globals.Frequency.Undefined;
        }
    }
}
