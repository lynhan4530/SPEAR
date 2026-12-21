#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Isolates per-shot visual-backup guidance penalties from the launcher's shared magazine
    /// AmmunitionParameters instance.
    ///
    /// Vanilla WeaponContainer.launch / LaunchFromMagazine writes
    /// weaponBase._ap._guidanceSystemPenalty = guidanceSystemPenalty directly onto the shared
    /// magazine AmmunitionParameters object, causing ObjectBase.AddEngagementIssues to show
    /// "Backup sensor" (and Utils.GetInterceptionChance to subtract the penalty) on hover tooltips
    /// for every subsequent target until another radar-cued shot overwrites it, and letting a
    /// subsequent radar-cued shot wipe out an in-flight visual-backup missile's penalty.
    /// </summary>
    internal static class GuidancePenaltyIsolation
    {
        internal struct LaunchPenaltyScope
        {
            public bool Active;
            public bool FailedLaunch;
            public float LaunchPenalty;
            public float SavedPenalty;
            public AmmunitionParameters OriginalAp;
        }

        internal struct ScopeToken
        {
            public bool Pushed;
            public LaunchPenaltyScope Previous;
        }

        private static readonly MethodInfo MemberwiseCloneMethod =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        [ThreadStatic]
        private static LaunchPenaltyScope _activeScope;

        internal static void BeginScope(
            AmmunitionParameters originalAp,
            float launchPenalty,
            bool failedLaunch,
            out ScopeToken token)
        {
            if (originalAp == null)
            {
                token = default;
                return;
            }

            token = new ScopeToken
            {
                Pushed = true,
                Previous = _activeScope
            };

            _activeScope = new LaunchPenaltyScope
            {
                Active = true,
                FailedLaunch = failedLaunch,
                LaunchPenalty = launchPenalty,
                SavedPenalty = originalAp._guidanceSystemPenalty,
                OriginalAp = originalAp
            };
        }

        internal static void EndScope(in ScopeToken token)
        {
            if (!token.Pushed)
                return;

            LaunchPenaltyScope current = _activeScope;
            _activeScope = token.Previous;

            if (current.Active && current.OriginalAp != null)
            {
                current.OriginalAp._guidanceSystemPenalty = current.SavedPenalty;
            }
        }

        internal static void IsolateWeaponApIfNeeded(WeaponBase weapon)
        {
            LaunchPenaltyScope scope = _activeScope;
            if (!scope.Active || scope.FailedLaunch || weapon == null || scope.OriginalAp == null)
                return;

            if (!ReferenceEquals(weapon._ap, scope.OriginalAp))
                return;

            if (!RadarTrackingMath.ShouldIsolateGuidancePenalty(scope.SavedPenalty, scope.LaunchPenalty))
                return;

            AmmunitionParameters cloned = CloneParameters(scope.OriginalAp);
            if (cloned == null)
                return;

            cloned._guidanceSystemPenalty = scope.LaunchPenalty;
            weapon._ap = cloned;
        }

        private static AmmunitionParameters CloneParameters(AmmunitionParameters source)
        {
            if (source == null || MemberwiseCloneMethod == null)
                return null;

            try
            {
                return MemberwiseCloneMethod.Invoke(source, null) as AmmunitionParameters;
            }
            catch (Exception ex)
            {
                RadarPlugin.Log?.LogWarning($"[Radar] Failed to clone AmmunitionParameters for guidance penalty isolation: {ex.Message}");
                return null;
            }
        }
    }

    [HarmonyPatch(typeof(WeaponContainer), nameof(WeaponContainer.launch))]
    internal static class WeaponContainerLaunchPenaltyPatch
    {
        [HarmonyPrefix]
        private static void Prefix(
            WeaponContainer __instance,
            float guidanceSystemPenalty,
            string requestedAmmo,
            bool failedLaunch,
            out GuidancePenaltyIsolation.ScopeToken __state)
        {
            __state = default;
            if (!RadarPlugin.IsActive || __instance == null || __instance._weapons == null || __instance._weapons.Count == 0)
                return;

            int index = 0;
            if (!string.IsNullOrEmpty(requestedAmmo))
            {
                index = -1;
                for (int i = 0; i < __instance._weapons.Count; i++)
                {
                    WeaponBase candidate = __instance._weapons[i];
                    if (candidate?._ap != null && candidate._ap._ammunitionFileName == requestedAmmo)
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0)
                    return;
            }

            WeaponBase weapon = __instance._weapons[index];
            if (weapon == null || weapon._ap == null || weapon.isLaunched())
                return;

            GuidancePenaltyIsolation.BeginScope(weapon._ap, guidanceSystemPenalty, failedLaunch, out __state);
            GuidancePenaltyIsolation.IsolateWeaponApIfNeeded(weapon);
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, GuidancePenaltyIsolation.ScopeToken __state)
        {
            GuidancePenaltyIsolation.EndScope(in __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponContainer), nameof(WeaponContainer.LaunchFromMagazine))]
    internal static class WeaponContainerLaunchFromMagazinePenaltyPatch
    {
        private static readonly AccessTools.FieldRef<WeaponAttacher, WeaponParameters> RefVwp =
            AccessTools.FieldRefAccess<WeaponAttacher, WeaponParameters>("_vwp");

        [HarmonyPrefix]
        private static void Prefix(
            WeaponContainer __instance,
            string requestedAmmo,
            float guidanceSystemPenalty,
            bool failedLaunch,
            out GuidancePenaltyIsolation.ScopeToken __state)
        {
            __state = default;
            if (!RadarPlugin.IsActive || __instance == null || string.IsNullOrEmpty(requestedAmmo))
                return;

            WeaponParameters vwp = RefVwp != null ? RefVwp(__instance) : __instance._weaponSystem?._vwp;
            WeaponMagazineSystem mag = vwp?._associatedMagazine;
            if (mag == null || __instance.ReadyCellIndex() < 0)
                return;

            Ammunition ammo = mag.getAmmunitionByName(requestedAmmo);
            if (ammo?._ap == null || mag.getAmmunitionCount(requestedAmmo) <= 0)
                return;

            GuidancePenaltyIsolation.BeginScope(ammo._ap, guidanceSystemPenalty, failedLaunch, out __state);
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, GuidancePenaltyIsolation.ScopeToken __state)
        {
            GuidancePenaltyIsolation.EndScope(in __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponBase), nameof(WeaponBase.Container_Launch))]
    internal static class WeaponBaseContainerLaunchPenaltyPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WeaponBase __instance)
        {
            if (!RadarPlugin.IsActive)
                return;

            GuidancePenaltyIsolation.IsolateWeaponApIfNeeded(__instance);
        }
    }
}
