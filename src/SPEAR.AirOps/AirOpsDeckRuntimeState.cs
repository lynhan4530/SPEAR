#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.AirOps
{
    internal sealed class DeckRuntimeEntry
    {
        public int InstanceId;
        public string UnitName = string.Empty;
        public bool ProfileCached;
        public AirOpsDeckProfile Profile;
        public bool ConflictMatrixCached;
        public AirOpsDeckConflictMatrix ConflictMatrix;
        public int LastLaunchPointIndex = -1;
        public float LastCadenceLaunchSec;
        public float LastCadenceRecoverySec;
        public bool RastCached;
        public AirOpsRastSystemKind RastSystem;
        public int RastCatalogMaxSs;

        public float LastCommandedWindHeadingDeg;
        public float LastCommandedWindSpeedKt;
        public bool HasCommandedWindCourse;
        public SetCourse LastCommandedCourseObj;
        public bool WindTurnActive;
        public bool PlayerManualOverride;
        public bool SuppressOnExitReset;
        public bool ExplicitWindTurnRequested;
        public bool HasSeenCommandPos;
        public GeoPosition LastSeenCommandPos;

        public float SmoothedListDeg;
        public float SustainedListDeg;
        public float ExcessListDurationSec;
        public float LastHeadingDeg;
        public bool HasLastHeading;
        public double LastListUpdateTime = -1.0;

        public double LastLaunchReleaseTime = -1000.0;
        public double LastRecoveryReleaseTime = -1000.0;
        public double LastAlertTime = -1000.0;
        public double LastEvalTime = -1.0;
        public bool HasCachedSnapshot;
        public AirOpsDeckGateSnapshot CachedSnapshot;
    }

    internal struct CachedLoadoutMassInfo
    {
        public bool Valid;
        public float EmptyMassKg;
        public float LoadoutMassKg;
        public float LoadoutFuelKg;
        public bool HasSurfaceOrdnance;
    }

    /// <summary>
    /// Per-vessel runtime deck-physics cache and loadout-mass cache.
    /// Cleared on scene unload, shutdown, and save reload.
    /// </summary>
    internal static class AirOpsDeckRuntimeState
    {
        private static readonly Dictionary<int, DeckRuntimeEntry> _entries =
            new Dictionary<int, DeckRuntimeEntry>(32);
        private static readonly Dictionary<(string FileName, string LoadoutName), CachedLoadoutMassInfo> _loadoutMassCache =
            new Dictionary<(string, string), CachedLoadoutMassInfo>(64);

        internal static Dictionary<int, DeckRuntimeEntry>.ValueCollection AllEntries => _entries.Values;

        internal static void Reset()
        {
            _entries.Clear();
            _loadoutMassCache.Clear();
        }

        internal static DeckRuntimeEntry GetOrCreate(ObjectBase owner)
        {
            if (owner == null)
                return null;

            int id = owner.GetInstanceID();
            if (!_entries.TryGetValue(id, out DeckRuntimeEntry entry))
            {
                entry = new DeckRuntimeEntry
                {
                    InstanceId = id,
                    UnitName = owner.DisplayNameShort ?? owner.name ?? string.Empty
                };
                _entries[id] = entry;
            }
            return entry;
        }

        internal static bool TryGet(ObjectBase owner, out DeckRuntimeEntry entry)
        {
            if (owner == null)
            {
                entry = null;
                return false;
            }
            return _entries.TryGetValue(owner.GetInstanceID(), out entry);
        }

        internal static bool TryGetLoadoutMass(string fileName, string loadoutName, out CachedLoadoutMassInfo info)
        {
            return _loadoutMassCache.TryGetValue((fileName ?? string.Empty, loadoutName ?? string.Empty), out info);
        }

        internal static void SetLoadoutMass(string fileName, string loadoutName, in CachedLoadoutMassInfo info)
        {
            _loadoutMassCache[(fileName ?? string.Empty, loadoutName ?? string.Empty)] = info;
        }
    }
}
