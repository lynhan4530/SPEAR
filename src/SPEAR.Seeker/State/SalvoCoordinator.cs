#nullable disable
using System;
using SeaPower;
using UnityEngine;

namespace SPEAR.Seeker.State
{
    /// <summary>
    /// Zero-GC fixed-capacity registry for non-group anti-ship RF salvos.
    /// - Assigns launch-time fire-control slot indices (mod 5) for conventional BOL stagger
    ///   without any mid-flight sibling communication.
    /// - Tracks current target claims exclusively for verified collaborative swarm missiles (LRASM).
    /// - Strictly skips vanilla MissileGroup weapons (_inMissileGroup / _wasInMissileGroup / _maxGroupSize > 1).
    /// </summary>
    internal static class SalvoCoordinator
    {
        private const int MaxEntries = 256;
        private const double SalvoWindowSec = 20.0;
        private const float SalvoHeadingTolDeg = 25f;

        private struct Entry
        {
            public bool InUse;
            public int MissileUid;
            public Taskforce Taskforce;
            public string AmmoName;
            public double LaunchTime;
            public float LaunchHeadingDeg;
            public int SlotIndex;
            public int SwarmTargetUid;
            public bool IsSwarmCapable;
        }

        private static readonly Entry[] _entries = new Entry[MaxEntries];

        internal static void ClearAll()
        {
            Array.Clear(_entries, 0, _entries.Length);
        }

        internal static int RegisterLaunch(Missile missile, bool isSwarmCapable)
        {
            if (missile == null || missile._ap == null)
                return 0;

            // Strictly skip vanilla MissileGroup weapons.
            if (missile._inMissileGroup || missile._wasInMissileGroup || missile._ap._maxGroupSize > 1)
                return 0;

            int uid = missile.UniqueID;
            // If already registered, return existing slot.
            for (int i = 0; i < MaxEntries; i++)
            {
                if (_entries[i].InUse && _entries[i].MissileUid == uid)
                    return _entries[i].SlotIndex;
            }

            Taskforce tf = missile._taskforce;
            string ammo = missile._ap._ammunitionFileName ?? string.Empty;
            double now = GameTime.missionElapsedTime;
            // Use launch-to-aimpoint horizontal bearing so vertical VLS & angled canister launches group accurately.
            Vector3 toAim = missile.AimPointGeoPosition.ToUnity() - missile.transform.position;
            toAim.y = 0f;
            if (toAim.sqrMagnitude < 1e-4f)
            {
                toAim = missile.transform.forward;
                toAim.y = 0f;
            }
            float headingDeg = Mathf.Atan2(toAim.x, toAim.z) * Mathf.Rad2Deg;

            // Count existing active launches in the same pre-launch fire-control salvo window.
            int slot = 0;
            int freeIdx = -1;
            int oldestIdx = 0;
            double oldestTime = double.MaxValue;

            for (int i = 0; i < MaxEntries; i++)
            {
                if (!_entries[i].InUse)
                {
                    if (freeIdx < 0) freeIdx = i;
                    continue;
                }

                if (_entries[i].LaunchTime < oldestTime)
                {
                    oldestTime = _entries[i].LaunchTime;
                    oldestIdx = i;
                }

                if (ReferenceEquals(_entries[i].Taskforce, tf)
                    && string.Equals(_entries[i].AmmoName, ammo, StringComparison.OrdinalIgnoreCase)
                    && Math.Abs(now - _entries[i].LaunchTime) <= SalvoWindowSec
                    && Math.Abs(Mathf.DeltaAngle(_entries[i].LaunchHeadingDeg, headingDeg)) <= SalvoHeadingTolDeg)
                {
                    if (_entries[i].SlotIndex >= slot)
                        slot = _entries[i].SlotIndex + 1;
                }
            }

            int idx = freeIdx >= 0 ? freeIdx : oldestIdx;
            _entries[idx] = new Entry
            {
                InUse = true,
                MissileUid = uid,
                Taskforce = tf,
                AmmoName = ammo,
                LaunchTime = now,
                LaunchHeadingDeg = headingDeg,
                SlotIndex = slot,
                SwarmTargetUid = 0,
                IsSwarmCapable = isSwarmCapable
            };
            return slot;
        }

        internal static int GetSlotIndex(int missileUid)
        {
            for (int i = 0; i < MaxEntries; i++)
            {
                if (_entries[i].InUse && _entries[i].MissileUid == missileUid)
                    return _entries[i].SlotIndex;
            }
            return 0;
        }

        internal static void SetSwarmTarget(int missileUid, int targetUid)
        {
            for (int i = 0; i < MaxEntries; i++)
            {
                if (_entries[i].InUse && _entries[i].MissileUid == missileUid)
                {
                    _entries[i].SwarmTargetUid = targetUid;
                    return;
                }
            }
        }

        internal static int CountSwarmSiblingsOnTarget(int missileUid, Taskforce tf, int targetUid)
        {
            if (targetUid == 0)
                return 0;

            int count = 0;
            for (int i = 0; i < MaxEntries; i++)
            {
                if (!_entries[i].InUse || !_entries[i].IsSwarmCapable)
                    continue;
                if (_entries[i].MissileUid == missileUid)
                    continue;
                if (ReferenceEquals(_entries[i].Taskforce, tf) && _entries[i].SwarmTargetUid == targetUid)
                    count++;
            }
            return count;
        }

        internal static void RemoveMissile(int missileUid)
        {
            for (int i = 0; i < MaxEntries; i++)
            {
                if (_entries[i].InUse && _entries[i].MissileUid == missileUid)
                {
                    _entries[i].InUse = false;
                    _entries[i].Taskforce = null;
                    _entries[i].AmmoName = null;
                    return;
                }
            }
        }
    }
}
