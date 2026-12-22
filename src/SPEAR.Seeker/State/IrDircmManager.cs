#nullable disable
using System;
using System.Collections.Generic;
using DynamicIrMod.Thermal;
using SeaPower;
using SPEAR.Core;
using UnityEngine;
using CoreIrCloudRelation = SPEAR.Core.IrCloudRelation;
using CoreIrSeekerProfile = SPEAR.Core.IrSeekerProfile;

namespace SPEAR.Seeker.State
{
    /// <summary>
    /// Zero-GC per-target closed-loop laser DIRCM and legacy reticle IRCM tracker.
    /// Enforces realistic turret coverage, weather attenuation, minimum engagement range (350 m),
    /// and simultaneous threat-channel saturation (nearest incoming IR missiles claim slots first).
    /// </summary>
    internal static class IrDircmManager
    {
        private sealed class PlatformSlots
        {
            public DircmSuiteProfile Suite;
            public int SlotMissileUid0;
            public float SlotRange0 = float.MaxValue;
            public double SlotTouch0 = -1000.0;
            public int SlotMissileUid1;
            public float SlotRange1 = float.MaxValue;
            public double SlotTouch1 = -1000.0;

            public void Reset()
            {
                Suite = default;
                SlotMissileUid0 = 0;
                SlotRange0 = float.MaxValue;
                SlotTouch0 = -1000.0;
                SlotMissileUid1 = 0;
                SlotRange1 = float.MaxValue;
                SlotTouch1 = -1000.0;
            }
        }

        private const double SlotTimeoutSec = 1.25;

        private static readonly Dictionary<int, PlatformSlots> _platforms =
            new Dictionary<int, PlatformSlots>(32);

        private static readonly Stack<PlatformSlots> _pool =
            new Stack<PlatformSlots>(32);

        internal static int ActiveDircmTargetCount => _platforms.Count;

        internal static void ClearAll()
        {
            foreach (var kv in _platforms)
            {
                kv.Value.Reset();
                if (_pool.Count < 64)
                    _pool.Push(kv.Value);
            }
            _platforms.Clear();
        }

        internal static void RemoveUnit(int unitUid)
        {
            if (_platforms.TryGetValue(unitUid, out PlatformSlots slots))
            {
                _platforms.Remove(unitUid);
                slots.Reset();
                if (_pool.Count < 64)
                    _pool.Push(slots);
            }
        }

        internal static bool TryResolveSuite(ObjectBase target, out DircmSuiteProfile suite)
        {
            suite = default;
            if (target == null || target.IsDestroyed)
                return false;

            if (!(target is Aircraft) && !(target is Helicopter))
                return false;

            string suiteName = DircmEquipmentCatalog.GetSuiteName(target.getObjectIniName());
            if (string.IsNullOrEmpty(suiteName))
                return false;

            suite = IrSeekerPhysicsMath.ResolveDircmSuiteProfile(suiteName);
            return suite.IsValid;
        }

        /// <summary>
        /// Evaluates whether <paramref name="target"/>'s DIRCM suite actively allocates a jammer
        /// channel to <paramref name="missile"/> and returns the deterministic break-lock build rate (1/s).
        /// </summary>
        internal static float EvaluateJamRate(
            ObjectBase target,
            Missile missile,
            in CoreIrSeekerProfile seeker,
            float rangeMeters,
            float elevationDeg,
            CoreIrCloudRelation cloudRelation,
            bool isRaining,
            bool isFog,
            double now,
            out string suiteName,
            out bool saturated)
        {
            suiteName = string.Empty;
            saturated = false;

            if (target == null || missile == null || seeker.IsExcludedNonThermal || seeker.IsAsuwOrLand)
                return 0f;

            if (!TryResolveSuite(target, out DircmSuiteProfile suite))
                return 0f;

            suiteName = suite.DisplayName;
            float baseRate = IrSeekerPhysicsMath.ComputeDircmJamRate(
                in suite, in seeker, rangeMeters, elevationDeg, cloudRelation, isRaining, isFog);
            if (baseRate <= 0f)
                return 0f;

            if (!TryAcquireChannel(target.UniqueID, missile.UniqueID, in suite, rangeMeters, now))
            {
                saturated = true;
                return 0f;
            }

            return baseRate;
        }

        private static bool TryAcquireChannel(
            int targetUid,
            int missileUid,
            in DircmSuiteProfile suite,
            float rangeMeters,
            double now)
        {
            if (!_platforms.TryGetValue(targetUid, out PlatformSlots slots))
            {
                slots = _pool.Count > 0 ? _pool.Pop() : new PlatformSlots();
                slots.Reset();
                slots.Suite = suite;
                _platforms[targetUid] = slots;
            }
            else
            {
                slots.Suite = suite;
            }

            // Expire stale engagement slots.
            if (slots.SlotMissileUid0 != 0 && now - slots.SlotTouch0 > SlotTimeoutSec)
            {
                slots.SlotMissileUid0 = 0;
                slots.SlotRange0 = float.MaxValue;
            }
            if (slots.SlotMissileUid1 != 0 && now - slots.SlotTouch1 > SlotTimeoutSec)
            {
                slots.SlotMissileUid1 = 0;
                slots.SlotRange1 = float.MaxValue;
            }

            int maxChannels = Math.Max(1, Math.Min(2, suite.MaxSimultaneousThreats));

            // Already assigned to this missile?
            if (slots.SlotMissileUid0 == missileUid)
            {
                slots.SlotRange0 = rangeMeters;
                slots.SlotTouch0 = now;
                return true;
            }
            if (maxChannels > 1 && slots.SlotMissileUid1 == missileUid)
            {
                slots.SlotRange1 = rangeMeters;
                slots.SlotTouch1 = now;
                return true;
            }

            // Claim free slot.
            if (slots.SlotMissileUid0 == 0)
            {
                slots.SlotMissileUid0 = missileUid;
                slots.SlotRange0 = rangeMeters;
                slots.SlotTouch0 = now;
                return true;
            }
            if (maxChannels > 1 && slots.SlotMissileUid1 == 0)
            {
                slots.SlotMissileUid1 = missileUid;
                slots.SlotRange1 = rangeMeters;
                slots.SlotTouch1 = now;
                return true;
            }

            // All channels busy — nearest incoming IR missile preempts farthest slot.
            if (maxChannels == 1)
            {
                if (rangeMeters < slots.SlotRange0 - 150f)
                {
                    slots.SlotMissileUid0 = missileUid;
                    slots.SlotRange0 = rangeMeters;
                    slots.SlotTouch0 = now;
                    return true;
                }
                return false;
            }

            if (slots.SlotRange0 >= slots.SlotRange1)
            {
                if (rangeMeters < slots.SlotRange0 - 150f)
                {
                    slots.SlotMissileUid0 = missileUid;
                    slots.SlotRange0 = rangeMeters;
                    slots.SlotTouch0 = now;
                    return true;
                }
            }
            else if (rangeMeters < slots.SlotRange1 - 150f)
            {
                slots.SlotMissileUid1 = missileUid;
                slots.SlotRange1 = rangeMeters;
                slots.SlotTouch1 = now;
                return true;
            }

            return false;
        }
    }
}
