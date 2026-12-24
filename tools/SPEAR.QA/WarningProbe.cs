using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;

namespace SPEAR.QA
{
    internal static class WarningProbe
    {
        internal static object Run(UnitQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "warning report");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type mgr = game?.GetType("DynamicEwMod.State.EwWarningManager", false);
            if (mgr == null)
            {
                return new
                {
                    unitId = unit.UniqueID,
                    unitName = unit.DisplayNameShort ?? string.Empty,
                    highestState = "None",
                    bestTier = string.Empty,
                    bestAngularResolutionDeg = 0f,
                    hasActiveRfReceiver = false,
                    hasActiveMaws = false,
                    mapWedgeCount = 0
                };
            }

            string highestState = "None";
            MethodInfo highestMethod = ProbeHelpers.FindStaticMethod(mgr, "GetHighestSelectedUnitState", 1);
            if (highestMethod != null)
                highestState = highestMethod.Invoke(null, new object[] { unit })?.ToString() ?? "None";

            string bestTier = string.Empty;
            float bestAngRes = 0f;
            bool hasRf = false;
            bool hasMaws = false;

            object statesTable = ProbeHelpers.GetStaticMember(mgr, "_unitStates");
            if (statesTable != null)
            {
                MethodInfo tryGet = statesTable.GetType().GetMethod("TryGetValue", ProbeHelpers.AnyFlags);
                if (tryGet != null)
                {
                    object[] args = { unit, null };
                    if (tryGet.Invoke(statesTable, args) is bool found && found && args[1] != null)
                    {
                        bestTier = ProbeHelpers.GetString(args[1], "BestTier");
                        bestAngRes = ProbeHelpers.GetFloat(args[1], "BestAngularResolutionDeg");
                        hasRf = ProbeHelpers.GetBool(args[1], "HasActiveRfReceiver");
                        hasMaws = ProbeHelpers.GetBool(args[1], "HasActiveMaws");
                    }
                }
            }

            var radarList = new List<object>();
            Type radarSnapType = game.GetType("DynamicEwMod.State.RadarWarningSnapshot", false);
            MethodInfo copyRadar = ProbeHelpers.FindStaticMethod(mgr, "CopyLiveRadarWarnings", 2);
            if (radarSnapType != null && copyRadar != null)
            {
                object into = Activator.CreateInstance(typeof(List<>).MakeGenericType(radarSnapType));
                copyRadar.Invoke(null, new[] { unit, into });
                if (into is IEnumerable enumerable)
                {
                    foreach (object w in enumerable)
                    {
                        string emitterName = (ProbeHelpers.GetMember(w, "SourceRadar") as SensorSystemRadar)?._systemName ?? string.Empty;
                        radarList.Add(new
                        {
                            sourceKind = ProbeHelpers.GetString(w, "SourceKind"),
                            state = ProbeHelpers.GetString(w, "State"),
                            trueDisplayBearingDeg = ProbeHelpers.GetFloat(w, "TrueDisplayBearingDeg"),
                            angularResolutionDeg = ProbeHelpers.GetFloat(w, "AngularResolutionDeg"),
                            band = ProbeHelpers.GetString(w, "Band"),
                            strength = ProbeHelpers.GetFloat(w, "Strength"),
                            reporterName = ProbeHelpers.GetString(w, "ReporterName"),
                            emitterName
                        });
                    }
                }
            }

            var tracklessList = new List<object>();
            Type tracklessSnapType = game.GetType("DynamicEwMod.State.TracklessWarningSnapshot", false);
            MethodInfo copyTrackless = ProbeHelpers.FindStaticMethod(mgr, "CopyLiveTracklessWarnings", 2);
            if (tracklessSnapType != null && copyTrackless != null)
            {
                object into = Activator.CreateInstance(typeof(List<>).MakeGenericType(tracklessSnapType));
                copyTrackless.Invoke(null, new[] { unit, into });
                if (into is IEnumerable enumerable)
                {
                    foreach (object w in enumerable)
                    {
                        tracklessList.Add(new
                        {
                            kind = ProbeHelpers.GetString(w, "SourceKind"),
                            state = ProbeHelpers.GetString(w, "State"),
                            bearingDeg = ProbeHelpers.GetFloat(w, "TrueDisplayBearingDeg"),
                            angularResolutionDeg = ProbeHelpers.GetFloat(w, "HalfErrorDeg") * 2f,
                            label = ProbeHelpers.GetString(w, "Band"),
                            reporterName = ProbeHelpers.GetString(w, "ReporterName")
                        });
                    }
                }
            }

            int wedgeCount = 0;
            float minWedgeWidth = 0f;
            float maxWedgeWidth = 0f;
            Type wedgeSnapType = game.GetType("DynamicEwMod.State.MapWedgeSnapshot", false);
            MethodInfo copyWedges = ProbeHelpers.FindStaticMethod(mgr, "CopyPlayerMapWedges", 3);
            if (wedgeSnapType != null && copyWedges != null)
            {
                object into = Activator.CreateInstance(typeof(List<>).MakeGenericType(wedgeSnapType));
                object[] args = { unit, into, false };
                copyWedges.Invoke(null, args);
                if (into is IEnumerable enumerable)
                {
                    bool first = true;
                    foreach (object w in enumerable)
                    {
                        float width = ProbeHelpers.GetFloat(w, "HalfErrorDeg") * 2f;
                        if (first)
                        {
                            minWedgeWidth = width;
                            maxWedgeWidth = width;
                            first = false;
                        }
                        else
                        {
                            if (width < minWedgeWidth) minWedgeWidth = width;
                            if (width > maxWedgeWidth) maxWedgeWidth = width;
                        }
                        wedgeCount++;
                    }
                }
            }

            bool compact = req == null || req.Compact;
            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameShort ?? string.Empty,
                highestState,
                bestTier,
                bestAngularResolutionDeg = bestAngRes,
                hasActiveRfReceiver = hasRf,
                hasActiveMaws = hasMaws,
                mapWedgeCount = wedgeCount,
                wedgeMinAngularWidthDeg = minWedgeWidth,
                wedgeMaxAngularWidthDeg = maxWedgeWidth,
                radarWarnings = (!compact || radarList.Count > 0) ? radarList : null,
                tracklessWarnings = (!compact || tracklessList.Count > 0) ? tracklessList : null
            };
        }
    }
}
