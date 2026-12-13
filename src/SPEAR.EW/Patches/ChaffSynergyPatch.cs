#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(SeekerBase), "CheckCountermeasureLock", new[] { typeof(ObjectBase) })]
    internal static class ChaffSynergyPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SeekerBase, double> RefCountermeasureCheckTime =
            AccessTools.FieldRefAccess<SeekerBase, double>("_countermeasureCheckTime");

        [HarmonyPrefix]
        private static bool Prefix(SeekerBase __instance, ObjectBase obj, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableChaffJammerSynergy || __instance == null || obj == null)
                return true;

            // STRICT SP_DynamicIR ISOLATION: NEVER touch IRSeeker or IRHoming.
            if (__instance is IRSeeker || __instance._guidanceType == AmmunitionParameters.GuidanceType.IRHoming)
                return true;

            // Filter strictly to RF seekers (ARH, SARH, RadioCommand).
            if (!EwTerminalState.IsStrictRfSeeker(__instance))
                return true;

            // Let non-countermeasure contacts (vessels, aircraft, etc.) pass straight through as true.
            if (obj._type != ObjectBase.ObjectType.Chaff && obj._type != ObjectBase.ObjectType.Decoy)
                return true;

            if (__instance._ap == null || RefSeekerAmmo == null || RefCountermeasureCheckTime == null)
                return true;

            if (__instance._ap._antiChaffBonus > 0.999f)
            {
                __result = false;
                return false;
            }

            if (obj == __instance._lockedOnCountermeasure)
            {
                __result = true;
                return false;
            }

            WeaponBase ammoObj = RefSeekerAmmo(__instance);
            if (ammoObj is not Missile missile)
                return true;

            // Dual-mode ARMs (e.g. AGM-88E AARGM) must not suffer jammer-boosted chaff seduction;
            // let native chaff handling resolve passive chaff if the target goes dark.
            if (EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
                return true;

            // Respect ExtendedGuidance's physical chaff cloud solver for EG-managed missiles.
            if (EgEwBridge.IsMissileManagedByEg(missile))
                return true;

            if (obj is not WeaponBase decoyWeapon || decoyWeapon._ap == null)
                return true;

            CachedMissileMeta missileMeta = EwTerminalState.GetOrCreateMissileMeta(__instance._ap);
            MissileEwProfile profile = missileMeta != null
                ? missileMeta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            float deceptionPull = 0f;
            float noiseDeg = 0f;
            if (EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord rec))
            {
                deceptionPull = rec.DeceptionPullLevel;
                noiseDeg = rec.NoiseDegradationLevel;
            }

            // If target is actively jamming right now even before TerminalApproach ramped up, grant initial synergy floor.
            if (deceptionPull < 0.25f)
            {
                ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
                if (target != null && HasActiveCoBandDefensiveEcm(target, missile))
                {
                    deceptionPull = Mathf.Max(deceptionPull, 0.30f);
                }
            }

            // Active deceptive gate-walk forces re-acquisition, shortening vanilla's 35s chaff lockout to 4s.
            double cooldownSec = deceptionPull > 0.15f ? 4.0 : 35.0;
            double lastCheck = RefCountermeasureCheckTime(__instance);
            double now = GameTime.missionElapsedTime;
            if (now - lastCheck < cooldownSec)
            {
                AddIgnoredZeroGc(__instance._ignoredObjects, obj);
                __result = false;
                return false;
            }

            RefCountermeasureCheckTime(__instance) = now;

            if (DM._chaffOverride == 1)
            {
                ApplyCountermeasureLock(__instance, missile, obj, decoyWeapon, 1f, 0f, deceptionPull, "chaff override");
                __result = true;
                return false;
            }

            if (DM._chaffOverride == 2)
            {
                RejectCountermeasure(__instance, obj);
                __result = false;
                return false;
            }

            CachedMissileMeta decoyMeta = EwTerminalState.GetOrCreateMissileMeta(decoyWeapon._ap);
            bool isPoweredDecoy = obj._type == ObjectBase.ObjectType.Decoy ||
                                  (decoyMeta != null && decoyMeta.IsPoweredRfDecoy);

            float baseSpoof = decoyWeapon._ap._decoySpoofChance;
            if (baseSpoof > 1.0f)
                baseSpoof = 0.95f;

            float spoofChance = TerminalEwMath.ComputeChaffSynergySpoofChance(
                baseSpoof,
                __instance._ap._antiChaffBonus,
                deceptionPull,
                noiseDeg,
                in profile,
                isPoweredDecoy);

            // 100% symmetrical Player/AI roll (no vanilla player-only _playerMissilesSpoofed override).
            float roll = (float)Globals._rnd.NextDouble();
            if (roll < spoofChance)
            {
                ApplyCountermeasureLock(__instance, missile, obj, decoyWeapon, spoofChance, roll, deceptionPull, null);
                if (deceptionPull > 0.10f || noiseDeg > 0.10f)
                {
                    EwTerminalState.TotalChaffSynergySpoofs++;
                }
                __result = true;
                return false;
            }

            RejectCountermeasure(__instance, obj);
            __result = false;
            return false;
        }

        private static void ApplyCountermeasureLock(
            SeekerBase seeker,
            Missile missile,
            ObjectBase obj,
            WeaponBase decoyWeapon,
            float chance,
            float roll,
            float deceptionPull,
            string reasonOverride)
        {
            seeker._lockedOnCountermeasure = obj;
            seeker._keepTarget = false;
            seeker._firstLockedOnTarget = null;
            missile._wasSpoofed = true;

            missile._taskforce?.RecordWeaponChaffed(missile);

            if (reasonOverride != null)
            {
                DM.Log($"<color=cyan>SPOOF</color>: {missile.FullIDData()} locked onto {decoyWeapon.getUIDAndName()} ({reasonOverride})", DM.EventLogFilters.Chaff);
            }
            else if (deceptionPull > 0.10f)
            {
                DM.Log(
                    $"<color=cyan>JAM+CHAFF SYNERGY</color>: {missile.FullIDData()} seduced by {decoyWeapon.getUIDAndName()} " +
                    $"(pull={deceptionPull * 100f:0}%, roll {roll:0.00} < {chance:0.00})",
                    DM.EventLogFilters.Chaff);
            }
            else
            {
                DM.Log(
                    $"<color=cyan>SPOOF</color>: {missile.FullIDData()} seduced by {decoyWeapon.getUIDAndName()} (roll {roll:0.00} < {chance:0.00})",
                    DM.EventLogFilters.Chaff);
            }
        }

        private static void RejectCountermeasure(SeekerBase seeker, ObjectBase obj)
        {
            PruneNullsZeroGc(seeker._ignoredObjects);
            AddIgnoredZeroGc(seeker._ignoredObjects, obj);
            seeker._lockedOnCountermeasure = null;
        }

        private static void PruneNullsZeroGc(List<ObjectBase> list)
        {
            if (list == null)
                return;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null)
                    list.RemoveAt(i);
            }
        }

        private static void AddIgnoredZeroGc(List<ObjectBase> list, ObjectBase obj)
        {
            if (list == null || obj == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == obj)
                    return;
            }
            list.Add(obj);
        }

        internal static bool HasActiveCoBandDefensiveEcm(ObjectBase target, Missile missile)
        {
            List<SensorSystemECM> ecms = target._obp?._ecmSystems;
            if (ecms == null || ecms.Count == 0)
                return false;

            Globals.Frequency freq = TerminalMissileJammingPatch.ResolveMissileRfFrequency(missile);
            if (freq == Globals.Frequency.Undefined)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (ecm == null || CarrierLaunchStandby.IsSilent(ecm) ||
                    EwReceiverModel.InPause(ecm) ||
                    !EwUnitStateManager.IsSensorEffectivelyOn(ecm) || ecm._ecm?._ep == null)
                    continue;

                ECMParameters ep = ecm._ecm._ep;
                if ((ep._type == ECMParameters.ECMType.Defensive || ep._type == ECMParameters.ECMType.Universal) &&
                    ep._frequencies.Contains(freq))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
