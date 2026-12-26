using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SeaPower;

namespace SPEAR.QA
{
    internal static class GunsProbe
    {
        private const string GunsHarmonyOwner = "com.spear.seapower.guns";

        internal static object Run(UnitQueryPayload req)
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type plugin = game?.GetType("SPEAR.Guns.GunsPlugin", false);
            Type coordinator = game?.GetType("SPEAR.Guns.DirectorCoordinator", false);

            bool active = false;
            if (plugin != null)
            {
                var activeProp = plugin.GetProperty("Active", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (activeProp != null)
                    active = activeProp.GetValue(null) is bool b && b;
            }

            int patchedCount = 0;
            try
            {
                patchedCount = new Harmony(GunsHarmonyOwner).GetPatchedMethods().Count();
            }
            catch { }

            object directorsTable = coordinator != null ? ProbeHelpers.GetStaticMember(coordinator, "_directors") : null;
            MethodInfo resolveGunDir = coordinator?.GetMethod("ResolveGunDirector", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo resolveRoundTrack = coordinator?.GetMethod("GetGunRoundTrackingSensor", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo canObserve = coordinator?.GetMethod("CanGunObserveFallOfShot", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo isManaged = coordinator?.GetMethod("IsManagedSingleTargetDirector", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo classifyCiws = coordinator?.GetMethod("ClassifyCiws", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            FieldInfo authoredFcField = typeof(WeaponSystemCIWS).GetField("_authoredFcMode", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo ciwsStatesField = coordinator?.GetField("_ciwsStates", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            object ciwsStatesTable = ciwsStatesField?.GetValue(null);

            var allUnits = UnityEngine.Object.FindObjectsByType<ObjectBase>(UnityEngine.FindObjectsSortMode.None);
            string filter = req?.UnitName;
            var unitsOut = new List<object>();

            foreach (var unit in allUnits)
            {
                if (unit == null || unit._obp == null) continue;
                string name = unit.getName() ?? unit._obp._objectIniName ?? "";
                if (!string.IsNullOrEmpty(filter) &&
                    name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (unit._obp._objectIniName ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var sensors = unit._obp._sensorSystems;
                var weapons = unit._obp._weaponSystems;
                bool hasGunsOrCiws = false;
                if (weapons != null)
                {
                    foreach (var w in weapons)
                    {
                        if (w is WeaponSystemCIWS || w is WeaponSystemGun)
                        {
                            hasGunsOrCiws = true;
                            break;
                        }
                    }
                }
                if (!hasGunsOrCiws && string.IsNullOrEmpty(filter))
                    continue;

                var radarsOut = new List<object>();
                if (sensors != null)
                {
                    foreach (var s in sensors)
                    {
                        if (!(s is SensorSystemRadar radar)) continue;
                        if (radar._type != SensorSystemRadar.RadarType.Targeting && string.IsNullOrEmpty(filter))
                            continue;

                        bool managed = isManaged != null && isManaged.Invoke(null, new object[] { radar }) is bool mb && mb;
                        int leaseActiveCount = 0;
                        string leaseTargetName = "";
                        string authorizedWriter = "";
                        var leasedConsumers = new List<string>();

                        if (directorsTable != null)
                        {
                            var tryGet = directorsTable.GetType().GetMethod("TryGetValue");
                            var args = new object[] { radar, null };
                            if (tryGet != null && tryGet.Invoke(directorsTable, args) is bool found && found && args[1] != null)
                            {
                                object rec = args[1];
                                object lease = rec.GetType().GetField("Lease", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(rec);
                                if (lease != null)
                                {
                                    leaseActiveCount = ProbeHelpers.GetInt(lease, "ActiveCount");
                                    object activeTgt = lease.GetType().GetProperty("ActiveTarget", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(lease);
                                    if (activeTgt is ObjectBase atOb) leaseTargetName = FormatObj(atOb);
                                    object auth = lease.GetType().GetProperty("AuthorizedWriter", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(lease);
                                    if (auth is WeaponSystem authWs) authorizedWriter = authWs._sectionName ?? "";

                                    var snap = lease.GetType().GetMethod("GetLeaseSnapshot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                                    if (snap != null)
                                    {
                                        for (int i = 0; i < leaseActiveCount; i++)
                                        {
                                            var sArgs = new object[] { i, null, null, false };
                                            snap.Invoke(lease, sArgs);
                                            if (sArgs[1] is WeaponSystem cws)
                                            {
                                                string tgt = sArgs[2] is ObjectBase tob ? FormatObj(tob) : "";
                                                leasedConsumers.Add($"{cws._sectionName}->{tgt}");
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        var assocTargets = new List<string>();
                        if (radar._associatedTargets != null)
                        {
                            foreach (var t in radar._associatedTargets)
                                if (t != null) assocTargets.Add(FormatObj(t));
                        }

                        var assocWeapons = new List<string>();
                        if (radar._associatedWeapons != null)
                        {
                            foreach (var w in radar._associatedWeapons)
                                if (w != null) assocWeapons.Add(FormatObj(w));
                        }

                        radarsOut.Add(new
                        {
                            section = radar._sectionName,
                            name = radar._systemName,
                            type = radar._type.ToString(),
                            targetChannels = radar._targetChannels,
                            isOn = radar.IsOn.Value,
                            inoperable = radar.Inoperable.Value,
                            isGuiding = radar._isGuiding,
                            targetName = radar._targetObject != null ? FormatObj(radar._targetObject) : "",
                            preLaunchTargetName = radar._preLaunchTargetObject != null ? FormatObj(radar._preLaunchTargetObject) : "",
                            associatedTargets = assocTargets,
                            associatedWeapons = assocWeapons,
                            solution = radar._solution,
                            managedSingleTarget = managed,
                            leaseActiveCount,
                            leaseTargetName,
                            authorizedWriterSection = authorizedWriter,
                            leasedConsumers
                        });
                    }
                }

                var ciwsOut = new List<object>();
                var gunsOut = new List<object>();
                if (weapons != null)
                {
                    foreach (var w in weapons)
                    {
                        if (w is WeaponSystemCIWS c)
                        {
                            var burstField = typeof(WeaponSystemCIWS).GetField("_burstTarget", BindingFlags.Instance | BindingFlags.NonPublic);
                            var burstObj = burstField?.GetValue(c) as ObjectBase;
                            string ammoName = c._ammoForEngage?._ap?._ammunitionFileName ?? "";
                            int loaded = !string.IsNullOrEmpty(ammoName) ? c.getLoadedAmmoCount(ammoName) : -1;
                            string liveFcMode = "";
                            float liveFcGain = 0f;
                            if (classifyCiws != null && c._vwp?._associatedSensors != null && c._currentClosestTarget != null)
                            {
                                try
                                {
                                    object authored = authoredFcField?.GetValue(c);
                                    object fcObj = classifyCiws.Invoke(null, new object[] { authored, c._vwp._associatedSensors, false, c, c._currentClosestTarget });
                                    if (fcObj is FireControlClass fc)
                                    {
                                        liveFcMode = fc._mode.ToString();
                                        liveFcGain = fc._gain;
                                    }
                                }
                                catch { }
                            }
                            string snapFcMode = "";
                            float snapFcGain = 0f;
                            bool hasSnap = false;
                            if (ciwsStatesTable != null)
                            {
                                try
                                {
                                    var tryGet = ciwsStatesTable.GetType().GetMethod("TryGetValue");
                                    var args = new object[] { c, null };
                                    if (tryGet != null && tryGet.Invoke(ciwsStatesTable, args) is bool found && found && args[1] != null)
                                    {
                                        hasSnap = ProbeHelpers.GetBool(args[1], "HasSnapshot");
                                        if (hasSnap && args[1].GetType().GetField("SnapshotFc", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(args[1]) is FireControlClass sfc)
                                        {
                                            snapFcMode = sfc._mode.ToString();
                                            snapFcGain = sfc._gain;
                                        }
                                    }
                                }
                                catch { }
                            }
                            ciwsOut.Add(new
                            {
                                section = c._sectionName,
                                name = c._systemName,
                                currentTarget = c._currentClosestTarget != null ? FormatObj(c._currentClosestTarget) : "",
                                burstTarget = burstObj != null ? FormatObj(burstObj) : "",
                                isFiring = c._isFiring,
                                isAligned = c._isAligned,
                                isOffline = c._isOffline,
                                isEmpty = c._isEmpty,
                                isReloading = c._isReloading,
                                loadedAmmo = loaded,
                                liveFcMode,
                                liveFcGain,
                                hasSnapshot = hasSnap,
                                snapFcMode,
                                snapFcGain
                            });
                        }
                        else if (w is WeaponSystemGun g)
                        {
                            var splashField = typeof(WeaponSystemGun).GetField("_pendingSplashes", BindingFlags.Instance | BindingFlags.NonPublic);
                            int splashes = splashField?.GetValue(g) is ICollection col ? col.Count : 0;
                            var solField = typeof(WeaponSystemGun).GetField("_solution", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            float sol = solField?.GetValue(g) is float sf ? sf : 0f;
                            var resolved = resolveGunDir?.Invoke(null, new object[] { g }) as SensorSystem;
                            var roundTrack = resolveRoundTrack?.Invoke(null, new object[] { g }) as SensorSystem;
                            bool obs = canObserve != null && canObserve.Invoke(null, new object[] { g }) is bool ob && ob;
                            gunsOut.Add(new
                            {
                                section = g._sectionName,
                                name = g._systemName,
                                executingEngageTask = g._executingEngageTask,
                                targetName = g._targetObject != null ? FormatObj(g._targetObject) : "",
                                sensorPreLaunchAligned = g._sensorPreLaunchAligned,
                                solution = sol,
                                pendingSplashes = splashes,
                                resolvedDirectorSection = resolved?._sectionName ?? "",
                                roundTrackingDirectorSection = roundTrack?._sectionName ?? "",
                                canObserveFallOfShot = obs
                            });
                        }
                    }
                }

                unitsOut.Add(new
                {
                    unitName = name,
                    hull = unit._obp._objectIniName,
                    radars = radarsOut,
                    ciws = ciwsOut,
                    guns = gunsOut
                });
            }

            return new
            {
                gunsActive = active,
                patchedMethodCount = patchedCount,
                units = unitsOut
            };
        }

        private static string FormatObj(ObjectBase obj) =>
            $"[{obj.UniqueID}] {obj.getName() ?? obj._obp?._objectIniName ?? ""}";
    }
}
