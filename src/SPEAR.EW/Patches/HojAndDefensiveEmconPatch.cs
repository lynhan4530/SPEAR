#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class HojAndDefensiveEmconPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static bool _restoringOffensivePods;

        // =========================================================================
        // 1. Sloppy Home-on-Jam (HOJ) Fallback for Active/Semi-Active RF Seekers
        //    (Never touches RadiationSeeker ARMs or IRSeeker!)
        // =========================================================================
        [HarmonyPatch(typeof(SeekerBase), "searchPassiveRadioEmissionTarget")]
        [HarmonyPostfix]
        private static void SearchPassiveRadioEmissionPostfix(SeekerBase __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableSloppyHoj || __instance == null)
                return;

            // Strictly filter to ARH / SARH seekers falling back to HOJ — NEVER dedicated ARMs or IR seekers.
            if (__instance is not ActiveRadarSeeker && __instance is not SemiActiveRadarSeeker)
                return;

            SensorEcho echo = __instance._strongestSensorEcho;
            if (echo == null || echo._objectBase == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !EwTerminalState.IsStrictRfMissile(missile))
                return;

            // Dual-mode ARMs (e.g. AGM-88E AARGM with SecondaryPassiveRadarGuidanceType=Full) use a precision
            // broadband ARH interferometer rather than sloppy active-seeker Home-on-Jam fallback.
            if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                return;

            if (EgEwBridge.IsMissileManagedByEg(missile))
                return;

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            MissileEwProfile profile = meta != null
                ? meta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            TerminalMissileRecord rec = EwTerminalState.GetOrCreateRecord(missile, in profile);
            double now = GameTime.missionElapsedTime;
            rec.InHojFallback = true;
            rec.LastHojTime = now;
            EwTerminalState.TotalHojFallbackTicks++;

            // Passive HOJ gets bearing-only AOA without Doppler target velocity or range.
            echo._unitySpeedVector *= 0.25f;

            Vector3 missilePos = missile.transform.position;
            Vector3 targetPos = echo._unityPosition;
            Vector3 los = targetPos - missilePos;
            float distUnity = los.magnitude;
            if (distUnity < 0.05f)
                return;

            float distNmi = distUnity / TerminalEwMath.UnityPerNmi;
            bool isAir = echo._objectBase.isAirTarget();
            float errorDeg = TerminalEwMath.ComputeHojAngularErrorDeg(in profile, distNmi, isAir);

            Vector3 losDir = los / distUnity;
            Vector3 right = Vector3.Cross(Vector3.up, losDir);
            if (right.sqrMagnitude < 1e-4f)
                right = Vector3.right;
            else
                right.Normalize();

            // Smooth low-frequency deterministic sinusoidal wander (zero-GC, no jitter-twitch spikes).
            float t = (float)now;
            float phase = rec.HojPhaseRad;
            float latFreq = TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(isAir);
            float lateralWave = Mathf.Sin(t * latFreq + phase);
            float verticalWave = Mathf.Cos(t * 0.72f + phase * 1.37f);

            float offsetMag = distUnity * Mathf.Tan(errorDeg * Mathf.Deg2Rad);
            // Cap absolute aimpoint displacement so missile keeps flying roughly down the jammer bearing.
            float maxOffsetUnity = isAir ? 14.0f : 12.0f;
            if (offsetMag > maxOffsetUnity)
                offsetMag = maxOffsetUnity;

            Vector3 displaced = targetPos + right * (offsetMag * lateralWave);
            if (isAir)
            {
                Vector3 upPerp = Vector3.Cross(losDir, right).normalized;
                displaced += upPerp * (offsetMag * 0.55f * verticalWave);
                if (displaced.y < 0.20f)
                    displaced.y = 0.20f;
            }
            else
            {
                // Keep surface HOJ misses horizontal above sea level (no ocean plunge).
                displaced.y = Mathf.Max(targetPos.y, 0.16f);
            }

            echo._unityPosition = displaced;
        }

        // Airborne intercept accuracy penalty while missile is still in passive HOJ (has not burned through).
        [HarmonyPatch(typeof(Utils), "CalculateInterceptionChance", new[]
        {
            typeof(ObjectBase),
            typeof(WeaponBase),
            typeof(Projectile),
            typeof(string)
        })]
        [HarmonyPostfix]
        private static void CalculateInterceptionChancePostfix(WeaponBase weapon, ref bool __result)
        {
            if (!__result || !EwConfig.EnableMod || !EwConfig.EnableSloppyHoj)
                return;

            if (weapon is not Missile missile || !EwTerminalState.IsStrictRfMissile(missile))
                return;

            if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                return;

            if (EgEwBridge.IsMissileManagedByEg(missile))
                return;

            if (!EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord rec))
                return;

            double now = GameTime.missionElapsedTime;
            if (!rec.InHojFallback || (now - rec.LastHojTime) > 2.5)
                return;

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            MissileEwProfile profile = meta != null
                ? meta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            float retention = TerminalEwMath.ComputeHojAirborneHitRetention(in profile);
            if (Globals._rnd.NextDouble() >= retention)
            {
                __result = false;
            }
        }

        // =========================================================================
        // 2. Strict EMCON Enforcement & Defensive ECM Auto-Shutoff Lifecycle
        // =========================================================================
        [HarmonyPatch(typeof(ObjectBase), "setEMCON", new[] { typeof(bool), typeof(bool) })]
        [HarmonyPostfix]
        private static void SetEmconPostfix(ObjectBase __instance, bool emcon)
        {
            // Native orders and the EW panel both pass through setEMCON.
            EwDatalinkRelayManager.OnEmconChanged(__instance, emcon);
            EwCounterArmManager.OnEmconChanged(__instance, emcon);
            if (emcon)
            {
                EwAutoCrewManager.OnEmconEnabled(__instance);
                EwUnitStateManager.ClearManualSinglePodWake(__instance);
            }
            if (!emcon && !EwUnitStateManager.SuppressAutoWakeAllPods)
                CarrierLaunchStandby.ClearForUnit(__instance);

            if (!EwConfig.EnableMod || !EwConfig.EnableStrictDefensiveEmcon || __instance == null)
                return;

            if (__instance._ai != null)
            {
                __instance._ai._excludeFromAIRadarRoutine = emcon;
            }

            if (!emcon)
            {
                if (!_restoringOffensivePods && !EwUnitStateManager.SuppressAutoWakeAllPods)
                {
                    List<SensorSystemECM> restoreEcms = __instance._obp?._ecmSystems;
                    if (restoreEcms != null)
                    {
                        _restoringOffensivePods = true;
                        try
                        {
                            for (int i = 0; i < restoreEcms.Count; i++)
                            {
                                SensorSystemECM ecm = restoreEcms[i];
                                if (ecm != null && !ecm.IsDestroyed && !ecm.Inoperable.Value &&
                                    !EwUnitStateManager.IsSensorEffectivelyOn(ecm) &&
                                    CarrierLaunchStandby.IsOffensiveCapable(ecm))
                                {
                                    ecm.Enable(allowMessage: false);
                                }
                            }
                        }
                        finally
                        {
                            _restoringOffensivePods = false;
                        }
                    }
                }
                return;
            }

            EwTerminalState.ClearAutoTriggeredForUnit(__instance);
            EwMultiPodAndSurgeManager.OnUnitEmconEnabled(__instance);

            List<SensorSystemECM> ecms = __instance._obp?._ecmSystems;
            if (ecms == null)
                return;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (ecm == null || ecm.IsDestroyed)
                    continue;

                bool isOffensive = CarrierLaunchStandby.IsOffensiveCapable(ecm);
                if (!TerminalEwMath.ShouldDisableEcmInEmcon(isOffensive))
                {
                    // Keep Offensive/Universal pods enabled in silent standby so the stock Offensive ECM
                    // command never shows "no ammunition" or disappears after EMCON.
                    CarrierLaunchStandby.Mark(ecm);
                }
                else if (EwUnitStateManager.IsSensorEffectivelyOn(ecm))
                {
                    CarrierLaunchStandby.Release(ecm);
                    ecm.Disable();
                }
            }
        }

        [HarmonyPatch(typeof(ObjectBase), "CanAutomaticallyBreakForcedEmcon")]
        [HarmonyPrefix]
        private static bool CanAutomaticallyBreakForcedEmconPrefix(ObjectBase __instance, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableStrictDefensiveEmcon || __instance == null)
                return true;

            if (__instance.Emcon.Value || (__instance._ai != null && __instance._ai._excludeFromAIRadarRoutine))
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(AI), "CheckForRaiseAlert", new[] { typeof(bool) })]
        [HarmonyPrefix]
        private static bool AiCheckForRaiseAlertPrefix(AI __instance)
        {
            if (!EwConfig.EnableMod || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null)
                return true;

            if (EwConfig.EnableStrictDefensiveEmcon && (host.Emcon.Value || __instance._excludeFromAIRadarRoutine))
                return false;

            if (EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(host))
                return false;

            return true;
        }

        [HarmonyPatch(typeof(AI), "TryStartDefensiveJam")]
        [HarmonyPrefix]
        private static bool AiTryStartDefensiveJamPrefix(AI __instance)
        {
            return AllowAiJamming(__instance, allowRadarOffOffensive: false);
        }

        [HarmonyPatch(typeof(AI), "UpdateOffensiveAutoJam")]
        [HarmonyPrefix]
        private static bool AiUpdateOffensiveAutoJamPrefix(AI __instance)
        {
            return AllowAiJamming(__instance, allowRadarOffOffensive: true);
        }

        [HarmonyPatch(typeof(AI), "UpdateJammerPositioning")]
        [HarmonyPrefix]
        private static bool AiUpdateJammerPositioningPrefix(AI __instance)
        {
            return AllowAiJamming(__instance, allowRadarOffOffensive: true);
        }

        private static bool AllowAiJamming(AI ai, bool allowRadarOffOffensive)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableStrictDefensiveEmcon || ai == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(ai);
            if (host == null)
                return true;

            if (Compat.DcmEwBridge.ShouldYieldJamControl(host, count: false))
                return false;

            // Explicit forced EMCON always blocks AI jamming.
            if (ai._excludeFromAIRadarRoutine)
                return false;

            // Standoff EW aircraft normally fly with search radars off (Emcon.Value == true).
            // Allow offensive auto-jamming/positioning unless forced EMCON was set.
            if (!allowRadarOffOffensive && host.Emcon.Value)
                return false;

            return true;
        }

        [HarmonyPatch(typeof(SensorSystemECM), "OnUpdate")]
        [HarmonyPostfix]
        private static void SensorSystemEcmAutoShutoffPostfix(SensorSystemECM __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableStrictDefensiveEmcon || __instance == null)
                return;

            EwTerminalState.TryUpdateDefensiveAutoShutoff(
                __instance,
                GameTime.missionElapsedTime,
                EwConfig.DefensiveEcmShutoffDelaySeconds);
        }
    }
}
