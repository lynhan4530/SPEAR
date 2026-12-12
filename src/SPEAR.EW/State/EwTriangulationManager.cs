#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using Unity.Entities;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal struct TriangulatedFixRecord
    {
        internal int JamHostId;
        internal string JamHostName;
        internal GeoPosition FixGeo;
        internal float RangeErrorNm;
        internal float BearingErrorDeg;
        internal float MaxCrossAngleDeg;
        internal float Gdop;
        internal int ReceiverCount;
        internal double Timestamp;
    }

    internal struct TriangulationStrobeLine
    {
        internal GeoPosition ReceiverGeo;
        internal GeoPosition FixGeo;
    }

    internal static class EwTriangulationManager
    {
        private const float RadToDeg = 57.29578f;
        private const float DegToRad = 0.017453292f;
        private const double TickIntervalSeconds = 1.5;
        private const int MaxReceiversPerCluster = 8;

        private static readonly StrobeObservation[] _obsScratch = new StrobeObservation[MaxReceiversPerCluster];
        private static readonly ObjectBase[] _rxScratch = new ObjectBase[MaxReceiversPerCluster];
        private static readonly SensorSystemESM[] _rxEsmScratch = new SensorSystemESM[MaxReceiversPerCluster];
        private static readonly bool[] _rxJammedScratch = new bool[MaxReceiversPerCluster];
        private static readonly ObjectBase[] _clusterRx = new ObjectBase[MaxReceiversPerCluster];

        private static readonly List<ObjectBase> _uniqueJamHosts = new List<ObjectBase>(32);
        private static readonly List<ObjectBase> _tfUnitsScratch = new List<ObjectBase>(64);
        private static readonly List<TriangulatedFixRecord> _playerFixes = new List<TriangulatedFixRecord>(16);
        private static readonly List<TriangulationStrobeLine> _playerStrobes = new List<TriangulationStrobeLine>(32);

        private static double _lastTickTime = -10.0;

        internal static int TotalTriangulatedFixesEmitted { get; private set; }

        internal static void Tick(double missionTime)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableStrobeTriangulation)
            {
                _playerFixes.Clear();
                _playerStrobes.Clear();
                return;
            }

            if (GameTime.IsPaused())
                return;

            if (missionTime >= _lastTickTime && missionTime - _lastTickTime < TickIntervalSeconds)
                return;

            _lastTickTime = missionTime;
            _playerFixes.Clear();
            _playerStrobes.Clear();

            List<SensorSystemECM> activeJammers = EwJammerRegistry.ActiveJammers;
            if (activeJammers.Count == 0)
                return;

            _uniqueJamHosts.Clear();
            for (int i = 0; i < activeJammers.Count; i++)
            {
                SensorSystemECM ecm = activeJammers[i];
                ObjectBase host = ecm?._baseObject;
                if (host == null || host.IsDestroyed || _uniqueJamHosts.Contains(host))
                    continue;
                _uniqueJamHosts.Add(host);
            }

            if (_uniqueJamHosts.Count == 0)
                return;

            List<Taskforce> taskforces = Singleton<TaskforceManager>.Instance?._taskForces;
            if (taskforces == null)
                return;

            Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null)
                return;

            for (int t = 0; t < taskforces.Count; t++)
            {
                Taskforce tf = taskforces[t];
                if (tf == null)
                    continue;

                CollectTaskforceUnits(tf, _tfUnitsScratch);
                if (_tfUnitsScratch.Count < 2)
                    continue;

                bool isPlayerTf = tf == Globals._playerTaskforce || tf.Side == Taskforce.TfType.Player;

                for (int j = 0; j < _uniqueJamHosts.Count; j++)
                {
                    ObjectBase jamHost = _uniqueJamHosts[j];
                    if (jamHost._taskforce == tf)
                        continue;

                    ProcessJammerForTaskforce(world, tf, isPlayerTf, jamHost, missionTime);
                }
            }
        }

        internal static void CopyPlayerTelemetry(
            List<TriangulatedFixRecord> fixesInto,
            List<TriangulationStrobeLine> strobesInto,
            int maxFixes,
            int maxStrobes)
        {
            if (fixesInto != null)
            {
                fixesInto.Clear();
                for (int i = 0; i < _playerFixes.Count && fixesInto.Count < maxFixes; i++)
                    fixesInto.Add(_playerFixes[i]);
            }

            if (strobesInto != null)
            {
                strobesInto.Clear();
                for (int i = 0; i < _playerStrobes.Count && strobesInto.Count < maxStrobes; i++)
                    strobesInto.Add(_playerStrobes[i]);
            }
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;
            int uid = unit.UniqueID;
            for (int i = _playerFixes.Count - 1; i >= 0; i--)
            {
                if (_playerFixes[i].JamHostId == uid)
                    _playerFixes.RemoveAt(i);
            }
        }

        private static void CollectTaskforceUnits(Taskforce tf, List<ObjectBase> into)
        {
            into.Clear();
            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                {
                    ObjectBase u = tf._taskforceVessels[i];
                    if (u != null && !u.IsDestroyed && !u.isSubmerged())
                        into.Add(u);
                }
            }
            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    ObjectBase u = tf._taskforceAircraft[i];
                    if (u != null && !u.IsDestroyed)
                        into.Add(u);
                }
            }
            if (tf._taskforceHelicopters != null)
            {
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++)
                {
                    ObjectBase u = tf._taskforceHelicopters[i];
                    if (u != null && !u.IsDestroyed)
                        into.Add(u);
                }
            }
        }

        private static void ProcessJammerForTaskforce(
            Unity.Entities.World world,
            Taskforce tf,
            bool isPlayerTf,
            ObjectBase jamHost,
            double missionTime)
        {
            int rxCount = 0;
            for (int i = 0; i < _tfUnitsScratch.Count && rxCount < MaxReceiversPerCluster; i++)
            {
                ObjectBase u = _tfUnitsScratch[i];
                if (!DoesUnitObserveJammer(u, jamHost, out SensorSystemESM esmSys, out bool isJammedByHost))
                    continue;

                _rxScratch[rxCount] = u;
                _rxEsmScratch[rxCount] = esmSys;
                _rxJammedScratch[rxCount] = isJammedByHost;
                rxCount++;
            }

            if (rxCount < 2)
                return;

            // Select the largest mutually-networked receiver cluster (respecting CecMod tier, reach, and Phase 4 datalink jamming)
            int bestAnchorIdx = -1;
            int bestClusterCount = 0;
            for (int a = 0; a < rxCount; a++)
            {
                ObjectBase anchorCandidate = _rxScratch[a];
                if (anchorCandidate.PlottingTable == null)
                    continue;

                int cCount = 1;
                for (int b = 0; b < rxCount; b++)
                {
                    if (a == b)
                        continue;
                    float distUnity = Vector3.Distance(anchorCandidate.transform.position, _rxScratch[b].transform.position);
                    if (CecEwBridge.CanShareNetworkTracks(anchorCandidate, _rxScratch[b], distUnity))
                        cCount++;
                }

                if (cCount >= 2 && cCount > bestClusterCount)
                {
                    bestClusterCount = cCount;
                    bestAnchorIdx = a;
                }
            }

            if (bestAnchorIdx < 0)
                return;

            ObjectBase anchor = _rxScratch[bestAnchorIdx];
            SensorSystemESM anchorEsm = _rxEsmScratch[bestAnchorIdx];
            bool anyHostileJammed = _rxJammedScratch[bestAnchorIdx];

            int obsCount = 0;
            _clusterRx[obsCount] = anchor;
            _obsScratch[obsCount++] = BuildStrobeObservation(anchor, anchorEsm, jamHost, missionTime);

            for (int b = 0; b < rxCount && obsCount < MaxReceiversPerCluster; b++)
            {
                if (b == bestAnchorIdx)
                    continue;
                ObjectBase peer = _rxScratch[b];
                float distUnity = Vector3.Distance(anchor.transform.position, peer.transform.position);
                if (!CecEwBridge.CanShareNetworkTracks(anchor, peer, distUnity))
                    continue;

                if (_rxJammedScratch[b])
                    anyHostileJammed = true;

                _clusterRx[obsCount] = peer;
                _obsScratch[obsCount++] = BuildStrobeObservation(peer, _rxEsmScratch[b], jamHost, missionTime);
            }

            if (obsCount < 2)
                return;

            double anchorX = anchor.transform.position.x * EwPhysicsMath.UnityToMeters;
            double anchorZ = anchor.transform.position.z * EwPhysicsMath.UnityToMeters;

            TriangulationSolution sol = NetworkEwMath.SolveStrobeTriangulation(_obsScratch, obsCount, anchorX, anchorZ);
            if (!sol.Valid)
                return;

            double dxM = sol.FixX - anchorX;
            double dzM = sol.FixZ - anchorZ;
            float rangeFromAnchorM = (float)Math.Sqrt(dxM * dxM + dzM * dzM);

            // Guard against crisp-pin promotion in VehiclePositionUpdate (MajorStdDev^2 <= 10000 m^2)
            float bearStdRad = Mathf.Sqrt(sol.BearingErrorDeg) * DegToRad / 3.464f;
            float crossVar = rangeFromAnchorM * rangeFromAnchorM * bearStdRad * bearStdRad;
            float clampedRangeErrM = Math.Max(sol.RangeErrorMeters, 800f);
            if (crossVar <= 10500f)
                clampedRangeErrM = Math.Max(clampedRangeErrM, 10500f);

            float fixBearingDeg = Mathf.Atan2((float)dxM, (float)dzM) * RadToDeg;
            if (fixBearingDeg < 0f)
                fixBearingDeg += 360f;

            Entity sensorEntity = anchorEsm != null ? anchorEsm.InstanceEntity : Entity.Null;
            string sensorName = anchorEsm != null ? anchorEsm.DisplayName.Value : "EW Triangulation";

            Entity trackEntity = TrackComponent.MakeEmptyTrack(
                world,
                anchor,
                jamHost,
                sensorName,
                SensorSystem.SensorType.ESM,
                sensorEntity,
                typeof(TrackComponent),
                typeof(TrackBearing),
                typeof(TrackRangeInMeters),
                typeof(DetectedSignature));

            EntityManager em = world.EntityManager;
            em.SetComponentData(trackEntity, new TrackBearing
            {
                Estimate = new PointEstimate
                {
                    Estimate = fixBearingDeg,
                    Error = sol.BearingErrorDeg
                }
            });
            em.SetComponentData(trackEntity, new TrackRangeInMeters
            {
                Estimate = new PointEstimate
                {
                    Estimate = rangeFromAnchorM,
                    Error = clampedRangeErrM
                }
            });

            if (anyHostileJammed && jamHost._taskforce != null)
            {
                em.AddComponentData(trackEntity, new DetectedSide(jamHost._taskforce.Entity));
            }

            // A position fix carries only knowledge the anchor has already earned.
            bool classified = EwPassiveIntercepts.HasClassification(anchor, jamHost.Entity);
            em.AddComponentData(trackEntity, new IncomingSignalData
            {
                _sensorType = SensorSystem.SensorType.ESM,
                _contactType = classified ? Patches.EsmInterceptPatch.ClassifiedSignal : Patches.EsmInterceptPatch.UnknownSignal,
                _incomingSignalValue = 1000.0
            });

            anchor.PlottingTable.OnNext(trackEntity);
            TotalTriangulatedFixesEmitted++;

            if (isPlayerTf)
            {
                GeoPosition fixGeo = Utils.worldPositionFromUnityToLongLat(
                    new Vector3((float)(sol.FixX / EwPhysicsMath.UnityToMeters), 0f, (float)(sol.FixZ / EwPhysicsMath.UnityToMeters)),
                    Globals._currentCenterTile);

                _playerFixes.Add(new TriangulatedFixRecord
                {
                    JamHostId = jamHost.UniqueID,
                    JamHostName = EwPassiveIntercepts.HasPlatformIdentity(anchor, jamHost)
                        ? jamHost.DisplayNameShort : classified ? "Jammer classified" : "Unknown jammer",
                    FixGeo = fixGeo,
                    RangeErrorNm = clampedRangeErrM / 1852.0f,
                    BearingErrorDeg = sol.BearingErrorDeg,
                    MaxCrossAngleDeg = sol.MaxCrossAngleDeg,
                    Gdop = sol.Gdop,
                    ReceiverCount = obsCount,
                    Timestamp = missionTime
                });

                for (int r = 0; r < obsCount; r++)
                {
                    _playerStrobes.Add(new TriangulationStrobeLine
                    {
                        ReceiverGeo = _clusterRx[r].Position.Value,
                        FixGeo = fixGeo
                    });
                }
            }
        }

        private static bool DoesUnitObserveJammer(
            ObjectBase unit,
            ObjectBase jamHost,
            out SensorSystemESM esmSystem,
            out bool isJammedByHost)
        {
            esmSystem = null;
            isJammedByHost = false;

            if (unit == null || unit.IsDestroyed || unit._obp == null)
                return false;

            var jammingMe = unit._ECMSystemsTryingToJamMe;
            if (jammingMe != null)
            {
                for (int i = 0; i < jammingMe.Count; i++)
                {
                    SensorSystemECM e = jammingMe[i];
                    if (e != null && e._baseObject == jamHost && EwUnitStateManager.IsJammerRadiatingNoise(e))
                    {
                        isJammedByHost = true;
                        break;
                    }
                }
            }

            var esms = unit._obp._esmSystems;
            bool esmDetectsHost = false;
            if (esms != null)
            {
                for (int i = 0; i < esms.Count; i++)
                {
                    SensorSystemESM s = esms[i];
                    if (s == null || s.IsDestroyed || s.Inoperable.Value || !EwUnitStateManager.IsSensorEffectivelyOn(s))
                        continue;
                    if (s._esm?._ep == null || s._esm._ep._isRWR)
                        continue;

                    if (esmSystem == null)
                        esmSystem = s;

                    if (s._detectedObjects != null && s._detectedObjects.Contains(jamHost))
                    {
                        esmSystem = s;
                        esmDetectsHost = true;
                        break;
                    }
                }
            }

            return isJammedByHost || esmDetectsHost;
        }

        private static StrobeObservation BuildStrobeObservation(
            ObjectBase rx,
            SensorSystemESM esm,
            ObjectBase jamHost,
            double missionTime)
        {
            double rxX = rx.transform.position.x * EwPhysicsMath.UnityToMeters;
            double rxZ = rx.transform.position.z * EwPhysicsMath.UnityToMeters;
            double dx = jamHost.transform.position.x * EwPhysicsMath.UnityToMeters - rxX;
            double dz = jamHost.transform.position.z * EwPhysicsMath.UnityToMeters - rxZ;

            float resDeg = 6.0f;
            if (esm?._esm?._ep != null)
            {
                resDeg = Mathf.Clamp(esm._esm._ep._angularResolutionDegrees, 1.0f, 8.0f);
            }

            double sigmaRad = resDeg * DegToRad;
            double jitter = Math.Sin(missionTime * 0.13 + rx.UniqueID * 1.7) * 0.25 * sigmaRad;
            double trueBearingRad = Math.Atan2(dx, dz);

            return new StrobeObservation
            {
                RxX = rxX,
                RxZ = rxZ,
                BearingRad = trueBearingRad + jitter,
                BearingStdDevRad = sigmaRad
            };
        }
    }
}
