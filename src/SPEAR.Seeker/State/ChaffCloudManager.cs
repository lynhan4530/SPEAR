#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game.Chaff;
using UnityEngine;

namespace SPEAR.Seeker.State
{
    internal sealed class ChaffCloudEntry
    {
        internal int CloudUid;
        internal ChaffCloud Cloud;
        internal string AmmoId = string.Empty;
        internal ChaffCloudPhysicsState State;
        internal float LastEffectiveRcsSqm;
        internal bool VanillaBurstAnchored;

        // Shared physical IR flare / shipboard IR decoy state (never alters RF chaff GameObject/particles).
        internal string IrAmmoId = string.Empty;
        internal IrDecoyKind IrFlareKind;
        internal IrCountermeasureProfile IrProfile;
        internal float IrBurnAgeSec;
        internal Vec3 IrPositionU;
        internal Vec3 IrVelocityU;
        internal float LastEffectiveIrMwir;
        internal float LastEffectiveIrLwir;

        internal void Reset()
        {
            CloudUid = 0;
            Cloud = null;
            AmmoId = string.Empty;
            State = default;
            LastEffectiveRcsSqm = 0f;
            VanillaBurstAnchored = false;
            IrAmmoId = string.Empty;
            IrFlareKind = IrDecoyKind.None;
            IrProfile = default;
            IrBurnAgeSec = 0f;
            IrPositionU = default;
            IrVelocityU = default;
            LastEffectiveIrMwir = 0f;
            LastEffectiveIrLwir = 0f;
        }
    }

    /// <summary>
    /// Seeker-side chaff and IR decoy entry store synchronized from SPEAR.Game.Chaff.ChaffCloudRegistry.
    /// Keeps a flat list for allocation-free iteration inside RF/IR seeker evaluation loops without
    /// owning duplicate Harmony lifecycle hooks or double-stepping kinematics.
    /// </summary>
    internal static class ChaffCloudManager
    {
        private static readonly Dictionary<int, ChaffCloudEntry> _byUid =
            new Dictionary<int, ChaffCloudEntry>(64);

        private static readonly List<ChaffCloudEntry> _activeList =
            new List<ChaffCloudEntry>(64);

        private static readonly Stack<ChaffCloudEntry> _pool =
            new Stack<ChaffCloudEntry>(64);

        internal static int ActiveCloudCount => _activeList.Count;
        internal static IReadOnlyList<ChaffCloudEntry> ActiveClouds => _activeList;

        internal static void ClearAll()
        {
            ChaffCloudRegistry.ClearAll();
        }

        internal static void ClearEntriesOnly()
        {
            for (int i = 0; i < _activeList.Count; i++)
            {
                ChaffCloudEntry entry = _activeList[i];
                entry.Reset();
                if (_pool.Count < 128)
                    _pool.Push(entry);
            }
            _activeList.Clear();
            _byUid.Clear();
        }

        internal static void OnSharedLaunch(
            ChaffCloud cloud,
            string ammoId,
            in ChaffCloudPhysicsState state,
            float effectiveRcsSqm,
            bool vanillaBurstAnchored,
            in Vec3 spawnPosU,
            in Vec3 launcherVelU,
            in Vec3 offBeamDir)
        {
            if (cloud == null)
                return;

            int uid = cloud.UniqueID;
            if (_byUid.ContainsKey(uid))
                RemoveEntryOnly(uid);

            ChaffCloudEntry entry = _pool.Count > 0 ? _pool.Pop() : new ChaffCloudEntry();
            entry.Reset();
            entry.CloudUid = uid;
            entry.Cloud = cloud;
            entry.AmmoId = ammoId ?? string.Empty;
            entry.VanillaBurstAnchored = vanillaBurstAnchored;
            entry.State = state;
            entry.LastEffectiveRcsSqm = effectiveRcsSqm;

            IrCountermeasureProfile irProfile = SeekerStateManager.IrDecoys.Resolve(entry.AmmoId, state.IsAirborne);
            entry.IrAmmoId = entry.AmmoId;
            entry.IrFlareKind = irProfile.Kind;
            entry.IrProfile = irProfile;
            entry.IrBurnAgeSec = 0f;
            Vec3 basePosU = spawnPosU;
            if (irProfile.IsShipDecoy && irProfile.LaunchOffsetMeters > 0.1f)
            {
                float offLen = offBeamDir.Length;
                if (offLen > 1e-4f)
                {
                    float scale = (irProfile.LaunchOffsetMeters * SpearUnits.UnityPerMeter) / offLen;
                    basePosU = basePosU + offBeamDir * scale;
                }
            }
            entry.IrPositionU = basePosU;
            entry.IrVelocityU = launcherVelU;
            IrSeekerPhysicsMath.ComputeDecoyBandIntensity(in irProfile, 0f, out entry.LastEffectiveIrMwir, out entry.LastEffectiveIrLwir);

            _byUid[uid] = entry;
            _activeList.Add(entry);
        }

