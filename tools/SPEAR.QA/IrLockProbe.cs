using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace SPEAR.QA
{
    internal static class IrLockProbe
    {
        private const float UnityToNm = 0.036285132f;
        private const float NmToUnity = 27.559496f;
        private const float UnityToMeters = 67.20007f;
        private const float UnityToFeet = 220.47266f;
        private static readonly float[] AspectAnglesDeg = { 0f, 30f, 60f, 90f, 120f, 150f, 180f };

        internal static object Run()
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            if (game == null)
                return new { ok = false, error = "SPEAR.Game assembly not loaded" };

            Type irCfgType = game.GetType("DynamicIrMod.DynamicIrConfig", false);
            Type thermalEngineType = game.GetType("DynamicIrMod.Thermal.TargetThermalEngine", false);
            Type profileCatType = game.GetType("DynamicIrMod.Thermal.ThermalProfileCatalog", false);
            Type thermalMathType = game.GetType("DynamicIrMod.Thermal.ThermalPhysicsMath", false);
            Type irOverlayType = game.GetType("DynamicIrMod.UI.DynamicIrOverlay", false);
            Type irPropPatchType = game.GetType("SPEAR.Seeker.Patches.IrSeekerPropagationPatch", false);
            Type irUiPatchType = game.GetType("SPEAR.Seeker.Patches.IrLockRangeUiPatch", false);
            Type irMathType = game.GetType("SPEAR.Core.IrSeekerPhysicsMath", false);
            Type seekerStateType = game.GetType("SPEAR.Seeker.State.SeekerStateManager", false);
            Type seekerPluginType = game.GetType("SPEAR.Seeker.SeekerPlugin", false);
            Type uncagedType = game.GetType("SPEAR.Seeker.Patches.IrUncagedLaunchPatch", false);

            MethodInfo evalTarget = thermalEngineType?.GetMethod("EvaluateTarget", ProbeHelpers.AnyFlags);
            MethodInfo resolveThrustPct = FindStaticMethodByParamCount(thermalEngineType, "ResolveAircraftThrustPercent", 1);
            MethodInfo resolveLiveLoad = FindStaticMethodByParamCount(thermalEngineType, "ResolveAircraftLiveThrustLoad", 1);
            MethodInfo resolveIsAb = FindStaticMethodByParamCount(thermalEngineType, "IsAircraftAfterburner", 2);
            MethodInfo getUnitProf = profileCatType?.GetMethod("GetOrCreateUnitProfile", ProbeHelpers.AnyFlags);
            MethodInfo getSeekerProf = profileCatType?.GetMethod("GetOrCreateSeekerProfile", ProbeHelpers.AnyFlags);
            MethodInfo resolveCoreSeekerProf = seekerStateType?.GetMethod("ResolveIrProfile", ProbeHelpers.AnyFlags);
            MethodInfo computeAirRange = FindStaticMethodByParamCount(irPropPatchType, "ComputeCalibratedAirSeekerRangeUnity", 3);
            MethodInfo computeAirRangeWithFlags = FindStaticMethodByParamCount(irPropPatchType, "ComputeCalibratedAirSeekerRangeUnity", 5);
            MethodInfo formatIrLockSummary = irMathType?.GetMethod("FormatIrLockSummary", ProbeHelpers.AnyFlags);
            MethodInfo getWeaponSeekerLimit = typeof(ObjectBase).GetMethod("GetWeaponSeekerLimit", ProbeHelpers.AnyFlags);
            Type attackingStateType = typeof(ObjectBase).Assembly.GetType("SeapowerUI.ViewModels.AttackingState", false);
            MethodInfo updateDisplayedRange = attackingStateType?.GetMethod("UpdateDisplayedRange", ProbeHelpers.AnyFlags);
            var uiPatchInfo = updateDisplayedRange != null ? HarmonyLib.Harmony.GetPatchInfo(updateDisplayedRange) : null;
            bool irUiPatchInstalled = false;
            if (uiPatchInfo != null && uiPatchInfo.Postfixes != null)
            {
                for (int i = 0; i < uiPatchInfo.Postfixes.Count; i++)
                {
                    if (uiPatchInfo.Postfixes[i].owner != null && uiPatchInfo.Postfixes[i].owner.Contains("spear.seapower.seeker"))
                    {
                        irUiPatchInstalled = true;
                        break;
                    }
                }
            }
            PropertyInfo enableDynIrProp = irCfgType?.GetProperty("EnableDynamicIR", ProbeHelpers.AnyFlags);
            PropertyInfo enableSynergyProp = irCfgType?.GetProperty("EnableSeekerSynergy", ProbeHelpers.AnyFlags);
            PropertyInfo enableEnvProp = irCfgType?.GetProperty("EnableEnvironmentalEffects", ProbeHelpers.AnyFlags);

            object refAim9m = ProbeHelpers.GetStaticMember(irOverlayType, "_refAim9m");
            object overlayRefAim9m = refAim9m == null ? null : new
            {
                mwirWeight = ProbeHelpers.GetFloat(refAim9m, "MwirWeight"),
                lwirWeight = ProbeHelpers.GetFloat(refAim9m, "LwirWeight"),
                backgroundRejection = ProbeHelpers.GetFloat(refAim9m, "BackgroundRejection")
            };

            bool origDynIr = enableDynIrProp != null && (bool)enableDynIrProp.GetValue(null);
            bool origSynergy = enableSynergyProp != null && (bool)enableSynergyProp.GetValue(null);
            bool origEnv = enableEnvProp != null && (bool)enableEnvProp.GetValue(null);

            var aircraft = new List<Aircraft>();
            var allObjects = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (allObjects != null)
            {
                for (int i = 0; i < allObjects.Count; i++)
                {
                    if (allObjects[i] is Aircraft ac && !ac.IsDestroyed)
                        aircraft.Add(ac);
                }
            }

            var unitSummaries = new List<object>();
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft ac = aircraft[i];
                var mc = ac.Motioncontroller;
                float altUnity = ac.transform.position.y;
                float altM = Mathf.Max(0f, altUnity * UnityToMeters);
                float speedMps = ac.UnityVelocityVector.magnitude * UnityToMeters;
                float a = Mathf.Max(280f, Atmosphere.SpeedOfSound(Mathf.Min(altM, 32000f)));
                object prof = getUnitProf?.Invoke(null, new object[] { ac });

                float apThrustLapse = ac.Ap != null ? ac.Ap.ThrustLapse(Mathf.Min(altM, 30000f)) : -1f;
                float slDensity = Atmosphere.Density(0f);
                float densityRatio = slDensity > 0f ? Atmosphere.Density(Mathf.Min(altM, 30000f)) / slDensity : -1f;
                float spearLiveLoad = resolveLiveLoad != null ? (float)resolveLiveLoad.Invoke(null, new object[] { ac }) : -1f;
                float spearResolvedThrustPct = resolveThrustPct != null ? (float)resolveThrustPct.Invoke(null, new object[] { ac }) : -1f;
                bool spearIsAb = resolveIsAb != null && prof != null && (bool)resolveIsAb.Invoke(null, new object[] { ac, prof });

                var missiles = new List<object>();
                if (ac._obp?._hardpointWeapons != null)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var ws in ac._obp._hardpointWeapons)
                    {
                        if (ws == null) continue;
                        var loaded = ProbeHelpers.GetMember(ws, "_loadedAmmunition") as IDictionary;
                        if (loaded == null) continue;
                        foreach (DictionaryEntry entry in loaded)
                        {
                            var ammo = entry.Key as Ammunition;
                            var ap = ammo?._ap;
                            if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                            string id = ap._ammunitionFileName ?? "?";
                            if (!seen.Add(id)) continue;

                            object irSeekerProf = getSeekerProf?.Invoke(null, new object[] { ap });
                            object coreSeekerProf = resolveCoreSeekerProf?.Invoke(null, new object[] { ap });
                            missiles.Add(new
                            {
                                id,
                                guidance = ap._guidanceType.ToString(),
                                isRearAspectOnly = ap._isRearAspectOnly,
                                antiChaffBonus = ap._antiChaffBonus,
                                seekerPassiveRangeNm = ap._seekerPassiveRange * UnityToNm,
                                maxLaunchRangeNm = ap._maxLaunchRangeInMiles,
                                overlayMwir = irSeekerProf != null ? ProbeHelpers.GetFloat(irSeekerProf, "MwirWeight") : -1f,
                                overlayLwir = irSeekerProf != null ? ProbeHelpers.GetFloat(irSeekerProf, "LwirWeight") : -1f,
                                overlayBgRej = irSeekerProf != null ? ProbeHelpers.GetFloat(irSeekerProf, "BackgroundRejection") : -1f,
                                combatMwir = coreSeekerProf != null ? ProbeHelpers.GetFloat(coreSeekerProf, "MwirWeight") : -1f,
                                combatLwir = coreSeekerProf != null ? ProbeHelpers.GetFloat(coreSeekerProf, "LwirWeight") : -1f,
                                combatBgRej = coreSeekerProf != null ? ProbeHelpers.GetFloat(coreSeekerProf, "BackgroundRejection") : -1f
                            });
                        }
                    }
                }

                unitSummaries.Add(new
                {
                    uid = ac.UniqueID,
                    iniName = ac._obp?._objectIniName ?? "",
                    displayName = ac.Name?.Value ?? ac.name,
                    engineOn = ac.engineOn,
                    telegraphZeroIdx = ac._telegraph,
                    velocityKt = ac._velocityInKnots,
                    unityVelMag = ac.UnityVelocityVector.magnitude,
                    speedMps,
                    mach = speedMps / a,
                    altFt = altUnity * UnityToFeet,
                    engineCount = ac.Ap != null ? ac.Ap._engineCount : 0,
                    engineType = ac.Ap != null ? ac.Ap._engineType.ToString() : "",
                    maxDryThrustN = ac.Ap != null ? ac.Ap._maxDryThrust : 0f,
                    maxWetThrustN = ac.Ap != null ? ac.Ap._maxWetThrust : 0f,
                    hasAfterburner = ac.Ap != null && ac.Ap._hasAfterburner,
                    densityRatio,
                    apThrustLapse,
                    mcThrustForceN = mc != null ? mc.ThrustForce : -1f,
                    mcThrustPercent = mc != null ? mc.ThrustPercent : -1f,
                    mcAfterburnerEnabled = mc != null && mc.AfterburnerEnabled,
                    oldBlanketLiveLoad = (mc != null && densityRatio > 0f) ? mc.ThrustPercent / Mathf.Clamp(densityRatio, 0.12f, 1f) : -1f,
                    spearLiveLoad,
                    spearResolvedThrustPct,
                    spearIsAb,
                    vidRangeNm = ac._sensorData != null ? ac._sensorData.VisualIdentificationRange * UnityToNm : -1f,
                    profileEngineScale = prof != null ? ProbeHelpers.GetFloat(prof, "EngineScale") : -1f,
                    profileSizeFactor = prof != null ? ProbeHelpers.GetFloat(prof, "SizeFactor") : -1f,
                    profileWetDryRatio = prof != null ? ProbeHelpers.GetFloat(prof, "WetDryRatio") : -1f,
                    profileHasAb = prof != null && ProbeHelpers.GetBool(prof, "HasAfterburner"),
                    profileTier = prof != null ? ProbeHelpers.GetString(prof, "StealthTier") : "",
                    missiles
                });
            }

            MethodInfo overlayComputeRange = null;
            if (thermalMathType != null)
            {
                var methods = thermalMathType.GetMethods(ProbeHelpers.AnyFlags);
                for (int i = 0; i < methods.Length; i++)
                {
                    if (methods[i].Name == "ComputeIrSeekerRangeNM" && methods[i].GetParameters().Length == 10)
                    {
                        overlayComputeRange = methods[i];
                        break;
                    }
                }
            }

            var pairs = new List<object>();
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft shooter = aircraft[i];
                for (int j = 0; j < aircraft.Count; j++)
                {
                    if (i == j) continue;
                    Aircraft target = aircraft[j];
                    var irAmmos = FindIrMissiles(shooter);
                    foreach (Ammunition ammo in irAmmos)
                    {
                        var ap = ammo._ap;
                        Vector3 shooterPos = shooter.transform.position;
                        Vector3 targetPos = target.transform.position;
                        float liveDistNm = Vector3.Distance(shooterPos, targetPos) * UnityToNm;
                        float liveAspectDeg = Utils.GetShotAspect(shooterPos, target);
                        if (liveAspectDeg > 180f) liveAspectDeg = 360f - liveAspectDeg;

                        float liveSpearLimitNm = -1f;
                        float liveVanillaLimitNm = -1f;
                        string uiPreviewText = "";
                        bool uiPreviewInLock = false;
                        try
                        {
                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, true);
                            if (getWeaponSeekerLimit != null)
                            {
                                liveSpearLimitNm = (float)getWeaponSeekerLimit.Invoke(
                                    shooter,
                                    new object[] { target, ammo, AmmunitionParameters.GuidanceType.IRHoming }) * UnityToNm;
                            }
                            if (computeAirRangeWithFlags != null && formatIrLockSummary != null)
                            {
                                object[] fArgs = { ap, shooterPos, target, null, 0f };
                                float effU = (float)computeAirRangeWithFlags.Invoke(null, fArgs);
                                object[] fmtArgs = { effU * UnityToNm, ap._seekerPassiveRange * UnityToNm, liveDistNm, fArgs[4], fArgs[3], false };
                                uiPreviewText = formatIrLockSummary.Invoke(null, fmtArgs) as string ?? "";
                                uiPreviewInLock = (bool)fmtArgs[5];
                            }

                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, false);
                            float vanillaScale = SensorUtils.CalculateIRScalingFactor(target, shooterPos);
                            liveVanillaLimitNm = ap._seekerPassiveRange * vanillaScale * UnityToNm;
                        }
                        finally
                        {
                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, origDynIr);
                        }

                        var sweep = new List<object>();
                        Vector3 tgtFwd = target.transform.forward;
                        tgtFwd.y = 0f;
                        if (tgtFwd.sqrMagnitude < 1e-5f) tgtFwd = Vector3.forward;
                        tgtFwd.Normalize();
                        Vector3 tgtRight = Vector3.Cross(Vector3.up, tgtFwd).normalized;
                        object irSeekerProf = getSeekerProf?.Invoke(null, new object[] { ap });

                        for (int k = 0; k < AspectAnglesDeg.Length; k++)
                        {
                            float asp = AspectAnglesDeg[k];
                            float rad = asp * Mathf.Deg2Rad;
                            Vector3 dir = tgtFwd * Mathf.Cos(rad) + tgtRight * Mathf.Sin(rad);
                            Vector3 obsPos = targetPos + dir * (5f * NmToUnity);
                            float actualAsp = Utils.GetShotAspect(obsPos, target);
                            if (actualAsp > 180f) actualAsp = 360f - actualAsp;

                            float spearNm = -1f;
                            float overlayNm = -1f;
                            float mwir = -1f;
                            float lwir = -1f;
                            float spearScale = -1f;
                            float vanillaScale = -1f;
                            float vanillaNm = -1f;
                            try
                            {
                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, true);
                                if (computeAirRange != null)
                                    spearNm = (float)computeAirRange.Invoke(null, new object[] { ap, obsPos, target }) * UnityToNm;
                                if (evalTarget != null)
                                {
                                    object bd = evalTarget.Invoke(null, new object[] { target, obsPos });
                                    if (bd != null)
                                    {
                                        mwir = ProbeHelpers.GetFloat(bd, "MwirIntensity");
                                        lwir = ProbeHelpers.GetFloat(bd, "LwirIntensity");
                                        spearScale = ProbeHelpers.GetFloat(bd, "SeekerScaling");
                                        if (overlayComputeRange != null && irSeekerProf != null)
                                        {
                                            float obsAltM = Mathf.Max(0f, obsPos.y * UnityToMeters);
                                            float tgtAltM = Mathf.Max(0f, targetPos.y * UnityToMeters);
                                            float baseNm = ap._seekerPassiveRange * UnityToNm;
                                            float maxNm = ap._maxLaunchRangeInMiles > 0f ? ap._maxLaunchRangeInMiles : baseNm * 2f;
                                            float slantM = (targetPos - obsPos).magnitude * UnityToMeters;
                                            overlayNm = (float)overlayComputeRange.Invoke(null, new object[]
                                            {
                                                irSeekerProf, bd, baseNm, maxNm, obsAltM, tgtAltM, slantM, 0.85f, -1f, false
                                            });
                                        }
                                    }
                                }

                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, false);
                                vanillaScale = SensorUtils.CalculateIRScalingFactor(target, obsPos);
                                vanillaNm = ap._seekerPassiveRange * vanillaScale * UnityToNm;
                            }
                            finally
                            {
                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, origDynIr);
                            }

                            sweep.Add(new
                            {
                                requestedAspectDeg = asp,
                                actualAspectDeg = actualAsp,
                                vanillaDefaultNm = vanillaNm,
                                vanillaDefaultScale = vanillaScale,
                                spearNm,
                                overlayParityNm = overlayNm,
                                spearMwir = mwir,
                                spearLwir = lwir,
                                spearSeekerScaling = spearScale
                            });
                        }

                        pairs.Add(new
                        {
                            shooter = shooter._obp?._objectIniName ?? shooter.name,
                            target = target._obp?._objectIniName ?? target.name,
                            ammo = ap._ammunitionFileName ?? "?",
                            baseSeekerNm = ap._seekerPassiveRange * UnityToNm,
                            maxLaunchNm = ap._maxLaunchRangeInMiles,
                            liveDistNm,
                            liveAspectDeg,
                            liveSpearLimitNm,
                            liveVanillaLimitNm,
                            uiPreviewText,
                            uiPreviewInLock,
                            sweep
                        });
                    }
                }
            }

            return new
            {
                ok = true,
                branch = "default",
                missionTime = GameTime.missionElapsedTime,
                envClouds = Singleton<SeaPower.Environment>.Instance?.CloudsCoverage ?? "",
                envSunlight = Singleton<DynamicSky>.Instance != null ? Singleton<DynamicSky>.Instance.getSunlightIntensity() : -1f,
                enableDynamicIR = origDynIr,
                enableSeekerSynergy = origSynergy,
                enableEnvironmentalEffects = origEnv,
                seekerActive = seekerPluginType != null && ProbeHelpers.GetStaticBool(seekerPluginType, "IsActive"),
                seekerYieldIrHooks = seekerPluginType != null && ProbeHelpers.GetStaticBool(seekerPluginType, "YieldIrHooks"),
                uncagedBypassCount = uncagedType != null ? ProbeHelpers.GetStaticInt(uncagedType, "BypassCount") : -1,
                uncagedPassthroughCount = uncagedType != null ? ProbeHelpers.GetStaticInt(uncagedType, "PassthroughCount") : -1,
                uncagedLastGate = uncagedType != null ? ProbeHelpers.GetStaticMember(uncagedType, "LastGateSummary")?.ToString() : "",
                irUiPatchInstalled,
                irUiHoverCount = irUiPatchType != null ? ProbeHelpers.GetStaticInt(irUiPatchType, "HoverUpdateCount") : -1,
                irUiLastLine = irUiPatchType != null ? ProbeHelpers.GetStaticMember(irUiPatchType, "LastFormattedLine")?.ToString() : "",
                overlayRefAim9m,
                units = unitSummaries,
                pairs
            };
        }

        internal static object SetTelegraph(SetTelegraphPayload payload)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(payload.UnitId, payload.UnitName, "target");
            if (!(unit is Aircraft ac))
                throw new InvalidOperationException($"Unit '{unit.name}' is not an Aircraft.");
            // Aircraft.setTelegraph is 1-indexed (1=Landing, 2=Loiter, 3=Cruise, 4=MaxDry, 5=Afterburner)
            int oneIndexed = Mathf.Clamp(payload.TelegraphZeroIdx + 1, 1, 5);
            ac.setTelegraph(oneIndexed);
            return new
            {
                ok = true,
                unit = ac._obp?._objectIniName ?? ac.name,
                requestedZeroIdx = payload.TelegraphZeroIdx,
                actualZeroIdx = ac._telegraph
            };
        }

        private static MethodInfo FindStaticMethodByParamCount(Type type, string name, int paramCount)
        {
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(ProbeHelpers.AnyFlags);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name && methods[i].GetParameters().Length == paramCount)
                    return methods[i];
            }
            return null;
        }

        private static List<Ammunition> FindIrMissiles(Aircraft shooter)
        {
            var list = new List<Ammunition>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (shooter?._obp?._hardpointWeapons == null) return list;

            foreach (var ws in shooter._obp._hardpointWeapons)
            {
                if (ws == null) continue;
                var loaded = ProbeHelpers.GetMember(ws, "_loadedAmmunition") as IDictionary;
                if (loaded == null) continue;
                foreach (DictionaryEntry entry in loaded)
                {
                    var ammo = entry.Key as Ammunition;
                    var ap = ammo?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                    if (ap._guidanceType != AmmunitionParameters.GuidanceType.IRHoming) continue;
                    string id = ap._ammunitionFileName ?? "";
                    if (seen.Add(id))
                        list.Add(ammo);
                }
            }
            return list;
        }
    }

    internal sealed class SetTelegraphPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public int TelegraphZeroIdx { get; set; }
    }
}
