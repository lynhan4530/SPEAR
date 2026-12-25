using System;
using HarmonyLib;
using SeaPower;

namespace SPEAR.Guns
{
    // The stock helper constructs snapshots, ammo data and capturing delegates on every call.
    // Let it create the rows. Subsequent debits reuse those exact rows, with no pending writes.
    internal sealed class CiwsReport
    {
        private static readonly Func<ObjectBase, bool> Known = (Func<ObjectBase, bool>)
            AccessTools.Method(typeof(TaskforceWeaponReportExtensions), "IsKnownToPlayer", new[] { typeof(ObjectBase) })
                .CreateDelegate(typeof(Func<ObjectBase, bool>));
        internal static void VerifyBinding() => _ = Known;
        private string? _unitKey;
        private string? _tag;
        private int _id;
        private ObjectBase.ObjectType _type;

        internal void Record(WeaponSystemCIWS gun, string ammo, int count)
        {
            ObjectBase ship = gun._baseObject;
            Taskforce force = ship._taskforce;
            if (force == null || count <= 0) return;
            if (_unitKey == null || _id != ship.UniqueID || _tag != ship._campaignTag || _type != ship._type)
            {
                _id = ship.UniqueID;
                _type = ship._type;
                _tag = ship._campaignTag;
                _unitKey = $"unit:{_type}:{(string.IsNullOrWhiteSpace(_tag) ? _id.ToString() : _tag)}";
            }
            if (force._weaponReport != null && force._weaponReport.UnitsByReportId.TryGetValue(_unitKey, out var unit)
                && unit.Ammo.TryGetValue(ammo, out var row) && force._weaponsSpent.TryGetValue(ammo, out var legacy))
            {
                if (!unit.WasIdentified) unit.WasIdentified = Known(ship);
                Add(row, legacy, count);
            }
            else force.RecordCiwsRoundsFired(gun, count);
        }

        internal static void Add(WeaponReportAmmoData row, WeaponsSpent legacy, int count)
        {
            row.CiwsRoundsFired += count;
            row.ProjectileFired += count;
            legacy._number += count;
        }
    }
}
