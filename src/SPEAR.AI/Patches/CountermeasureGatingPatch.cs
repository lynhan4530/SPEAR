#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Enforces zero-GC honest countermeasure dispensing on [stable] Sea Power's
    /// WeaponSystemChaff.AutoRelease and ObjectBase.LaunchChaffAgainst:
    /// - Keeps WeaponSystemChaff.OnUpdate, Preflare, LayCorridor, DecoyBand, and reload state 100% intact.
    /// - Eliminates vanilla's per-tick Sort lambda allocation in AutoRelease.
    /// - Respects WeaponStatus.Hold and Globals._testIsUnitDefenseActive.
    /// - Enforces ReactionTime.SoftKillReadyAfter from first observed threat warning.
    /// - Requires strict sensor observability (RWR/MAWS, own PlottingTable track, or daylight visual lookout).
    /// - Matches dispenser capability (via IrDecoyCatalog + RfCountermeasureCatalog) to observable threat guidance.
    /// </summary>
    [HarmonyPatch]
    internal static class CountermeasureGatingPatch
    {
        private const int MaxAutoFlaresPerMissile = 4;

        private static readonly Dictionary<long, int> _autoFlaresAgainst = new Dictionary<long, int>(32);
        private static double _lastFlareTime = -1.0;

        internal static void ResetFlareBudget()
        {
            _autoFlaresAgainst.Clear();
            _lastFlareTime = -1.0;
        }

        [HarmonyPatch(typeof(WeaponSystemChaff), "AutoRelease")]
        [HarmonyPrefix]
        private static bool AutoReleasePrefix(WeaponSystemChaff __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            ObjectBase host = __instance._baseObject;
            if (host == null || !Globals._testIsUnitDefenseActive ||
                host._weaponStatus == ObjectBase.WeaponStatus.Hold ||
                __instance._ammoInUse?._ap == null)
            {
                return false;
            }

            float reactionRange = __instance._ammoInUse._ap._reactionRange;
            float reactionRangeSq = reactionRange * reactionRange;
            CountermeasureKind dispenser = AiObservationHelper.ClassifyDispenser(__instance._ammoInUse._ap, host.IsAirUnit);

            Missile nearest = FindNearestSuitableObservedMissile(
                host, dispenser, reactionRangeSq,
                out bool anyObserved,
                out ThreatGuidanceClass nearestClass);

            int mountIndex = host._obp?._chaffWeapons != null ? host._obp._chaffWeapons.IndexOf(__instance) : 0;
            if (mountIndex < 0) mountIndex = 0;
            int mountKey = AiRuntimeState.MakeMountKey(host, mountIndex);

            if (!anyObserved)
            {
                AiRuntimeState.ClearChaffFirstSeen(mountKey);
                return false;
            }

            double now = GameTime.missionElapsedTime;
            if (now < _lastFlareTime)
                ResetFlareBudget();
            _lastFlareTime = now;
            double firstSeen = AiRuntimeState.GetOrSetChaffFirstSeen(mountKey, now);
            bool softKillReady = ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), host);

            bool withinRange = nearest != null && __instance.InReactionRange(
                Vector3.Distance(host.getUnityPosition(), nearest.getUnityPosition()));

            if (!AiSafetyMath.IsCountermeasureDispenseAllowed(
                    weaponStatusIsHold: false,
                    softKillReady: softKillReady,
                    hasSuitableObservedThreat: anyObserved,
                    withinReactionRange: withinRange))
            {
                return false;
            }

            if (!Globals._realisticCountermeasures)
            {
                __instance.launchChaff(DecoyBand.Both);
                return false;
            }

            DecoyBand band = DecoyBand.Both;
            if (nearestClass == ThreatGuidanceClass.Rf)
            {
                band = DecoyBand.Chaff;
            }
            else if (nearestClass == ThreatGuidanceClass.Ir)
            {
                long budgetKey = ((long)mountKey << 32) ^ (uint)nearest.UniqueID;
                _autoFlaresAgainst.TryGetValue(budgetKey, out int fired);
                if (fired >= MaxAutoFlaresPerMissile)
                    return false;

                band = DecoyBand.Flare;
                if (__instance.launchChaff(band))
                {
                    _autoFlaresAgainst[budgetKey] = fired + 1;
                    if (_autoFlaresAgainst.Count > 64)
                        _autoFlaresAgainst.Clear();
                }
                return false;
            }

            __instance.launchChaff(band);
            return false;
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.LaunchChaffAgainst))]
        [HarmonyPrefix]
        private static bool LaunchChaffAgainstPrefix(ObjectBase __instance, Missile missile)
        {
            if (!AiPlugin.IsActive || __instance == null || missile == null)
                return true;

            if (__instance.IsDestroyed || !Globals._testIsUnitDefenseActive ||
                __instance._weaponStatus == ObjectBase.WeaponStatus.Hold)
            {
                return false;
            }

            if (!AiObservationHelper.IsMissileObservable(__instance, missile))
                return false;

            double now = GameTime.missionElapsedTime;
            double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(__instance.UniqueID, now);
            if (!ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), __instance))
                return false;

            List<WeaponSystemChaff> chaffSystems = __instance._obp?._chaffWeapons;
            if (chaffSystems == null || chaffSystems.Count == 0)
                return false;

            ThreatGuidanceClass threatClass = AiObservationHelper.ClassifyMissileThreat(__instance, missile);
            DecoyBand band = threatClass == ThreatGuidanceClass.Rf
                ? DecoyBand.Chaff
                : threatClass == ThreatGuidanceClass.Ir
                    ? DecoyBand.Flare
                    : DecoyBand.Both;

            float distUnity = (missile.getUnityPosition() - __instance.getUnityPosition()).magnitude;
            bool isAir = __instance.IsAirUnit;

            for (int i = 0; i < chaffSystems.Count; i++)
            {
                WeaponSystemChaff ws = chaffSystems[i];
                if (ws == null || ws.Inoperable.Value || ws._ammoInUse?._ap == null)
                    continue;

                CountermeasureKind dispenser = AiObservationHelper.ClassifyDispenser(ws._ammoInUse._ap, isAir);
                if (!AiSafetyMath.IsDispenserSuitableForThreat(dispenser, threatClass))
                    continue;

                if ((Globals._realisticCountermeasures || ws.InReactionRange(distUnity)) && ws.ReadyToLaunch(band))
                {
                    ws.launchChaff(band);
                }
            }

            return false;
        }

        private static Missile FindNearestSuitableObservedMissile(
            ObjectBase host,
            CountermeasureKind dispenser,
            float maxRangeSq,
            out bool anySuitableObserved,
            out ThreatGuidanceClass nearestClass)
        {
            anySuitableObserved = false;
            nearestClass = ThreatGuidanceClass.Unknown;
            if (host == null || dispenser == CountermeasureKind.None)
                return null;

            Vector3 hostPos = host.transform.position;
            Missile best = null;
            float bestDistSq = float.PositiveInfinity;

            List<ObjectBase> threats = host._threats;
            if (threats != null)
            {
                for (int i = 0; i < threats.Count; i++)
                {
                    if (threats[i] is not Missile m || m.IsDestroyed)
                        continue;

                    if (!AiObservationHelper.IsMissileObservable(host, m))
                        continue;

                    ThreatGuidanceClass threatClass = AiObservationHelper.ClassifyMissileThreat(host, m);
                    if (!AiSafetyMath.IsDispenserSuitableForThreat(dispenser, threatClass))
                        continue;

                    anySuitableObserved = true;
                    float distSq = (m.transform.position - hostPos).sqrMagnitude;
                    if (distSq <= maxRangeSq && distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        best = m;
                        nearestClass = threatClass;
                    }
                }
            }

            if (AiObservationHelper.IsEwWarningActive &&
                EwWarningManager.TryGetMostUrgentMissileThreat(
                    host, out Missile ewMissile, out WarningThreatState ewState, out _, out _))
            {
                if (ewMissile != null && !ewMissile.IsDestroyed)
                {
                    ThreatGuidanceClass threatClass = ewState == WarningThreatState.Pitbull
                        ? ThreatGuidanceClass.Rf
                        : AiObservationHelper.ClassifyMissileThreat(host, ewMissile);

                    if (AiSafetyMath.IsDispenserSuitableForThreat(dispenser, threatClass))
                    {
                        anySuitableObserved = true;
                        float distSq = (ewMissile.transform.position - hostPos).sqrMagnitude;
                        if (distSq <= maxRangeSq && distSq < bestDistSq)
                        {
                            best = ewMissile;
                            nearestClass = threatClass;
                        }
                    }
                }
            }

            return best;
        }
    }
}
