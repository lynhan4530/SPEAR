using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using SeaPower;

namespace SPEAR.QA
{
    internal static class CicProbe
    {
        internal static object Run(UnitQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "CIC report");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            if (game == null)
            {
                return new
                {
                    unitId = unit.UniqueID,
                    unitName = unit.DisplayNameShort ?? string.Empty,
                    cicActive = false,
                    datalinkText = string.Empty,
                    effectiveTier = string.Empty,
                    canBroadcast = false,
                    oodaMode = GetOodaMode(unit),
                    surfaceActiveCount = 0,
                    surfaceQueuedCount = 0
                };
            }

            Type cicPlugin = game.GetType("SPEAR.CIC.CicPlugin", false);
            bool cicActive = ProbeHelpers.GetStaticBool(cicPlugin, "IsActive");

            string effectiveTier = string.Empty;
            bool canBroadcast = false;
            string role = string.Empty;
            Type resolver = game.GetType("SPEAR.CIC.CicDatalinkResolver", false);
            MethodInfo resolveMethod = ProbeHelpers.FindStaticMethod(resolver, "Resolve", 1);
            if (resolveMethod != null)
            {
                object decision = resolveMethod.Invoke(null, new object[] { unit });
                if (decision != null)
                {
                    effectiveTier = ProbeHelpers.GetString(decision, "ReactionTier");
                    canBroadcast = ProbeHelpers.GetBool(decision, "CanSend");
                    role = ProbeHelpers.GetString(decision, "Role");
                }
            }

            int surfaceActive = 0;
            int surfaceQueued = 0;
            List<string> activeCards = null;
            List<string> queuedCards = null;
            Type surfaceLane = game.GetType("SPEAR.CIC.CicSurfaceOrientLane", false);
            Type entryType = surfaceLane?.GetNestedType("SurfaceBoardEntry", ProbeHelpers.AnyFlags);
            MethodInfo copyBoard = ProbeHelpers.FindStaticMethod(surfaceLane, "CopyBoardEntries", 3);
            if (entryType != null && copyBoard != null)
            {
                Type listType = typeof(List<>).MakeGenericType(entryType);
                object activeList = Activator.CreateInstance(listType);
                object queuedList = Activator.CreateInstance(listType);
                copyBoard.Invoke(null, new[] { unit, activeList, queuedList });

                activeCards = ExtractCardNames(activeList);
                queuedCards = ExtractCardNames(queuedList);
                surfaceActive = activeCards.Count;
                surfaceQueued = queuedCards.Count;
            }

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(role))
                sb.Append("Tier ").Append(effectiveTier).Append(" (").Append(role).Append(')');

            // Mirror live CEC status tags directly without requiring the Engagement Board to be open.
            Type cecPlugin = game.GetType("SPEAR.CEC.CecPlugin", false);
            if (ProbeHelpers.GetStaticBool(cecPlugin, "IsLoaded"))
            {
                Type cecSim = game.GetType("SPEAR.CEC.CecModuleSimulation", false);
                MethodInfo getState = ProbeHelpers.FindStaticMethod(cecSim, "GetState", 1);
                if (getState != null)
                {
                    object cecState = getState.Invoke(null, new object[] { unit });
                    if (cecState != null)
                    {
                        bool offline = ProbeHelpers.GetBool(cecState, "Offline");
                        bool reduced = ProbeHelpers.GetBool(cecState, "Reduced");
                        if (offline)
                            sb.Append(sb.Length > 0 ? " " : "").Append("[CEC Offline]");
                        else if (reduced)
                            sb.Append(sb.Length > 0 ? " " : "").Append("[CEC Reduced]");
                    }
                }
            }

            // Mirror live EW C2 attack status directly.
            Type c2Mgr = game.GetType("DynamicEwMod.State.EwC2AttackManager", false);
            MethodInfo tryGetVictim = ProbeHelpers.FindStaticMethod(c2Mgr, "TryGetVictimState", 2);
            if (tryGetVictim != null)
            {
                object[] args = { unit, null };
                if (tryGetVictim.Invoke(null, args) is bool affected && affected && args[1] != null)
                {
                    float load = ProbeHelpers.GetFloat(args[1], "C2Load");
                    string label = load >= 0.7f ? "Heavy" : (load >= 0.35f ? "Moderate" : "Light");
                    sb.Append(sb.Length > 0 ? " " : "").Append($"[EW C2 {label} {load * 100f:F0}%]");
                }
            }

            sb.Append(sb.Length > 0 ? " | " : "").Append($"Surface: {surfaceActive} eval, {surfaceQueued} queued");

            string orientTimeText = string.Empty;
            try
            {
                object unitStatus = Globals._mainGameViewModel?.UnitStatus;
                if (unitStatus != null)
                {
                    object board = ProbeHelpers.GetMember(unitStatus, "_engagementBoard");
                    if (board != null)
                        orientTimeText = ProbeHelpers.GetString(board, "OrientTimeText");
                }
            }
            catch
            {
            }

            bool compact = req == null || req.Compact;
            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameShort ?? string.Empty,
                cicActive,
                datalinkText = sb.ToString(),
                effectiveTier,
                canBroadcast,
                oodaMode = GetOodaMode(unit),
                orientTimeText,
                surfaceActiveCount = surfaceActive,
                surfaceQueuedCount = surfaceQueued,
                activeSurfaceCards = (!compact || (activeCards != null && activeCards.Count > 0)) ? activeCards : null,
                queuedSurfaceCards = (!compact || (queuedCards != null && queuedCards.Count > 0)) ? queuedCards : null
            };
        }

        private static List<string> ExtractCardNames(object listObj)
        {
            var names = new List<string>();
            if (!(listObj is IEnumerable enumerable))
                return names;

            foreach (object entry in enumerable)
            {
                if (ProbeHelpers.GetMember(entry, "Target") is ObjectBase target)
                    names.Add(target.DisplayNameShort ?? target.name ?? string.Empty);
            }
            return names;
        }

        private static string GetOodaMode(ObjectBase unit)
        {
            if (!Singleton<OptionsManager>.InstanceExists())
                return string.Empty;
            return unit.IsPlayerObject
                ? Singleton<OptionsManager>.Instance.PlayerOodaLoop.ToString()
                : Singleton<OptionsManager>.Instance.HostileOodaLoop.ToString();
        }
    }
}