        internal static void OnSharedBurstAnchored(int cloudUid, in Vec3 centerPosU, double updateTime)
        {
            if (!_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
                return;
            entry.State.PositionU = centerPosU;
            entry.State.LastUpdateTime = updateTime;
            entry.VanillaBurstAnchored = true;
        }

        internal static void OnSharedPreAnchorTick(
            int cloudUid,
            in ChaffCloudPhysicsState state,
            float effectiveRcsSqm,
            float ageSec,
            float dt,
            in Vec3 windVelU)
        {
            if (!_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
                return;
            entry.State = state;
            entry.LastEffectiveRcsSqm = effectiveRcsSqm;
            StepIrDecoy(entry, ageSec, dt, in windVelU);
        }

        internal static void OnSharedStepped(
            int cloudUid,
            in ChaffCloudPhysicsState state,
            float effectiveRcsSqm,
            bool vanillaBurstAnchored,
            float ageSec,
            float dt,
            in Vec3 windVelU,
            bool steppedRf)
        {
            if (!_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
                return;

            entry.State = state;
            entry.LastEffectiveRcsSqm = effectiveRcsSqm;
            entry.VanillaBurstAnchored = vanillaBurstAnchored;
            StepIrDecoy(entry, ageSec, dt, in windVelU);
        }

        private static void StepIrDecoy(ChaffCloudEntry entry, float ageSec, float rawDt, in Vec3 windVelU)
        {
            float dt = float.IsFinite(rawDt) ? Math.Min(Math.Max(0f, rawDt), 0.5f) : 0f;
            entry.IrBurnAgeSec = ageSec;
            if (entry.IrProfile.HasIrReturn)
            {
                if (dt > 0f)
                {
                    if (entry.IrProfile.DragCoeffPerSec > 0.01f)
                    {
                        float dragFactor = (float)Math.Exp(-entry.IrProfile.DragCoeffPerSec * dt);
                        float vx = windVelU.X + (entry.IrVelocityU.X - windVelU.X) * dragFactor;
                        float vz = windVelU.Z + (entry.IrVelocityU.Z - windVelU.Z) * dragFactor;
                        float vy = -entry.IrProfile.SinkSpeedMps * SpearUnits.UnityPerMeter;
                        entry.IrVelocityU = new Vec3(vx, vy, vz);
                        entry.IrPositionU = entry.IrPositionU + entry.IrVelocityU * dt;
                        if (entry.IrPositionU.Y < 0f)
                            entry.IrPositionU = new Vec3(entry.IrPositionU.X, 0f, entry.IrPositionU.Z);
                    }
                    else
                    {
                        float vy = -entry.IrProfile.SinkSpeedMps * SpearUnits.UnityPerMeter;
                        entry.IrVelocityU = new Vec3(windVelU.X, vy, windVelU.Z);
                        entry.IrPositionU = entry.IrPositionU + entry.IrVelocityU * dt;
                        if (entry.IrPositionU.Y < 0f)
                            entry.IrPositionU = new Vec3(entry.IrPositionU.X, 0f, entry.IrPositionU.Z);
                    }
                }

                IrSeekerPhysicsMath.ComputeDecoyBandIntensity(
                    in entry.IrProfile, ageSec, out entry.LastEffectiveIrMwir, out entry.LastEffectiveIrLwir);
            }
            else
            {
                entry.IrPositionU = entry.State.PositionU;
                entry.LastEffectiveIrMwir = 0f;
                entry.LastEffectiveIrLwir = 0f;
            }
        }

        internal static bool TryGetEntry(int cloudUid, out ChaffCloudEntry entry)
        {
            return _byUid.TryGetValue(cloudUid, out entry);
        }

        internal static void OnSharedRelocated(Vector3 deltaPos)
        {
            Vec3 delta = SeekerStateManager.ToVec3(deltaPos);
            for (int i = 0; i < _activeList.Count; i++)
            {
                ChaffCloudEntry entry = _activeList[i];
                if (entry.VanillaBurstAnchored && entry.Cloud != null && !entry.Cloud.IsDestroyed)
                {
                    Vector3 p = entry.Cloud.transform.position;
                    if (float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z) && p.y >= -100f)
                        entry.State.PositionU = SeekerStateManager.ToVec3(p);
                    else
                        entry.State.ApplyRelocation(in delta);
                }
                else
                {
                    entry.State.ApplyRelocation(in delta);
                }
                entry.IrPositionU = entry.IrPositionU + delta;
            }
        }

        internal static void Remove(int cloudUid)
        {
            ChaffCloudRegistry.Remove(cloudUid);
        }

        internal static void RemoveEntryOnly(int cloudUid)
        {
            if (!_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
                return;

            _byUid.Remove(cloudUid);
            for (int i = _activeList.Count - 1; i >= 0; i--)
            {
                if (_activeList[i].CloudUid == cloudUid)
                {
                    int last = _activeList.Count - 1;
                    _activeList[i] = _activeList[last];
                    _activeList.RemoveAt(last);
                    break;
                }
            }

            entry.Reset();
            if (_pool.Count < 128)
                _pool.Push(entry);
        }

        internal static void PruneDead()
        {
            ChaffCloudRegistry.PruneDead();
        }
    }
}
