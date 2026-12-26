using System;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace SPEAR.QA
{
    internal sealed class AegisTimeShareProbe
    {
        public string Action { get; set; } = "snapshot";
        public string UnitName { get; set; } = "";
        public int KeepDishCount { get; set; } = -1;

        private const BindingFlags Flags = ProbeHelpers.AnyFlags;

        private static class Api
        {
            internal static readonly Assembly Game = ProbeHelpers.FindSpearGameAssembly()
                ?? throw new InvalidOperationException("SPEAR.Game assembly is not loaded.");
            internal static readonly Type Mgr = Game.GetType("SPEAR.CEC.AegisTimeShareManager", true);
            internal static readonly MethodInfo TryGetLabel = Mgr.GetMethod("TryGetStatusLabel", Flags);
            internal static readonly MethodInfo ShouldBlock = Mgr.GetMethod("ShouldBlockSarhSeeker", Flags);
            internal static readonly MethodInfo IsActivelyIllum = Mgr.GetMethod("IsActivelyIlluminating", Flags);
            internal static readonly MethodInfo IsManaged = Mgr.GetMethod("IsManagedMissile", Flags);
        }

        internal object Run()
        {
            string act = (Action ?? "snapshot").Trim().ToLowerInvariant();
            if (act == "limit_dishes")
                return LimitDishes();

            return Snapshot();
        }

        private object LimitDishes()
        {
            ObjectBase host = ProbeHelpers.FindUnitOrThrow(null, UnitName, "AegisTimeShare");
            var sensors = host._obp?._sensorSystems;
            int kept = 0;
            int disabled = 0;
            if (sensors != null)
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    if (sensors[i] is SensorSystemRadar r
                        && string.Equals(r._systemName, "SPG-62", StringComparison.OrdinalIgnoreCase))
                    {
                        if (KeepDishCount >= 0 && kept >= KeepDishCount)
                        {
                            r.Disable(allowMessage: false);
                            r.IsOn.Value = false;
                            r._allowTurnOn = false;
                            r.Inoperable.Value = true;
                            disabled++;
                        }
                        else
                        {
                            r._allowTurnOn = true;
                            r.Inoperable.Value = false;
                            kept++;
                        }
                    }
                }
            }
            return new { unit = host.DisplayNameShort, kept, disabled, time = GameTime.missionElapsedTime };
        }

        private object Snapshot()
        {
            double now = GameTime.missionElapsedTime;
            var all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            var hostRadars = new List<object>();
            var missiles = new List<object>();
            var targets = new List<object>();

            ObjectBase host = !string.IsNullOrWhiteSpace(UnitName)
                ? ProbeHelpers.FindUnitOrThrow(null, UnitName, "AegisTimeShare")
                : null;

            if (host?._obp?._sensorSystems != null)
            {
                var sensors = host._obp._sensorSystems;
                for (int i = 0; i < sensors.Count; i++)
                {
                    if (sensors[i] is not SensorSystemRadar r)
                        continue;
                    if (!r._systemName.Contains("SPY") && !r._systemName.Contains("SPG-62"))
                        continue;

                    hostRadars.Add(new
                    {
                        section = r._sectionName,
                        name = r._systemName,
                        on = r.IsOn.Value,
                        inop = r.Inoperable.Value,
                        guiding = r._isGuiding,
                        targetCh = r._targetChannels,
                        weaponCh = r._weaponChannels,
                        effWeaponCh = r.EffectiveWeaponChannels,
                        assocTargets = r._associatedTargets?.Count ?? 0,
                        assocWeapons = r._associatedWeapons?.Count ?? 0,
                        target = r._targetObject?.DisplayNameShort ?? "",
                        preLaunch = r._preLaunchTargetObject?.DisplayNameShort ?? ""
                    });
                }
            }

            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    ObjectBase obj = all[i];
                    if (obj == null)
                        continue;

                    if (obj is Missile m && !m.IsDestroyed)
                    {
                        object[] labelArgs = { m, null };
                        bool hasLabel = (bool)Api.TryGetLabel.Invoke(null, labelArgs);
                        bool blocked = (bool)Api.ShouldBlock.Invoke(null, new object[] { m });
                        bool activeIllum = (bool)Api.IsActivelyIllum.Invoke(null, new object[] { m });
                        bool managed = (bool)Api.IsManaged.Invoke(null, new object[] { m });

                        ObjectBase tgt = m.CurrentIntendedTargetObject;
                        float distKm = -1f;
                        bool rwr = false;
                        if (tgt != null && !tgt.IsDestroyed)
                        {
                            distKm = Vector3.Distance(m.transform.position, tgt.transform.position) * 0.067200066f;
                            rwr = m.IsGivingRWRWarning(tgt);
                        }

                        missiles.Add(new
                        {
                            id = m.UniqueID,
                            ammo = m._ap?._ammunitionFileName ?? m.DisplayNameShort,
                            target = tgt?.DisplayNameShort ?? "",
                            targetId = tgt != null ? tgt.UniqueID : -1,
                            distKm = Math.Round(distKm, 2),
                            stage = m.getFlightStage().ToString(),
                            guidingRadar = m._guidingRadarSystem != null
                                ? $"{m._guidingRadarSystem._sectionName}:{m._guidingRadarSystem._systemName}"
                                : "",
                            seekerOn = m._seeker != null && m._seeker.IsOn.Value,
                            locked = m._seeker?._lockedOnTarget?.DisplayNameShort ?? "",
                            managed,
                            blocked,
                            activeIllum,
                            label = hasLabel ? (string)labelArgs[1] : "",
                            rwr,
                            connLost = m.ConnectionLost.Value,
                            connLostForever = m.ConnectionLostForever.Value,
                            targetLost = m._targetLost,
                            ignoreColl = m._ignoreCollisions
                        });
                    }
                    else if (obj is Aircraft ac && !ac.IsPlayerObject)
                    {
                        targets.Add(new
                        {
                            id = ac.UniqueID,
                            name = ac.DisplayNameShort,
                            destroyed = ac.IsDestroyed,
                            dangerousMissiles = ac._dangerousMissiles?.Count ?? 0,
                            distNm = host != null && !ac.IsDestroyed
                                ? Math.Round(Vector3.Distance(host.transform.position, ac.transform.position) * 0.036285132f, 2)
                                : -1.0
                        });
                    }
                }
            }

            return new
            {
                time = Math.Round(now, 2),
                paused = GameTime.IsPaused(),
                host = host?.DisplayNameShort ?? "",
                radars = hostRadars,
                missiles,
                targets
            };
        }
    }
}
