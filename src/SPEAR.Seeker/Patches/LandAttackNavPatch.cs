#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Land-attack navigation degradation for L-band GNSS jamming, TERCOM terrain relief gating,
    /// DSMAC optical/weather correlation, and INS fallback drift.
    /// </summary>
    internal static class LandAttackNavPatch
    {
        private const int MaxJammerSamples = 16;
        private const double JamCheckIntervalSec = 1.0;
        private const double TerrainSampleIntervalSec = 0.5;

        internal static bool IsLandAttackEngagement(Missile missile, out LandAttackNavProfile profile)
        {
            profile = LandAttackNavProfile.None;
            if (missile == null || missile._ap == null)
                return false;

            profile = SeekerStateManager.ResolveLandAttackNavProfile(missile._ap);
            if (!profile.IsLandAttackNavCapable)
                return false;

            ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
            if (target is LandUnit)
                return true;

            if (target is Vessel || target is Submarine || target is Aircraft || target is Helicopter)
                return false;

            if (missile._ap._canNotAttackTypes != null &&
                missile._ap._canNotAttackTypes.Contains(ObjectBase.ObjectType.Vessel))
            {
                return true;
            }

            return TerrainUtils.GetHeightAt(missile.AimPointGeoPosition) > 0.001f;
        }

        internal static void TickLandAttackNav(Missile missile)
        {
            if (!IsLandAttackEngagement(missile, out LandAttackNavProfile profile))
                return;

            SeekerStateManager.LandAttackNavRecord rec = SeekerStateManager.GetOrCreateLandNavRecord(missile, in profile);
            if (rec == null)
                return;

            double now = GameTime.missionElapsedTime;
            rec.LastEvalTime = now;
            rec.TargetName = missile.CurrentTarget != null ? (missile.CurrentTarget.DisplayNameShort ?? string.Empty) : "Ground";

            // Throttled terrain elevation sample (0.5 s).
            if (now - rec.LastTerrainSampleTime >= TerrainSampleIntervalSec)
            {
                rec.LastTerrainSampleTime = now;
                rec.LastTerrainHeightMeters = TerrainUtils.GetRealHeightInMetersAt(missile._geoPosition);
            }

            // Throttled L-band GNSS jamming query (1.0 s, zero-GC stackalloc).
            if (profile.HasGnss && now - rec.LastJamCheckTime >= JamCheckIntervalSec)
            {
                rec.LastJamCheckTime = now;
                EvaluateHostileGnssJammers(missile, profile.GnssTier, out bool jammed, out float marginDb);
                rec.CachedGnssJammed = jammed;
                rec.CachedGnssJamMarginDb = marginDb;
            }

            Vector3 pos = missile.transform.position;
            float terrainM = rec.LastTerrainHeightMeters;
            float altAglM = MathF.Max(0f, pos.y * SpearUnits.MetersPerUnity - MathF.Max(0f, terrainM));
            float speedMps = missile._velocityInKnots * SpearUnits.MpsPerKnot;

            ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
            Vector3 targetPos = target != null ? target.transform.position : missile.AimPointGeoPosition.ToUnity();
            float dx = targetPos.x - pos.x;
            float dz = targetPos.z - pos.z;
            float distToTargetNm = MathF.Sqrt(dx * dx + dz * dz) * SpearUnits.NmiPerUnity;

            bool terminalOpticalLocked = (profile.HasTerminalIir || missile._seeker is TVSeeker)
                && missile._seeker != null
                && missile._seeker.isActive()
                && missile._seeker._lockedOnTarget != null;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            LandAttackNavMath.StepNavigation(
                ref rec.State,
                in profile,
                in env,
                GameTime.fixedDeltaTime,
                speedMps,
                altAglM,
                terrainM,
                distToTargetNm,
                rec.CachedGnssJammed,
                rec.CachedGnssJamMarginDb,
                terminalOpticalLocked,
                missile.UniqueID);

            LandAttackNavFlags flags = rec.State.Flags;
            bool gnssJammed = (flags & LandAttackNavFlags.GnssJammed) != 0;
            bool tercomFix = (flags & LandAttackNavFlags.TercomFixActive) != 0;
            bool tercomFlat = (flags & LandAttackNavFlags.TercomDeniedFlat) != 0;
            bool dsmacLock = (flags & LandAttackNavFlags.DsmacLockActive) != 0;
            bool dsmacWx = (flags & LandAttackNavFlags.DsmacDegradedWeather) != 0;

            if (gnssJammed && !rec.PrevGnssJammed) SeekerStateManager.GnssJammedEvents++;
            if (tercomFix && !rec.PrevTercomFix) SeekerStateManager.TercomFixEvents++;
            if (tercomFlat && !rec.PrevTercomFlat) SeekerStateManager.TercomFlatDeniedEvents++;
            if (dsmacLock && !rec.PrevDsmacLock) SeekerStateManager.DsmacLockEvents++;
            if (dsmacWx && !rec.PrevDsmacWx) SeekerStateManager.DsmacWeatherDegradedEvents++;

            rec.PrevGnssJammed = gnssJammed;
            rec.PrevTercomFix = tercomFix;
            rec.PrevTercomFlat = tercomFlat;
            rec.PrevDsmacLock = dsmacLock;
            rec.PrevDsmacWx = dsmacWx;
        }

        private static void EvaluateHostileGnssJammers(
            Missile missile,
            GnssAntiJamTier tier,
            out bool isJammed,
            out float marginDb)
        {
            isJammed = false;
            marginDb = -99f;

            if (tier == GnssAntiJamTier.None || !EwPlugin.IsLoaded)
                return;

            List<SensorSystemECM> active = EwJammerRegistry.ActiveJammers;
            if (active == null || active.Count == 0)
                return;

            Span<GnssJammerSample> samples = stackalloc GnssJammerSample[MaxJammerSamples];
            int count = 0;
            Vector3 mPos = missile.transform.position;

            for (int i = 0; i < active.Count && count < MaxJammerSamples; i++)
            {
                SensorSystemECM ecm = active[i];
                if (ecm == null || ecm.IsDestroyed || ecm._baseObject == null || ecm._baseObject.IsDestroyed)
                    continue;

                ObjectBase host = ecm._baseObject;
                if (host._taskforce == null || missile._taskforce == null || host._taskforce == missile._taskforce)
                    continue;

                if (host._taskforce.RelationshipTo(missile._taskforce) != RelationsState.Hostile)
                    continue;

                if (!EwUnitStateManager.IsJammerRadiatingNoise(ecm))
                    continue;

                ECMParameters ep = ecm._ecm?._ep;
                if (ep == null)
                    continue;

                bool hasLBand = ep._frequencies != null && ep._frequencies.Contains(Globals.Frequency.L_Band);
                if (!hasLBand)
                    continue;

                Vector3 hPos = host.transform.position;
                Vector3 toMissile = mPos - hPos;
                float distNm = toMissile.magnitude * SpearUnits.NmiPerUnity;
                if (distNm > 120f)
                    continue;

                float halfCone = 180f;
                float offAxisDeg = 0f;
                if (ep._jamConeFov > 1f && ep._jamConeFov < 350f && ep._type != ECMParameters.ECMType.Defensive)
                {
                    halfCone = ep._jamConeFov * 0.5f;
                    Vector3 aimDir = host.transform.forward;
                    if (ecm._associatedTarget != null && !ecm._associatedTarget.IsDestroyed)
                    {
                        Vector3 d = ecm._associatedTarget.transform.position - hPos;
                        if (d.sqrMagnitude > 1e-4f)
                            aimDir = d.normalized;
                    }
                    else if (ecm._geoPositionTargeted)
                    {
                        Vector3 d = ecm._associatedTargetPosition.ToUnity() - hPos;
                        if (d.sqrMagnitude > 1e-4f)
                            aimDir = d.normalized;
                    }
                    if (toMissile.sqrMagnitude > 1e-4f)
                        offAxisDeg = Vector3.Angle(aimDir, toMissile);
                }

                // Real ERP in watts: PeakPower is kW, _gainFactor is linear 10^(Gain_dB/10).
                float peakKw = ep._peakPower > 0f ? ep._peakPower : ep.SelfScreenPower;
                float gainLin = ep._gainFactor > 0.01f ? ep._gainFactor : 1f;
                float rawErpWatts = MathF.Max(0f, peakKw * 1000f * gainLin);

                int bandCount = ep._frequencies != null && ep._frequencies.Count > 0 ? ep._frequencies.Count : 1;
                var eaMode = EwUnitStateManager.GetEffectiveEaMode(host);
                var focusBand = EwUnitStateManager.GetEffectiveJammerFocusBand(host);
                float bandScale;
                if (eaMode == AirborneEaMode.C2Attack || focusBand == JammerFocusBand.AirSearch)
                {
                    bandScale = MathF.Min(1.0f, 2.5f / bandCount);
                }
                else if (focusBand == JammerFocusBand.FireControl || focusBand == JammerFocusBand.MissileSeekers)
                {
                    bandScale = 0.03f;
                }
                else
                {
                    bandScale = 1.0f / bandCount;
                }
                float erpWatts = rawErpWatts * bandScale;

                bool hasLos = TerrainUtils.IsLineOfSightBetween(host, missile)._los;
                samples[count++] = new GnssJammerSample(distNm, erpWatts, offAxisDeg, halfCone, hasLos);
            }

            if (count > 0)
            {
                marginDb = LandAttackNavMath.EvaluateGnssJammingMarginDb(tier, samples.Slice(0, count), out isJammed);
            }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.CalcEstimatedTargetPosition))]
    internal static class LandAttackNavAimpointOffsetPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;

            if (!SeekerStateManager.TryGetLandNavRecord(__instance.UniqueID, out SeekerStateManager.LandAttackNavRecord rec))
                return;

            if ((rec.State.Flags & LandAttackNavFlags.TerminalIirYielded) != 0)
                return;

            if (rec.State.AppliedOffsetMeters <= 0.5f)
                return;

            float offsetU = rec.State.AppliedOffsetMeters * SpearUnits.UnityPerMeter;
            Vector3 pos = __instance._currentKnownTargetPosition;
            pos.x += rec.State.DriftDirX * offsetU;
            pos.z += rec.State.DriftDirZ * offsetU;

            float groundY = TerrainUtils.GetHeightAt(new GeoPosition(pos));
            pos.y = groundY > 0.001f ? MathF.Max(0f, groundY - 0.03f) : 0f;
            __instance._currentKnownTargetPosition = pos;
            SeekerStateManager.LandNavDriftAppliedEvents++;
        }
    }
}
