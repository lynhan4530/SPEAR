#nullable disable
using System;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Compat
{
    internal static class CecEwBridge
    {
        private delegate int ResolveBestDatalinkDelegate(
            ObjectBase shooter,
            ObjectBase consort,
            out int bestS1,
            out int bestS2,
            out bool usedGateway);

        [ThreadStatic]
        private static bool _inBridgeQuery;

        private static Func<ObjectBase, int> _getPlatformDatalinks;
        private static Func<ObjectBase, int> _getPlatformCecTier;
        private static Func<AmmunitionParameters, int> _getMissileCecTier;
        private static Func<ObjectBase, ObjectBase, int> _evaluateInteraction;
        private static ResolveBestDatalinkDelegate _resolveBestDatalinkPair;
        private static Func<ObjectBase, ObjectBase, float, bool> _arePlatformsInDatalinkReachRaw;

        internal static bool IsActive =>
            ModCompat.HasCecMod && _getPlatformDatalinks != null && _evaluateInteraction != null;

        internal static bool HasReachPatch { get; private set; }

        internal static void Initialize(Harmony harmony, ManualLogSource log)
        {
            HasReachPatch = false;
            if (!ModCompat.HasCecMod)
                return;

            if (SPEAR.CEC.CecPlugin.IsLoaded && EwConfig.EnableMod)
            {
                SPEAR.CEC.CecCapability.ExternalRelayEnabledCheck = EwDatalinkRelayManager.IsCommsRelayEnabled;
                SPEAR.CEC.CecCapability.ExternalDirectHopJammedCheck = EwDatalinkManager.IsDirectPeerHopJammed;
                SPEAR.CEC.CecCapability.ExternalRouteLoad = EwDatalinkRelayManager.RouteLoad;
                SPEAR.CEC.CecCapability.ExternalRouteUsed = EwDatalinkRelayManager.RecordOth;
                SPEAR.CEC.CecCapability.ExternalRelayStateInvalidated = EwDatalinkRelayManager.OnExternalStateChanged;
            }

            Type capType = SPEAR.CEC.CecPlugin.IsLoaded ? typeof(SPEAR.CEC.CecCapability) : FindType("CecMod.CecCapability");
            Type platProfType = SPEAR.CEC.CecPlugin.IsLoaded ? typeof(SPEAR.CEC.PlatformProfile) : FindType("CecMod.PlatformProfile");
            Type misProfType = SPEAR.CEC.CecPlugin.IsLoaded ? typeof(SPEAR.CEC.MissileProfile) : FindType("CecMod.MissileProfile");

            if (capType == null || platProfType == null)
            {
                log?.LogWarning("[DynamicEW] CecMod detected but CecCapability/PlatformProfile types were not found.");
                return;
            }

            MethodInfo getPlatProf = AccessTools.Method(capType, "GetPlatformProfile", new[] { typeof(ObjectBase) });
            MethodInfo dlGetter = AccessTools.PropertyGetter(platProfType, "Datalinks");
            MethodInfo tierGetter = AccessTools.PropertyGetter(platProfType, "CecTier");

            if (getPlatProf != null && dlGetter != null)
                _getPlatformDatalinks = BuildChainedIntGetter(typeof(ObjectBase), getPlatProf, dlGetter, "DynamicEw_Cec_GetPlatDatalinks");
            if (getPlatProf != null && tierGetter != null)
                _getPlatformCecTier = BuildChainedIntGetter(typeof(ObjectBase), getPlatProf, tierGetter, "DynamicEw_Cec_GetPlatTier");

            if (misProfType != null)
            {
                MethodInfo getMisProf = AccessTools.Method(capType, "GetMissileProfile", new[] { typeof(AmmunitionParameters) });
                MethodInfo misTierGetter = AccessTools.PropertyGetter(misProfType, "CecTier");
                if (getMisProf != null && misTierGetter != null)
                    _getMissileCecTier = BuildChainedMissileIntGetter(getMisProf, misTierGetter);
            }

            MethodInfo evalMethod = AccessTools.Method(capType, "EvaluateInteraction", new[] { typeof(ObjectBase), typeof(ObjectBase) });
            if (evalMethod != null)
                _evaluateInteraction = BuildEvalInteractionDelegate(evalMethod);

            MethodInfo resolveMethod = AccessTools.Method(capType, "ResolveBestDatalinkPair");
            if (resolveMethod != null)
                _resolveBestDatalinkPair = BuildResolveBestDelegate(resolveMethod);

            MethodInfo reachMethod = AccessTools.Method(capType, "ArePlatformsInDatalinkReach", new[] { typeof(ObjectBase), typeof(ObjectBase), typeof(float) });
            if (reachMethod != null)
            {
                _arePlatformsInDatalinkReachRaw = BuildReachDelegate(reachMethod);
                var postfix = new HarmonyMethod(typeof(CecEwBridge), nameof(ArePlatformsInDatalinkReachPostfix));
                harmony.Patch(reachMethod, postfix: postfix);
                HasReachPatch = true;
            }

            log?.LogInfo($"[DynamicEW] CecEwBridge initialized (Active={IsActive}, Resolve={_resolveBestDatalinkPair != null}, ReachPatch={HasReachPatch}).");
        }

        internal static void Shutdown()
        {
            SPEAR.CEC.CecCapability.ExternalRelayEnabledCheck = null;
            SPEAR.CEC.CecCapability.ExternalDirectHopJammedCheck = null;
            SPEAR.CEC.CecCapability.ExternalRouteLoad = null;
            SPEAR.CEC.CecCapability.ExternalRouteUsed = null;
            SPEAR.CEC.CecCapability.ExternalRelayStateInvalidated = null;
            EwDatalinkRelayManager.Reset();
        }

        internal static bool TryGetPlatformDatalinkInfo(ObjectBase unit, out EwDatalinkFlags flags, out int cecTier)
        {
            flags = EwDatalinkFlags.None;
            cecTier = 3;
            if (!IsActive || unit == null || unit.IsDestroyed)
                return false;

            flags = (EwDatalinkFlags)_getPlatformDatalinks(unit);
            cecTier = _getPlatformCecTier != null ? _getPlatformCecTier(unit) : 3;
            return true;
        }

        internal static int GetMissileCecTier(AmmunitionParameters ap)
        {
            if (!IsActive || ap == null || _getMissileCecTier == null)
                return 3;
            return _getMissileCecTier(ap);
        }

        internal static bool TryResolvePairDatalink(
            ObjectBase a,
            ObjectBase b,
            out EwDatalinkFlags bestLink,
            out EwCecInteractionTier interaction,
            out bool usedGateway)
        {
            bestLink = EwDatalinkFlags.None;
            interaction = EwCecInteractionTier.Incompatible;
            usedGateway = false;

            if (!IsActive || a == null || b == null || a.IsDestroyed || b.IsDestroyed)
                return false;

            if (_resolveBestDatalinkPair != null)
            {
                int tierInt = _resolveBestDatalinkPair(a, b, out int s1, out int s2, out usedGateway);
                interaction = (EwCecInteractionTier)tierInt;
                bestLink = (EwDatalinkFlags)(s1 | s2);
                return true;
            }

            if (_evaluateInteraction != null)
            {
                interaction = (EwCecInteractionTier)_evaluateInteraction(a, b);
                bestLink = (EwDatalinkFlags)_getPlatformDatalinks(a) & (EwDatalinkFlags)_getPlatformDatalinks(b);
                return true;
            }

            return false;
        }

        internal static bool CanShareNetworkTracks(ObjectBase a, ObjectBase b, float distUnity)
        {
            if (a == null || b == null || a.IsDestroyed || b.IsDestroyed)
                return false;
            if (a == b)
                return true;
            if (a._taskforce == null || a._taskforce != b._taskforce)
                return false;

            if (IsActive)
            {
                EwCecInteractionTier tier = (EwCecInteractionTier)_evaluateInteraction(a, b);
                if (tier == EwCecInteractionTier.Incompatible)
                    return false;

                bool inReach = true;
                if (_arePlatformsInDatalinkReachRaw != null)
                {
                    _inBridgeQuery = true;
                    try
                    {
                        inReach = _arePlatformsInDatalinkReachRaw(a, b, distUnity);
                    }
                    finally
                    {
                        _inBridgeQuery = false;
                    }
                }

                if (!inReach)
                    return false;

                if (EwConfig.EnableMod && EwConfig.EnableDatalinkJamming && EwDatalinkManager.IsPeerDatalinkJammed(a, b, distUnity))
                    return false;

                return true;
            }

            // Vanilla fallback without CecMod: same taskforce within LOS/comms range
            bool anyAir = a.IsAirUnit || b.IsAirUnit;
            float maxCapUnity = (anyAir ? 300f : 150f) * EscortAndSurgeMath.UnityPerNmi;
            if (distUnity > maxCapUnity)
                return false;

            if (!(a is Vessel && b is Vessel))
            {
                float horizon = RadarCalculator.getRadarHorizon(
                    Mathf.Max(a.transform.position.y, 0.30f),
                    Mathf.Max(b.transform.position.y, 0.30f),
                    visual: false,
                    0f);
                if (distUnity > horizon)
                    return false;
            }

            if (EwConfig.EnableMod && EwConfig.EnableDatalinkJamming && EwDatalinkManager.IsPeerDatalinkJammed(a, b, distUnity))
                return false;

            return true;
        }

        private static void ArePlatformsInDatalinkReachPostfix(
            ObjectBase p1,
            ObjectBase p2,
            float linkDist,
            ref bool __result)
        {
            if (_inBridgeQuery || !__result)
                return;
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming)
                return;
            if (p1 == null || p2 == null || p1 == p2)
                return;

            _inBridgeQuery = true;
            try
            {
                if (EwDatalinkManager.IsPeerDatalinkJammed(p1, p2, linkDist))
                    __result = false;
            }
            finally
            {
                _inBridgeQuery = false;
            }
        }

        private static Func<ObjectBase, int> BuildChainedIntGetter(
            Type argType,
            MethodInfo getProfile,
            MethodInfo propGetter,
            string dynName)
        {
            try
            {
                var dm = new DynamicMethod(
                    dynName,
                    typeof(int),
                    new[] { argType },
                    typeof(CecEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, getProfile);
                il.Emit(OpCodes.Callvirt, propGetter);
                il.Emit(OpCodes.Ret);
                return (Func<ObjectBase, int>)dm.CreateDelegate(typeof(Func<ObjectBase, int>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<AmmunitionParameters, int> BuildChainedMissileIntGetter(
            MethodInfo getProfile,
            MethodInfo propGetter)
        {
            try
            {
                var dm = new DynamicMethod(
                    "DynamicEw_Cec_GetMissileTier",
                    typeof(int),
                    new[] { typeof(AmmunitionParameters) },
                    typeof(CecEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, getProfile);
                il.Emit(OpCodes.Callvirt, propGetter);
                il.Emit(OpCodes.Ret);
                return (Func<AmmunitionParameters, int>)dm.CreateDelegate(typeof(Func<AmmunitionParameters, int>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<ObjectBase, ObjectBase, int> BuildEvalInteractionDelegate(MethodInfo evalMethod)
        {
            try
            {
                var dm = new DynamicMethod(
                    "DynamicEw_Cec_EvalInteraction",
                    typeof(int),
                    new[] { typeof(ObjectBase), typeof(ObjectBase) },
                    typeof(CecEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, evalMethod);
                il.Emit(OpCodes.Ret);
                return (Func<ObjectBase, ObjectBase, int>)dm.CreateDelegate(typeof(Func<ObjectBase, ObjectBase, int>));
            }
            catch
            {
                return null;
            }
        }

        private static ResolveBestDatalinkDelegate BuildResolveBestDelegate(MethodInfo resolveMethod)
        {
            try
            {
                var dm = new DynamicMethod(
                    "DynamicEw_Cec_ResolveBest",
                    typeof(int),
                    new[] { typeof(ObjectBase), typeof(ObjectBase), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(bool).MakeByRefType() },
                    typeof(CecEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldarg_3);
                il.Emit(OpCodes.Ldarg_S, (byte)4);
                il.Emit(OpCodes.Call, resolveMethod);
                il.Emit(OpCodes.Ret);
                return (ResolveBestDatalinkDelegate)dm.CreateDelegate(typeof(ResolveBestDatalinkDelegate));
            }
            catch
            {
                return null;
            }
        }

        private static Func<ObjectBase, ObjectBase, float, bool> BuildReachDelegate(MethodInfo reachMethod)
        {
            try
            {
                var dm = new DynamicMethod(
                    "DynamicEw_Cec_ReachRaw",
                    typeof(bool),
                    new[] { typeof(ObjectBase), typeof(ObjectBase), typeof(float) },
                    typeof(CecEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Call, reachMethod);
                il.Emit(OpCodes.Ret);
                return (Func<ObjectBase, ObjectBase, float, bool>)dm.CreateDelegate(typeof(Func<ObjectBase, ObjectBase, float, bool>));
            }
            catch
            {
                return null;
            }
        }

        private static Type FindType(string fullName)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(fullName, throwOnError: false);
                if (t != null)
                    return t;
            }
            return null;
        }
    }
}
