#nullable disable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Physics;
using DynamicIrMod.Thermal;
using SeaPower;

namespace DynamicEwMod.State
{
    /// <summary>
    /// Equipment-gated MAWS / EODAS / 360-degree IRST resolver.
    /// Caches matching SensorSystemVisual references and DIRCM cueing per unit so hot loops
    /// perform zero string scans while still respecting live power, inoperability, and destruction.
    /// </summary>
    internal static class MawsEquipmentResolver
    {
        private sealed class CachedMawsEquipment
        {
            internal bool HasDircm;
            internal bool HasAnyVisualMaws;
            internal SensorSystemVisual[] VisualSensors;
            internal bool[] VisualDualBand;
        }

        private static ConditionalWeakTable<ObjectBase, CachedMawsEquipment> _cache = new();

        internal static void ResetMission()
        {
            _cache = new();
        }

        internal static bool HasMaws(ObjectBase unit)
        {
            CachedMawsEquipment equip = GetOrBuild(unit);
            return equip != null && (equip.HasDircm || equip.HasAnyVisualMaws);
        }

        internal static bool TryGetActiveMaws(ObjectBase unit, out bool hasDualBandOrEodas)
        {
            hasDualBandOrEodas = false;
            if (unit == null || unit.IsDestroyed)
                return false;

            CachedMawsEquipment equip = GetOrBuild(unit);
            if (equip == null)
                return false;

            bool active = equip.HasDircm;
            SensorSystemVisual[] sensors = equip.VisualSensors;
            if (sensors != null)
            {
                bool[] dualBand = equip.VisualDualBand;
                for (int i = 0; i < sensors.Length; i++)
                {
                    SensorSystemVisual s = sensors[i];
                    if (s == null || s.IsDestroyed || s.Inoperable.Value || !s.IsOn.Value)
                        continue;

                    active = true;
                    if (dualBand[i])
                    {
                        hasDualBandOrEodas = true;
                        break;
                    }
                }
            }

            return active;
        }

        private static CachedMawsEquipment GetOrBuild(ObjectBase unit)
        {
            if (unit == null || unit._obp == null)
                return null;

            if (_cache.TryGetValue(unit, out CachedMawsEquipment existing))
                return existing;

            var built = Build(unit);
            return _cache.GetValue(unit, _ => built);
        }

        private static CachedMawsEquipment Build(ObjectBase unit)
        {
            string unitIni = unit._obp?._objectIniName;
            bool hasDircm = !string.IsNullOrEmpty(unitIni) && DircmEquipmentCatalog.GetSuiteName(unitIni) != null;

            List<SensorSystemVisual> matchedSensors = null;
            List<bool> matchedDualBand = null;

            List<SensorSystemVisual> visuals = unit._obp?._visualSensors;
            if (visuals != null)
            {
                for (int i = 0; i < visuals.Count; i++)
                {
                    SensorSystemVisual v = visuals[i];
                    if (v == null)
                        continue;

                    if (!WarningPhysicsMath.MatchMawsEquipmentName(v._systemName, out bool isDualBand))
                        continue;

                    if (matchedSensors == null)
                    {
                        matchedSensors = new List<SensorSystemVisual>(2);
                        matchedDualBand = new List<bool>(2);
                    }
                    matchedSensors.Add(v);
                    matchedDualBand.Add(isDualBand);
                }
            }

            return new CachedMawsEquipment
            {
                HasDircm = hasDircm,
                HasAnyVisualMaws = matchedSensors != null && matchedSensors.Count > 0,
                VisualSensors = matchedSensors?.ToArray(),
                VisualDualBand = matchedDualBand?.ToArray()
            };
        }
    }
}
