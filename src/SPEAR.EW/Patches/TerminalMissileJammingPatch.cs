#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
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
    internal static class TerminalMissileJammingPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly Type TerminalApproachType =
            typeof(Missile).GetNestedType("TerminalApproach", BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly AccessTools.FieldRef<object, Missile> RefTerminalMissile =
            CreateTerminalMissileFieldRef();

        private static readonly MethodInfo TerminalCalculateDeviationMethod =
            TerminalApproachType != null
                ? AccessTools.Method(TerminalApproachType, "CalculateDeviation")
                : null;

        private static AccessTools.FieldRef<object, Missile> CreateTerminalMissileFieldRef()
        {
            if (TerminalApproachType == null)
                return null;
            FieldInfo fi = AccessTools.Field(TerminalApproachType, "_missile");
            if (fi == null)
                return null;
            try
            {
                return AccessTools.FieldRefAccess<object, Missile>(fi);
            }
            catch
            {
                return null;
            }
        }

        // =========================================================================
        // 1. ActiveRadarSeeker continuous noise SSJ burn-through context
        // =========================================================================
        [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
        [HarmonyPrefix]
        private static void ActiveSeekerSearchPrefix(ActiveRadarSeeker __instance, out Missile __state)
        {
            __state = EwTerminalState.ActiveSeekerMissile;

            if (!EwConfig.EnableMod || !EwConfig.EnableTerminalMissileOverhaul || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !EwTerminalState.IsStrictRfMissile(missile))
                return;

            if (EgEwBridge.IsMissileManagedByEg(missile))
                return;

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            if (meta == null)
                return;

            EwTerminalState.ActiveSeekerMissile = missile;
            EwTerminalState.ActiveSeekerProfile = meta.Profile;
            EwTerminalState.ActiveSeekerAntiJammerBonus =
                TerminalEwMath.ResolveRuntimeAntiJammerBonus(
                    missile._ap._antiJammerBonus, in meta.Profile, EwConfig.EnableMissileBonusNormalization);
        }

        [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
        [HarmonyPostfix]
        private static void ActiveSeekerSearchPostfix(ActiveRadarSeeker __instance)
        {
            if (!EwConfig.EnableMod || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile)
                return;

            if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                return;

            if (__instance._strongestSensorEcho != null &&
                __instance._strongestSensorEcho._objectBase != null &&
                EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord rec))
            {
                // If active radar echo succeeded (not freshly populated by HOJ fallback on this tick), clear HOJ flag.
                double now = GameTime.missionElapsedTime;
                if (rec.InHojFallback && (now - rec.LastHojTime) > 0.05)
                {
                    rec.InHojFallback = false;
                }
            }
        }

        [HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]
        [HarmonyFinalizer]
        private static void ActiveSeekerSearchFinalizer(Missile __state)
        {
            EwTerminalState.ActiveSeekerMissile = __state;
        }

        [HarmonyPatch(typeof(RadarCalculator), "ApplyJammingToDetectionRange")]
        [HarmonyPostfix]
        private static void ApplyJammingSeekerPostfix(
            float maxDetectionRangeMeter,
            ref float __result)
        {
            Missile missile = EwTerminalState.ActiveSeekerMissile;
            if (missile == null || !EwConfig.EnableMod || !EwConfig.EnableTerminalMissileOverhaul)
                return;

            if (maxDetectionRangeMeter <= 1e-3f)
                return;

            float adjusted = TerminalEwMath.ComputeSeekerBurnThroughMeters(
                maxDetectionRangeMeter,
                __result,
                in EwTerminalState.ActiveSeekerProfile,
                EwTerminalState.ActiveSeekerAntiJammerBonus);

            __result = adjusted;

            TerminalMissileRecord rec = EwTerminalState.GetOrCreateRecord(missile, in EwTerminalState.ActiveSeekerProfile);
            float degradation = 1.0f - (adjusted / maxDetectionRangeMeter);
            if (degradation < 0f) degradation = 0f;
            if (degradation > 1f) degradation = 1f;
            rec.NoiseDegradationLevel = degradation;
        }

        // =========================================================================
        // 2. Suppress vanilla 3.0 nmi instant coin-flip in ECM.jamWeapon for RF missiles
        // =========================================================================
        [HarmonyPatch(typeof(ECM), "jamWeapon", new[] { typeof(WeaponBase) })]
        [HarmonyPrefix]
        private static bool EcmJamWeaponPrefix(ECM __instance, WeaponBase weapon, ref bool __result)
        {
            if ((CarrierLaunchStandby.IsSilent(__instance._parentECMSystem) ||
                 EwReceiverModel.InPause(__instance._parentECMSystem)) &&
                weapon is Missile standbyThreat && EwTerminalState.IsStrictRfMissile(standbyThreat))
            {
                __result = false;
                return false;
            }

            if (!EwConfig.EnableMod || !EwConfig.EnableTerminalMissileOverhaul)
                return true;

            if (weapon is not Missile missile || !EwTerminalState.IsStrictRfMissile(missile))
                return true;

            if (EgEwBridge.IsMissileManagedByEg(missile))
                return true;

            __result = false;
            return false;
        }

        // =========================================================================
        // 3. Replace vanilla TerminalApproach.CalculateDeviation 3.0 nmi sea-dive
        //    with continuous RGPO/VGPO/Cross-Eye deception + wide-miss steering
        //    (Option A Hybrid Bridge: runs for BOTH Vanilla AND EG-managed RF missiles!)
        // =========================================================================
        [HarmonyPatch]
        internal static class TerminalApproachCalculateDeviationPatch
        {
            private static bool Prepare()
            {
                return TerminalCalculateDeviationMethod != null && RefTerminalMissile != null;
            }

            private static MethodBase TargetMethod()
            {
                return TerminalCalculateDeviationMethod;
            }

            [HarmonyPrefix]
            [HarmonyPriority(Priority.High)]
            private static bool Prefix(object __instance)
            {
                if (!EwConfig.EnableMod || __instance == null || RefTerminalMissile == null)
                    return true;

                Missile missile = RefTerminalMissile(__instance);
                if (missile == null || !EwTerminalState.IsStrictRfMissile(missile))
                    return true;

                // Dual-mode ARMs (e.g. AGM-88E AARGM with SecondaryPassiveRadarGuidanceType=Full) home directly
                // on radiating radars/jammers; active-radar RGPO/wide-miss soft-kill must not steer them wide.
                if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                {
                    if (!EgEwBridge.IsMissileManagedByEg(missile))
                    {
                        missile._deviationMagnitudeWithJam = 0f;
                    }
                    return true;
                }

                ObjectBase currentTarget = missile.CurrentTarget;
                if (currentTarget == null &&
                    missile.CurrentIntendedTargetObject != null &&
                    !missile.CurrentIntendedTargetObject.IsDestroyed)
                {
                    Vector3 toIntended = missile.CurrentIntendedTargetObject.transform.position - missile.transform.position;
                    if (toIntended.sqrMagnitude > 1e-4f && Vector3.Dot(missile.transform.forward, toIntended.normalized) > 0.25f)
                    {
                        currentTarget = missile.CurrentIntendedTargetObject;
                    }
                }
                bool isEgManaged = EgEwBridge.IsMissileManagedByEg(missile);

                if (!EwConfig.EnableTerminalMissileOverhaul)
                {
                    if (currentTarget != null && Globals._testIsUnitDefenseActive)
                    {
                        EvaluateDefensiveEcmTrigger(missile, currentTarget, out _, out _, out _);
                    }
                    return true;
                }

                // Option A Hybrid Bridge: run continuous deceptive RGPO/VGPO tracking for BOTH Vanilla and EG missiles.
                // For EG missiles, return true so EG's own Deviation prefix zeroes vanilla deviation cleanly while
                // our CalcEstimatedTargetPosition / getEstimatedTargetPosition postfixes steer fooled missiles wide.
                RunContinuousTerminalDefense(missile, currentTarget, isEgManaged);
                return isEgManaged;
            }
        }

        internal static Globals.Frequency ResolveMissileRfFrequency(Missile missile)
        {
            Globals.Frequency freq = Globals.Frequency.Undefined;
            if (missile._ap._midCourseCorrection == AmmunitionParameters.MidCourseCorrection.RadioCommand &&
                missile._guidingRadarSystem?._radar?._rp != null)
            {
                freq = missile._guidingRadarSystem._radar._rp._frequency;
            }

            SeekerBase seeker = missile._seeker;
            if (seeker != null && seeker.isActive())
            {
                if (seeker._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
                {
                    freq = seeker._ap._frequency;
                }
                else if (seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming &&
                         missile._guidingRadarSystem?._radar?._rp != null)
                {
                    freq = missile._guidingRadarSystem._radar._rp._frequency;
                }
            }
            else if (freq == Globals.Frequency.Undefined &&
                     missile._ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
            {
                freq = missile._ap._frequency;
            }

            return freq;
        }

        internal static bool EvaluateDefensiveEcmTrigger(
            Missile missile,
            ObjectBase target,
            out SensorSystemECM bestActiveEcm,
            out float rangeNmi,
            out float maxEnvelopeNmi)
        {
            bestActiveEcm = null;
            maxEnvelopeNmi = missile._isTargetAirborne
                ? TerminalEwMath.AirDeceptionMaxRangeNmi
                : TerminalEwMath.SurfaceDeceptionMaxRangeNmi;

            Vector3 delta = target.transform.position - missile.transform.position;
            rangeNmi = delta.magnitude / TerminalEwMath.UnityPerNmi;
            if (rangeNmi > maxEnvelopeNmi)
                return false;

            Globals.Frequency missileFreq = ResolveMissileRfFrequency(missile);
            if (missileFreq == Globals.Frequency.Undefined)
                return false;

            List<SensorSystemECM> ecms = target._obp?._ecmSystems;
            if (ecms == null || ecms.Count == 0)
                return false;

            double now = GameTime.missionElapsedTime;
            bool allowAutoTrigger = !(target is WeaponBase) &&
                (EwConfig.EnableStrictDefensiveEmcon
                    ? !target.Emcon.Value
                    : target.CanAutomaticallyBreakForcedEmcon());

            float bestScore = -1f;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (ecm == null || ecm.IsDestroyed || ecm.Inoperable.Value || ecm._ecm?._ep == null)
                    continue;

                var face = ecm;
                var ep = ecm._ecm._ep;
                if (ep._type != ECMParameters.ECMType.Defensive &&
                    !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(ecm, target, missile.transform.position,
                        out face, out ep, out _, out _)) continue;
                float share = ep._type == ECMParameters.ECMType.Defensive ? 1f :
                    C2AttackMath.GetRadarEaPowerMultiplier(EwUnitStateManager.GetEffectiveEaMode(target));
                if (share <= 0 || (ep._type == ECMParameters.ECMType.Offensive &&
                    (ep._jamChance <= 0 || !ecm.Jams.Value))) continue;

                if (ep._type == ECMParameters.ECMType.Offensive ||
                    (ep._type == ECMParameters.ECMType.Universal &&
                     (ecm.Jams.Value || ecm._associatedTarget != null || ecm._geoPositionTargeted)))
                {
                    float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(ecm, target, missile.transform.position, halfFov, out _, out _))
                        continue;
                }

                if (!ep._frequencies.Contains(missileFreq))
                    continue;

                if (CarrierLaunchStandby.IsSilent(ecm) || EwReceiverModel.InPause(ecm))
                    continue;

                bool isOn = EwUnitStateManager.IsSensorEffectivelyOn(ecm);
                if (!isOn)
                {
                    if (allowAutoTrigger)
                    {
                        ecm.Enable();
                        EwTerminalState.MarkDefensiveEcmAutoTriggered(ecm, target, missile.UniqueID, now);
                        isOn = true;
                    }
                    else
                    {
                        continue;
                    }
                }
                else
                {
                    EwTerminalState.RefreshDefensiveEcmThreat(ecm, missile.UniqueID, now);
                }

                if (isOn)
                {
                    CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                    float score = share * ep._jamChance * TerminalEwMath.ComputeJammerDeceptionFactor(arch);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestActiveEcm = face;
                    }
                }
            }

            return bestActiveEcm != null;
        }

        private static void RunContinuousTerminalDefense(Missile missile, ObjectBase currentTarget, bool isEgManaged)
        {
            if (!isEgManaged)
            {
                missile._finalDeviationMagnitude = missile._CEPdeviationMagnitude;

                // Never let vanilla's sea-dive flag trigger on RF missiles managed by Phase 2.
                missile._deviationMagnitudeWithJam = 0f;
            }

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            MissileEwProfile profile = meta != null
                ? meta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            TerminalMissileRecord rec = EwTerminalState.GetOrCreateRecord(missile, in profile);
            double now = GameTime.missionElapsedTime;
            float dt = rec.LastEvalTime < -100.0
                ? GameTime.fixedDeltaTime
                : Mathf.Clamp((float)(now - rec.LastEvalTime), 0f, 0.5f);
            rec.LastEvalTime = now;

            bool egTrackingDecoy = isEgManaged && EgEwBridge.IsEgMissileTrackingDecoy(missile);
            bool lockedOnDecoy = missile._seeker?._lockedOnCountermeasure != null || egTrackingDecoy;

            // Count EG jammer+chaff synergy spoofs for live F10 telemetry.
            if (egTrackingDecoy && !rec.EgChaffSynergyCounted && (rec.DeceptionPullLevel > 0.10f || rec.NoiseDegradationLevel > 0.10f))
            {
                rec.EgChaffSynergyCounted = true;
                EwTerminalState.TotalChaffSynergySpoofs++;
            }

            if (currentTarget != null &&
                !currentTarget.IsDestroyed &&
                currentTarget._type != ObjectBase.ObjectType.Chaff &&
                !lockedOnDecoy &&
                Globals._testIsUnitDefenseActive)
            {
                rec.TargetUid = currentTarget.UniqueID;

                bool hasActiveJammer = EvaluateDefensiveEcmTrigger(
                    missile, currentTarget, out SensorSystemECM bestEcm, out float rangeNmi, out float maxEnvNmi);
                bool inPassiveHoj = rec.InHojFallback && (now - rec.LastHojTime) <= 0.5;

                if (hasActiveJammer && bestEcm?._ecm?._ep != null &&
                    TerminalEwMath.ShouldEvaluateActiveDeception(false, inPassiveHoj))
                {
                    ECMParameters ep = bestEcm._ecm._ep;
                    CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                    rec.ActiveJammerName = bestEcm.DisplayName.Value ?? ep._systemName ?? string.Empty;

                    float effAjb = TerminalEwMath.ResolveRuntimeAntiJammerBonus(
                        missile._ap._antiJammerBonus, in profile, EwConfig.EnableMissileBonusNormalization);

                    float surgeDecMult = EwMultiPodAndSurgeManager.GetUnitSurgeDeceptionMult(currentTarget);
                    if (ep._type != ECMParameters.ECMType.Defensive)
                        surgeDecMult *= C2AttackMath.GetRadarEaPowerMultiplier(EwUnitStateManager.GetEffectiveEaMode(currentTarget));
                    int simBands = ecmMeta != null ? ecmMeta.Profile.SimultaneousBands : 1;
                    int decmCap = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(arch, simBands);
                    int activeSalvo = !rec.HasPassedTarget
                        ? EwTerminalState.RecordAndGetActiveSalvoLoad(currentTarget.UniqueID, missile.UniqueID, decmCap, now)
                        : 1;

                    if (DM._jamOverride == 1)
                    {
                        TriggerSoftKillWideMiss(missile, currentTarget, bestEcm, rec, in profile, arch, isEgManaged);
                    }
                    else if (DM._jamOverride != 2 && rec.Stage != TerminalSoftKillStage.SoftKilledWideMiss)
                    {
                        float salvoFactor = EwConfig.EnableMultiBeamAndSalvoSaturation
                            ? AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(activeSalvo, decmCap)
                            : 1.0f;

                        float pullRate = TerminalEwMath.ComputeDeceptionPullRatePerSecond(
                            ep._jamChance, arch, in profile, effAjb, rangeNmi, maxEnvNmi) * surgeDecMult * salvoFactor;

                        if (pullRate > 0f && dt > 0f)
                        {
                            rec.DeceptionProgress = Mathf.Clamp01(rec.DeceptionProgress + pullRate * dt);
                            rec.DeceptionPullLevel = Mathf.MoveTowards(
                                rec.DeceptionPullLevel,
                                Mathf.Clamp01(rec.DeceptionProgress * 1.15f),
                                0.65f * dt);

                            EnsureLateralMissDirection(missile, currentTarget, rec);

                            if (rec.Stage == TerminalSoftKillStage.None && rec.DeceptionProgress >= 0.12f)
                            {
                                rec.Stage = TerminalSoftKillStage.GateWalking;
                            }

                            // Mid-deception RGPO/VGPO temporary lock-break / re-acquisition delay.
                            // Only allowed outside 1.5 nmi and freezes at target's actual position (0m lateral shove)
                            // so non-soft-killed missiles always re-lock cleanly and hit dead-center.
                            if (rec.Stage == TerminalSoftKillStage.GateWalking &&
                                !rec.HasLockBreakOccurred &&
                                rec.DeceptionProgress >= 0.45f &&
                                TerminalEwMath.IsLockBreakCoastAllowed(rangeNmi))
                            {
                                rec.HasLockBreakOccurred = true;
                                rec.Stage = TerminalSoftKillStage.LockBreakCoast;
                                float dur = Mathf.Min(TerminalEwMath.ComputeLockBreakDurationSeconds(in profile, arch), 1.5f);
                                rec.LockBreakUntilTime = now + dur;
                                rec.CoastFrozenPos = currentTarget.transform.position;
                                rec.CoastFrozenGeoPos = new GeoPosition(currentTarget.transform.position);
                                rec.HasCoastFrozenGeoPos = true;
                                if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null)
                                {
                                    DynamicEwMod.EwPlugin.Log.LogInfo(
                                        $"[DynamicEW] LOCK-BREAK COAST {rec.AmmoName}#{missile.UniqueID} -> {currentTarget.DisplayNameShort} start dur={dur:F2}s rng={rangeNmi:F2}nm");
                                }
                                rec.LastLoggedStage = rec.Stage;
                                rec.LastAimOffsetLogTime = now;
                            }

                            if (rec.Stage == TerminalSoftKillStage.LockBreakCoast &&
                                (now >= rec.LockBreakUntilTime || rangeNmi <= 1.25f))
                            {
                                rec.HasCoastFrozenGeoPos = false;
                                rec.CoastFrozenPos = Vector3.zero;
                                rec.Stage = TerminalSoftKillStage.GateWalking;
                                if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null)
                                {
                                    DynamicEwMod.EwPlugin.Log.LogInfo(
                                        $"[DynamicEW] LOCK-BREAK COAST {rec.AmmoName}#{missile.UniqueID} -> {currentTarget.DisplayNameShort} expired rng={rangeNmi:F2}nm");
                                }
                                rec.LastLoggedStage = rec.Stage;
                                rec.LastAimOffsetLogTime = now;
                            }

                            // Continuous cumulative soft-kill hazard check (100% symmetrical Player/AI).
                            float hazard = TerminalEwMath.ComputeSoftKillHazardPerSecond(
                                ep._jamChance, arch, in profile, effAjb, rangeNmi, maxEnvNmi) * surgeDecMult * salvoFactor;
                            if (hazard > 0f)
                            {
                                double stepProb = 1.0 - Math.Exp(-(double)hazard * (double)dt);
                                if (Globals._rnd.NextDouble() < stepProb)
                                {
                                    TriggerSoftKillWideMiss(missile, currentTarget, bestEcm, rec, in profile, arch, isEgManaged);
                                }
                            }
                        }
                        else if (rec.Stage == TerminalSoftKillStage.LockBreakCoast &&
                                 (now >= rec.LockBreakUntilTime || rangeNmi <= 1.25f))
                        {
                            rec.HasCoastFrozenGeoPos = false;
                            rec.CoastFrozenPos = Vector3.zero;
                            rec.Stage = TerminalSoftKillStage.GateWalking;
                            if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null)
                            {
                                DynamicEwMod.EwPlugin.Log.LogInfo(
                                    $"[DynamicEW] LOCK-BREAK COAST {rec.AmmoName}#{missile.UniqueID} -> {currentTarget.DisplayNameShort} expired rng={rangeNmi:F2}nm");
                            }
                            rec.LastLoggedStage = rec.Stage;
                            rec.LastAimOffsetLogTime = now;
                        }
                    }
                }
                else if (dt > 0f && rec.Stage != TerminalSoftKillStage.SoftKilledWideMiss)
                {
                    // Jammer turned off / out of envelope / in EMCON: gate pull and coast decay cleanly.
                    TerminalSoftKillStage prevStage = rec.Stage;
                    TerminalEwMath.StepInactiveJammerTerminalDecay(
                        ref rec.Stage,
                        ref rec.DeceptionPullLevel,
                        ref rec.CurrentMissOffsetUnity,
                        ref rec.HasCoastFrozenGeoPos,
                        now,
                        rec.LockBreakUntilTime,
                        rangeNmi,
                        dt);
                    if (!rec.HasCoastFrozenGeoPos)
                        rec.CoastFrozenPos = Vector3.zero;
                    if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null && prevStage != rec.Stage)
                    {
                        if (prevStage == TerminalSoftKillStage.LockBreakCoast)
                        {
                            DynamicEwMod.EwPlugin.Log.LogInfo(
                                $"[DynamicEW] LOCK-BREAK COAST {rec.AmmoName}#{missile.UniqueID} -> {currentTarget.DisplayNameShort} expired -> {rec.Stage} rng={rangeNmi:F2}nm");
                        }
                        else if (prevStage == TerminalSoftKillStage.GateWalking && rec.Stage == TerminalSoftKillStage.None)
                        {
                            DynamicEwMod.EwPlugin.Log.LogInfo(
                                $"[DynamicEW] GATE WALK {rec.AmmoName}#{missile.UniqueID} -> {currentTarget.DisplayNameShort} exit rng={rangeNmi:F2}nm");
                        }
                        rec.LastLoggedStage = rec.Stage;
                        rec.LastAimOffsetLogTime = now;
                    }
                }

                // Smoothly ramp wide-miss lateral steering offset ONLY when soft-killed;
                // GateWalking stays inside hull beam (<= 0.08u / 5.4m) and tapers to exact 0m inside 0.85 nmi burn-through.
                if (rec.Stage == TerminalSoftKillStage.SoftKilledWideMiss)
                {
                    rec.DeceptionPullLevel = 1.0f;
                    EnsureLateralMissDirection(missile, currentTarget, rec);

                    if (missile._isTargetAirborne && !isEgManaged)
                    {
                        missile._interceptionData[currentTarget] = false;
                        missile._finalDeviationMagnitude = Mathf.Max(
                            missile._finalDeviationMagnitude,
                            rec.TargetMissOffsetUnity);
                    }
                    else
                    {
                        // Surface missiles (Vanilla + EG) AND airborne EG missiles steer laterally via aimpoint offset.
                        float rampDur = TerminalEwMath.ComputeWideMissRampDurationSeconds(rangeNmi);
                        float rampRate = Mathf.Max(rec.TargetMissOffsetUnity, 2.5f) / rampDur;
                        rec.CurrentMissOffsetUnity = Mathf.MoveTowards(
                            rec.CurrentMissOffsetUnity,
                            rec.TargetMissOffsetUnity,
                            rampRate * dt);
                    }
                }
                else if (rec.Stage == TerminalSoftKillStage.GateWalking && (!missile._isTargetAirborne || isEgManaged))
                {
                    float targetWalk = TerminalEwMath.ComputeGateWalkOffsetUnity(
                        rec.DeceptionPullLevel, rangeNmi, missile._isTargetAirborne);
                    if (targetWalk <= 0f)
                    {
                        rec.CurrentMissOffsetUnity = 0f;
                    }
                    else
                    {
                        rec.CurrentMissOffsetUnity = Mathf.MoveTowards(rec.CurrentMissOffsetUnity, targetWalk, 0.5f * dt);
                        if (rec.CurrentMissOffsetUnity > targetWalk)
                            rec.CurrentMissOffsetUnity = targetWalk;
                    }
                }
                else if (rec.Stage == TerminalSoftKillStage.None)
                {
                    rec.CurrentMissOffsetUnity = 0f;
                }

                // Vanilla airborne miss-interception offset (for failed interception roll).
                if (!isEgManaged &&
                    missile._isTargetAirborne &&
                    missile._interceptionData.TryGetValue(currentTarget, out bool willHit) &&
                    !willHit)
                {
                    float minMiss = missile._ap._fuzeProximityDistance + 0.29761875f;
                    if (currentTarget is Aircraft aircraft)
                    {
                        minMiss += 0.14880937f;
                        if (aircraft.Ap._isLarge)
                            minMiss += 0.29761875f;
                    }
                    if (missile._finalDeviationMagnitude < minMiss)
                        missile._finalDeviationMagnitude = minMiss;
                }
            }
            else if (dt > 0f && !lockedOnDecoy)
            {
                if (rec.Stage == TerminalSoftKillStage.SoftKilledWideMiss)
                {
                    if (!missile._isTargetAirborne || isEgManaged)
                    {
                        float rampRate = Mathf.Max(rec.TargetMissOffsetUnity, 2.5f) / 1.4f;
                        rec.CurrentMissOffsetUnity = Mathf.MoveTowards(
                            rec.CurrentMissOffsetUnity,
                            rec.TargetMissOffsetUnity,
                            rampRate * dt);
                    }
                }
                else if (rec.Stage != TerminalSoftKillStage.None)
                {
                    float deadRangeNmi = currentTarget != null
                        ? (currentTarget.transform.position - missile.transform.position).magnitude / TerminalEwMath.UnityPerNmi
                        : float.MaxValue;
                    TerminalSoftKillStage prevStage = rec.Stage;
                    TerminalEwMath.StepInactiveJammerTerminalDecay(
                        ref rec.Stage,
                        ref rec.DeceptionPullLevel,
                        ref rec.CurrentMissOffsetUnity,
                        ref rec.HasCoastFrozenGeoPos,
                        now,
                        rec.LockBreakUntilTime,
                        deadRangeNmi,
                        dt);
                    if (!rec.HasCoastFrozenGeoPos)
                        rec.CoastFrozenPos = Vector3.zero;
                    if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null && prevStage != rec.Stage)
                    {
                        string tgtName = currentTarget != null ? currentTarget.DisplayNameShort : "none";
                        string rngText = currentTarget != null ? $"{deadRangeNmi:F2}nm" : "n/a";
                        if (prevStage == TerminalSoftKillStage.LockBreakCoast)
                        {
                            DynamicEwMod.EwPlugin.Log.LogInfo(
                                $"[DynamicEW] LOCK-BREAK COAST {rec.AmmoName}#{missile.UniqueID} -> {tgtName} target-dead-decay -> {rec.Stage} rng={rngText}");
                        }
                        else if (prevStage == TerminalSoftKillStage.GateWalking && rec.Stage == TerminalSoftKillStage.None)
                        {
                            DynamicEwMod.EwPlugin.Log.LogInfo(
                                $"[DynamicEW] GATE WALK {rec.AmmoName}#{missile.UniqueID} -> {tgtName} target-dead-decay exit rng={rngText}");
                        }
                        rec.LastLoggedStage = rec.Stage;
                        rec.LastAimOffsetLogTime = now;
                    }
                }
            }

            if (isEgManaged)
            {
                if (missile._isTargetAirborne && DM._samOverride == 1)
                {
                    rec.CurrentMissOffsetUnity = 0f;
                    rec.Stage = TerminalSoftKillStage.None;
                }
                else if (!missile._isTargetAirborne && DM._asmOverride == 1)
                {
                    rec.CurrentMissOffsetUnity = 0f;
                    rec.Stage = TerminalSoftKillStage.None;
                }
                return;
            }

            // Vanilla-only DM overrides & AimPointGeoPosition non-downward deviation.
            if (missile._isTargetAirborne)
            {
                if (DM._samOverride == 1)
                {
                    missile._finalDeviationMagnitude = 0f;
                }
                if (currentTarget != null &&
                    missile._deviationVector.y < 0f &&
                    missile._finalDeviationMagnitude < missile._ap._fuzeProximityDistance &&
                    currentTarget.AltitudeOverClutter < missile._ap._fuzeProximityDistance * 2f)
                {
                    missile._deviationVector.y = -missile._deviationVector.y;
                }
            }
            else if (DM._asmOverride == 1)
            {
                missile._finalDeviationMagnitude = 0f;
                rec.CurrentMissOffsetUnity = 0f;
                rec.Stage = TerminalSoftKillStage.None;
            }

            if (missile._appliedDeviationMagnitude > 0.0001f)
            {
                Vector3 vec;
                if (currentTarget is Vessel)
                {
                    EnsureLateralMissDirection(missile, currentTarget, rec);
                    vec = rec.LateralMissDir.sqrMagnitude > 0.001f
                        ? rec.LateralMissDir
                        : new Vector3(missile.transform.right.x, 0f, missile.transform.right.z).normalized;
                }
                else if (currentTarget is LandUnit)
                {
                    vec = new Vector3(missile._deviationVector.x, 0f, missile._deviationVector.z).normalized;
                }
                else
                {
                    vec = (missile.transform.right * missile._deviationVector.x +
                           missile.transform.up * missile._deviationVector.y).normalized;
                }

                missile.AimPointGeoPosition = missile.AimPointGeoPosition.OffsetByGridVector(vec * missile._appliedDeviationMagnitude);
            }
        }

        private static void EnsureLateralMissDirection(Missile missile, ObjectBase target, TerminalMissileRecord rec)
        {
            if (rec.LateralMissDir.sqrMagnitude > 0.25f)
                return;

            Vector3 toTarget = target.transform.position - missile.transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude < 1e-4f)
            {
                Vector3 right = missile.transform.right;
                right.y = 0f;
                rec.LateralMissDir = (right.sqrMagnitude > 1e-4f ? right.normalized : Vector3.right) * rec.MissSideSign;
                return;
            }

            Vector3 fwdH = toTarget.normalized;
            // Pure horizontal perpendicular (y == 0) so fooled anti-ship missiles steer wide port/starboard, never down.
            Vector3 perp = new Vector3(-fwdH.z, 0f, fwdH.x) * rec.MissSideSign;
            rec.LateralMissDir = perp;
        }

        private static void TriggerSoftKillWideMiss(
            Missile missile,
            ObjectBase target,
            SensorSystemECM ecm,
            TerminalMissileRecord rec,
            in MissileEwProfile profile,
            EcmArchitecture arch,
            bool isEgManaged)
        {
            rec.Stage = TerminalSoftKillStage.SoftKilledWideMiss;
            rec.DeceptionProgress = 1.0f;
            rec.DeceptionPullLevel = 1.0f;

            EnsureLateralMissDirection(missile, target, rec);

            float fuzeMeters = missile._ap._fuzeProximityDistance * TerminalEwMath.MetersPerUnity;
            float missMeters = TerminalEwMath.ComputeWideMissOffsetMeters(in profile, arch, missile._isTargetAirborne, fuzeMeters, missile.UniqueID);
            rec.TargetMissOffsetUnity = missMeters / TerminalEwMath.MetersPerUnity;

            if (missile._isTargetAirborne && !isEgManaged)
            {
                missile._interceptionData[target] = false;
                missile._finalDeviationMagnitude = Mathf.Max(missile._finalDeviationMagnitude, rec.TargetMissOffsetUnity);
            }

            if (!rec.SoftKillLogged)
            {
                rec.SoftKillLogged = true;
                EwTerminalState.TotalSoftKillsWideMiss++;
                if (isEgManaged)
                    EwTerminalState.TotalEgHybridSoftKills++;

                if (ecm != null && !missile._defensiveECMsCheckedThisWeapon.Contains(ecm._ecm))
                {
                    missile._defensiveECMsCheckedThisWeapon.Add(ecm._ecm);
                }

                string jamName = ecm != null ? ecm.DisplayName.Value : "DECM";
                string egTag = isEgManaged ? " [EG]" : string.Empty;
                DM.Log(
                    $"<color=yellow>SOFT-KILL (WIDE MISS){egTag}</color>: {missile.FullIDData()} ({profile.Tier}) deceived by {target.getUIDAndName()} {jamName} -> steering {missMeters:0}m wide",
                    DM.EventLogFilters.Jamming);

                if (target.IsPlayerObject && Globals._mainGameViewModel != null)
                {
                    string alertText = Singleton<LanguageResourceHandler>.Instance?.getText("OrderLog", "AttackingWeaponJammed");
                    if (!string.IsNullOrEmpty(alertText))
                    {
                        Vehicle mapVehicle = missile.GetMapVehicle(Globals._playerTaskforce);
                        if (mapVehicle != null)
                        {
                            alertText = alertText.Replace("${TrackInfo}", Singleton<LanguageResourceHandler>.Instance.getText("OrderLog", "TrackInfo") + " ");
                            alertText = alertText.Replace("${TrackId}", mapVehicle.Id.ToString());
                        }
                        else
                        {
                            alertText = alertText.Replace("${TrackInfo}", "");
                            alertText = alertText.Replace("${TrackId}", "???");
                        }
                        alertText = alertText.Replace("${Target}", missile.DisplayNameShort);
                        Globals._mainGameViewModel.RaiseAlert(target, alertText);
                    }
                }

                missile._taskforce?.RecordWeaponJammed(missile);
            }
        }

        // =========================================================================
        // 4. Lightweight Zero-GC Wide-Miss, Gate-Walk & EG Sloppy-HOJ Steering
        //    (Harmony Postfixes run EVEN WHEN ExtendedGuidance prefixes return false!)
        // =========================================================================
        [HarmonyPatch(typeof(Missile), "CalcEstimatedTargetPosition")]
        [HarmonyPostfix]
        private static void CalcEstimatedTargetPositionPostfix(Missile __instance)
        {
            if (!EwConfig.EnableMod || __instance == null)
                return;

            if (!EwTerminalState.IsStrictRfMissile(__instance))
                return;

            if (EwTerminalState.IsAntiRadiationOrDualModeArm(__instance._ap))
                return;

            bool isEgManaged = EgEwBridge.IsMissileManagedByEg(__instance);
            if (__instance._isTargetAirborne && !isEgManaged)
                return;

            Vector3 pos = __instance._currentKnownTargetPosition;
            Vector3 vel = __instance._lastKnownTargetVelocity;
            if (ApplyTerminalAimpointModification(__instance, isEgManaged, ref pos, ref vel))
            {
                __instance._currentKnownTargetPosition = pos;
                __instance._lastKnownTargetVelocity = vel;
            }
        }

        [HarmonyPatch(typeof(SeekerBase), "getEstimatedTargetPosition")]
        [HarmonyPostfix]
        private static void SeekerGetEstimatedTargetPositionPostfix(SeekerBase __instance, ref Vector3 __result)
        {
            if (!EwConfig.EnableMod || __instance == null || RefSeekerAmmo == null)
                return;

            if (!EwTerminalState.IsStrictRfSeeker(__instance))
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile)
                return;

            if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                return;

            bool isEgManaged = EgEwBridge.IsMissileManagedByEg(missile);
            if (missile._isTargetAirborne && !isEgManaged)
                return;

            Vector3 dummyVel = Vector3.zero;
            ApplyTerminalAimpointModification(missile, isEgManaged, ref __result, ref dummyVel);
        }

        private static bool ApplyTerminalAimpointModification(
            Missile missile,
            bool isEgManaged,
            ref Vector3 aimPos,
            ref Vector3 aimVel)
        {
            // Never override a missile that is already seduced onto a chaff/Nulka cloud.
            if (missile._seeker?._lockedOnCountermeasure != null)
                return false;

            if (isEgManaged && EgEwBridge.IsEgMissileTrackingDecoy(missile))
                return false;

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            MissileEwProfile profile = meta != null
                ? meta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            bool hasRecord = EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord rec);

            // (a) Deceptive RGPO/VGPO/Cross-Eye LockBreakCoast, GateWalking & Wide-Miss steering (Vanilla + EG)
            if (EwConfig.EnableTerminalMissileOverhaul && hasRecord && rec.Stage != TerminalSoftKillStage.None)
            {
                ObjectBase target = missile.CurrentTarget;
                float minSafeY = missile._isTargetAirborne ? 0.20f : 0.14f;

                if (rec.Stage == TerminalSoftKillStage.LockBreakCoast)
                {
                    if (GameTime.missionElapsedTime >= rec.LockBreakUntilTime)
                    {
                        rec.HasCoastFrozenGeoPos = false;
                        rec.CoastFrozenPos = Vector3.zero;
                        return false;
                    }
                    if (rec.HasCoastFrozenGeoPos)
                    {
                        aimPos = rec.CoastFrozenGeoPos.ToUnity();
                        aimVel = Vector3.zero;
                        return true;
                    }
                    if (rec.CoastFrozenPos.sqrMagnitude > 0.001f)
                    {
                        aimPos = rec.CoastFrozenPos;
                        aimVel = Vector3.zero;
                        return true;
                    }
                    return false;
                }

                if (rec.Stage == TerminalSoftKillStage.SoftKilledWideMiss)
                {
                    if (rec.HasPassedTarget)
                    {
                        Vector3 fwd = missile.transform.forward;
                        if (!missile._isTargetAirborne) fwd.y = 0f;
                        Vector3 dir = rec.PassedTargetDir.sqrMagnitude > 0.01f
                            ? rec.PassedTargetDir
                            : (fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward);
                        Vector3 flyPast = missile.transform.position + dir * 80f;
                        flyPast.y = Mathf.Max(missile.transform.position.y, missile._isTargetAirborne ? 0.25f : 0.18f);
                        aimPos = flyPast;
                        aimVel = Vector3.zero;
                        return true;
                    }

                    ObjectBase passTarget = target ?? missile.CurrentIntendedTargetObject;
                    if (passTarget != null && (!passTarget.IsDestroyed || (passTarget is Vessel && !passTarget.isSubmerged())))
                    {
                        EnsureLateralMissDirection(missile, passTarget, rec);

                        Vector3 toTarget = passTarget.transform.position - missile.transform.position;
                        Vector3 fwd = missile.transform.forward;
                        if (!missile._isTargetAirborne)
                        {
                            toTarget.y = 0f;
                            fwd.y = 0f;
                        }

                        if (toTarget.sqrMagnitude > 0.01f && fwd.sqrMagnitude > 0.01f && Vector3.Dot(toTarget, fwd) < 0f)
                        {
                            rec.HasPassedTarget = true;
                            rec.PassedTargetDir = fwd.normalized;
                            Vector3 flyPast = missile.transform.position + rec.PassedTargetDir * 80f;
                            flyPast.y = Mathf.Max(missile.transform.position.y, missile._isTargetAirborne ? 0.25f : 0.18f);
                            aimPos = flyPast;
                            aimVel = Vector3.zero;
                            return true;
                        }
                    }

                    if (rec.CurrentMissOffsetUnity > 0.01f && rec.LateralMissDir.sqrMagnitude > 0.001f)
                    {
                        aimPos.x += rec.LateralMissDir.x * rec.CurrentMissOffsetUnity;
                        aimPos.z += rec.LateralMissDir.z * rec.CurrentMissOffsetUnity;
                        aimPos.y = Mathf.Max(aimPos.y, minSafeY);
                        if (missile._isTargetAirborne)
                            aimVel *= 0.25f;
                        return true;
                    }
                    return false;
                }

                if (rec.Stage == TerminalSoftKillStage.GateWalking &&
                    rec.CurrentMissOffsetUnity > 0.0005f &&
                    rec.LateralMissDir.sqrMagnitude > 0.001f &&
                    target != null)
                {
                    float liveRangeNmi = (target.transform.position - missile.transform.position).magnitude / TerminalEwMath.UnityPerNmi;
                    float maxAllowed = TerminalEwMath.ComputeGateWalkOffsetUnity(
                        rec.DeceptionPullLevel, liveRangeNmi, missile._isTargetAirborne);
                    float effOffset = Mathf.Min(rec.CurrentMissOffsetUnity, maxAllowed);
                    if (effOffset > 0.0005f)
                    {
                        aimPos.x += rec.LateralMissDir.x * effOffset;
                        aimPos.z += rec.LateralMissDir.z * effOffset;
                        if (EwConfig.VerboseLogging && DynamicEwMod.EwPlugin.Log != null)
                        {
                            double now = GameTime.missionElapsedTime;
                            if (rec.LastLoggedStage != TerminalSoftKillStage.GateWalking || now - rec.LastAimOffsetLogTime >= 1.0)
                            {
                                DynamicEwMod.EwPlugin.Log.LogInfo(
                                    $"[DynamicEW] GATE WALK {rec.AmmoName}#{missile.UniqueID} -> {target.DisplayNameShort} offset={effOffset * TerminalEwMath.MetersPerUnity:F1}m pull={rec.DeceptionPullLevel:F2} rng={liveRangeNmi:F2}nm");
                                rec.LastLoggedStage = TerminalSoftKillStage.GateWalking;
                                rec.LastAimOffsetLogTime = now;
                            }
                        }
                        return true;
                    }
                }
            }

            // (b) EG Sloppy HOJ Wander (strictly ARH/SARH only, NEVER ARMs or dual-mode ARMs or IR!)
            if (isEgManaged &&
                EwConfig.EnableSloppyHoj &&
                !EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
            {
                if (EgEwBridge.IsEgMissileInHoj(missile))
                {
                    if (!hasRecord)
                    {
                        rec = EwTerminalState.GetOrCreateRecord(missile, in profile);
                    }

                    double now = GameTime.missionElapsedTime;
                    rec.InHojFallback = true;
                    if (now - rec.LastHojTime > 0.01)
                    {
                        rec.LastHojTime = now;
                        EwTerminalState.TotalHojFallbackTicks++;
                    }

                    Vector3 missilePos = missile.transform.position;
                    Vector3 los = aimPos - missilePos;
                    float distUnity = los.magnitude;
                    if (distUnity < 0.05f)
                        return false;

                    float distNmi = distUnity / TerminalEwMath.UnityPerNmi;
                    bool isAir = missile._isTargetAirborne;
                    float errorDeg = TerminalEwMath.ComputeHojAngularErrorDeg(in profile, distNmi, isAir);

                    Vector3 losDir = los / distUnity;
                    Vector3 right = Vector3.Cross(Vector3.up, losDir);
                    if (right.sqrMagnitude < 1e-4f)
                        right = Vector3.right;
                    else
                        right.Normalize();

                    float t = (float)now;
                    float phase = rec.HojPhaseRad;
                    float latFreq = TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(isAir);
                    float lateralWave = Mathf.Sin(t * latFreq + phase);
                    float verticalWave = Mathf.Cos(t * 0.72f + phase * 1.37f);

                    float offsetMag = distUnity * Mathf.Tan(errorDeg * Mathf.Deg2Rad);
                    float maxOffsetUnity = isAir ? 14.0f : 12.0f;
                    if (offsetMag > maxOffsetUnity)
                        offsetMag = maxOffsetUnity;

                    Vector3 displaced = aimPos + right * (offsetMag * lateralWave);
                    if (isAir)
                    {
                        Vector3 upPerp = Vector3.Cross(losDir, right).normalized;
                        displaced += upPerp * (offsetMag * 0.55f * verticalWave);
                        if (displaced.y < 0.20f)
                            displaced.y = 0.20f;
                    }
                    else
                    {
                        displaced.y = Mathf.Max(aimPos.y, 0.16f);
                    }

                    aimPos = displaced;
                    aimVel *= 0.35f;
                    return true;
                }
                else if (hasRecord && rec.InHojFallback)
                {
                    rec.InHojFallback = false;
                }
            }

            return false;
        }

        // =========================================================================
        // 5. Belt-and-suspenders guard against vanilla 3.0 nmi sea-dive in CalculateInterceptAimPoint
        // =========================================================================
        [HarmonyPatch(typeof(Missile), "CalculateInterceptAimPoint")]
        [HarmonyPrefix]
        private static void CalculateInterceptAimPointPrefix(Missile __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableTerminalMissileOverhaul || __instance == null)
                return;

            if (!__instance._isTargetAirborne &&
                __instance._deviationMagnitudeWithJam > 0f &&
                EwTerminalState.IsStrictRfMissile(__instance))
            {
                __instance._deviationMagnitudeWithJam = 0f;
            }
        }
    }
}
