#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Compat
{
    /// <summary>
    /// Zero-GC interoperability bridge for Dynamic Campaign Mod (DCM) and its
    /// BattleSession-based forks (Pacific 2027 and NinesixEngine).
    /// Yields jammer movement, racetrack ownership, and ON/OFF/aim control on
    /// DCM-managed jammers while keeping SPEAR EW physics, band focus, surge,
    /// C2 Attack, and passive ESM/ELINT active.
    /// </summary>
    internal static class DcmEwBridge
    {
        private sealed class DcmEngineBinding
        {
            public string Label;
            public string TypeName;
            public Func<bool> GetActive;
            public Func<ObjectBase, bool> OwnsJammer;
            public HashSet<ObjectBase> JamOn;
            public IDictionary AlliedJams;
            public bool Bound;
            public bool Faulted;
        }

        private static readonly DcmEngineBinding[] Engines =
        {
            new DcmEngineBinding
            {
                Label = "DCM",
                TypeName = "DynamicCampaignMod.Game.Battle.BattleSession"
            },
            new DcmEngineBinding
            {
                Label = "Pacific 2027",
                TypeName = "DynamicCampaignModFork.Game.Battle.BattleSession"
            },
            new DcmEngineBinding
            {
                Label = "Ninesix",
                TypeName = "NinesixEngine.Game.Battle.BattleSession"
            }
        };

        private static ManualLogSource _log;
        private static volatile bool _assembliesDirty = true;
        private static bool _subscribedAssemblyLoad;
        private static int _boundCount;

        internal static bool HasAnyEngineBound => _boundCount > 0;
        internal static int TotalPositioningYields { get; private set; }
        internal static int TotalRacetrackYields { get; private set; }
        internal static int TotalShotCallerYields { get; private set; }
        internal static int TotalAlliedSplitGuards { get; private set; }

        internal static int TotalYields =>
            TotalPositioningYields + TotalRacetrackYields + TotalShotCallerYields + TotalAlliedSplitGuards;

        internal static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (!_subscribedAssemblyLoad)
            {
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoaded;
                _subscribedAssemblyLoad = true;
            }
            _assembliesDirty = true;
            TryBindLoadedEngines();
        }

        internal static void ResetMission()
        {
            TotalPositioningYields = 0;
            TotalRacetrackYields = 0;
            TotalShotCallerYields = 0;
            TotalAlliedSplitGuards = 0;
            // Re-scan once per mission load in case a DCM assembly loaded after SPEAR.
            if (_boundCount < Engines.Length)
            {
                _assembliesDirty = true;
                TryBindLoadedEngines();
            }
        }

        internal static void Shutdown()
        {
            if (_subscribedAssemblyLoad)
            {
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoaded;
                _subscribedAssemblyLoad = false;
            }
            for (int i = 0; i < Engines.Length; i++)
            {
                Engines[i].GetActive = null;
                Engines[i].OwnsJammer = null;
                Engines[i].JamOn = null;
                Engines[i].AlliedJams = null;
                Engines[i].Bound = false;
                Engines[i].Faulted = false;
            }
            _boundCount = 0;
            _assembliesDirty = false;
            TotalPositioningYields = 0;
            TotalRacetrackYields = 0;
            TotalShotCallerYields = 0;
            TotalAlliedSplitGuards = 0;
        }

        private static void OnAssemblyLoaded(object sender, AssemblyLoadEventArgs args)
        {
            if (_boundCount < Engines.Length)
                _assembliesDirty = true;
        }

        internal static bool TryGetActiveEngineLabel(out string label)
        {
            EnsureBoundIfAssembliesChanged();
            label = null;
            if (_boundCount == 0)
                return false;

            for (int i = 0; i < Engines.Length; i++)
            {
                DcmEngineBinding engine = Engines[i];
                if (!engine.Bound || engine.Faulted)
                    continue;

                if (QueryActiveSafe(engine))
                {
                    label = engine.Label;
                    return true;
                }
            }
            return false;
        }

        internal static string GetDiagnosticsSummary()
        {
            EnsureBoundIfAssembliesChanged();
            if (_boundCount == 0)
                return "Not Installed";
            if (!EwConfig.YieldJammerControlToDcm)
                return "Yield Off";

            if (TryGetActiveEngineLabel(out string label))
                return $"Active ({label}, yields={TotalYields})";

            return "Standby";
        }

        internal static bool ShouldYieldPositioning(ObjectBase unit, bool count = false)
        {
            if (unit == null || !EwConfig.YieldJammerControlToDcm)
                return false;

            if (!TryQueryUnitFlags(unit, out bool active, out DcmJammerControlFlags flags))
                return false;

            if (!DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(true, active, flags))
                return false;

            if (count)
                TotalPositioningYields++;
            return true;
        }

        internal static bool ShouldYieldRacetrack(ObjectBase unit, bool count = false)
        {
            if (unit == null || !EwConfig.YieldJammerControlToDcm)
                return false;

            if (!TryQueryUnitFlags(unit, out bool active, out DcmJammerControlFlags flags))
                return false;

            if (!DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(true, active, flags))
                return false;

            if (count)
                TotalRacetrackYields++;
            return true;
        }

        internal static bool ShouldYieldJamControl(ObjectBase unit, bool count = false)
        {
            if (unit == null || !EwConfig.YieldJammerControlToDcm)
                return false;

            if (!TryQueryUnitFlags(unit, out bool active, out DcmJammerControlFlags flags))
                return false;

            if (!DcmJammerPolicy.ShouldYieldJamOnOffControl(true, active, flags))
                return false;

            if (count)
                TotalShotCallerYields++;
            return true;
        }

        internal static bool ShouldSuppressOffAxisSecondarySplit(ObjectBase unit, bool count = false)
        {
            if (unit == null || !EwConfig.YieldJammerControlToDcm)
                return false;

            if (!TryQueryUnitFlags(unit, out bool active, out DcmJammerControlFlags flags))
                return false;

            if (!DcmJammerPolicy.ShouldSuppressOffAxisSecondaryPodSplit(true, active, flags))
                return false;

            if (count)
                TotalAlliedSplitGuards++;
            return true;
        }

        internal static bool ShouldIgnoreWaypointForRacetrack(ObjectBase unit, string waypointName)
        {
            if (unit == null || !EwConfig.YieldJammerControlToDcm)
                return false;

            if (ShouldYieldRacetrack(unit, count: false))
                return true;

            if (!TryGetActiveEngineLabel(out _))
                return false;

            bool isPlayer = unit._taskforce == Globals._playerTaskforce;
            return DcmJammerPolicy.IsDcmJammerWaypoint(true, true, isPlayer, waypointName);
        }

        private static bool TryQueryUnitFlags(ObjectBase unit, out bool anyActive, out DcmJammerControlFlags flags)
        {
            anyActive = false;
            flags = DcmJammerControlFlags.None;

            EnsureBoundIfAssembliesChanged();
            if (_boundCount == 0)
                return false;

            for (int i = 0; i < Engines.Length; i++)
            {
                DcmEngineBinding engine = Engines[i];
                if (!engine.Bound || engine.Faulted)
                    continue;

                if (!QueryActiveSafe(engine))
                    continue;

                anyActive = true;
                try
                {
                    if (engine.OwnsJammer != null && engine.OwnsJammer(unit))
                        flags |= DcmJammerControlFlags.Owned;

                    if (engine.JamOn != null && engine.JamOn.Contains(unit))
                        flags |= DcmJammerControlFlags.ActiveJam;

                    if (engine.AlliedJams != null && engine.AlliedJams.Contains(unit))
                        flags |= DcmJammerControlFlags.AlliedConed;
                }
                catch (Exception ex)
                {
                    engine.Faulted = true;
                    _log?.LogWarning($"[DynamicEW] DcmEwBridge ({engine.Label}) query faulted and was isolated: {ex.GetBaseException().Message}");
                }
            }

            return anyActive;
        }

        private static bool QueryActiveSafe(DcmEngineBinding engine)
        {
            if (engine.GetActive == null)
                return false;

            try
            {
                return engine.GetActive();
            }
            catch (Exception ex)
            {
                engine.Faulted = true;
                _log?.LogWarning($"[DynamicEW] DcmEwBridge ({engine.Label}) Active check faulted and was isolated: {ex.GetBaseException().Message}");
                return false;
            }
        }

        private static void EnsureBoundIfAssembliesChanged()
        {
            if (!_assembliesDirty || _boundCount == Engines.Length)
                return;

            TryBindLoadedEngines();
        }

        private static void TryBindLoadedEngines()
        {
            _assembliesDirty = false;
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();

            int bound = 0;
            for (int i = 0; i < Engines.Length; i++)
            {
                DcmEngineBinding engine = Engines[i];
                if (engine.Bound)
                {
                    bound++;
                    continue;
                }
                if (engine.Faulted)
                    continue;

                Type sessionType = FindType(assemblies, engine.TypeName);
                if (sessionType == null)
                    continue;

                try
                {
                    PropertyInfo activeProp = AccessTools.Property(sessionType, "Active");
                    MethodInfo activeGetter = activeProp?.GetGetMethod(nonPublic: true);
                    MethodInfo ownsMethod = AccessTools.Method(sessionType, "OwnsJammer", new[] { typeof(ObjectBase) });
                    FieldInfo jamOnField = AccessTools.Field(sessionType, "JamOn");
                    FieldInfo alliedJamsField = AccessTools.Field(sessionType, "AlliedJams");

                    if (activeGetter == null || ownsMethod == null)
                        continue;

                    engine.GetActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), activeGetter);
                    engine.OwnsJammer = (Func<ObjectBase, bool>)Delegate.CreateDelegate(typeof(Func<ObjectBase, bool>), ownsMethod);
                    engine.JamOn = jamOnField != null ? jamOnField.GetValue(null) as HashSet<ObjectBase> : null;
                    engine.AlliedJams = alliedJamsField != null ? alliedJamsField.GetValue(null) as IDictionary : null;
                    engine.Bound = true;
                    bound++;

                    _log?.LogInfo($"[DynamicEW] DcmEwBridge bound {engine.Label} ({engine.TypeName}; JamOn={engine.JamOn != null}, AlliedJams={engine.AlliedJams != null}).");
                }
                catch (Exception ex)
                {
                    engine.Faulted = true;
                    _log?.LogWarning($"[DynamicEW] DcmEwBridge failed to bind {engine.Label}: {ex.GetBaseException().Message}");
                }
            }

            _boundCount = bound;
        }

        private static Type FindType(Assembly[] assemblies, string fullName)
        {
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
