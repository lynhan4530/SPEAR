using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using SeaPower;
using SPEAR.Game;

namespace SPEAR.Guns
{
    internal static class GunsPlugin
    {
        private const string Owner = "com.spear.seapower.guns";
        internal const string AwcHarmonyOwner = "com.rgreat.seapower.alternativeweaponscontrol";
        private static Harmony? _hooks;
        internal static ManualLogSource? Log;
        internal static bool Active => _hooks != null;

        internal static bool Initialize(ManualLogSource log, bool overrideOverlappingGunMods = true)
        {
            Log = log;
            try
            {
                if (typeof(WeaponSystemCIWS).Module.ModuleVersionId != new Guid("7da4c45c-2757-44ce-89cf-877006fe8545"))
                    throw new NotSupportedException("Unverified Sea Power assembly");
                CiwsMountState.VerifyBindings();
                DirectorCoordinator.VerifyBindings();
                CiwsTrackCoordinator.VerifyBindings();
                GunFeedCoordinator.VerifyBindings();
                ProjectileCoordinator.VerifyBindings();
                _hooks = PillarHooks.Install("Guns", Owner, typeof(GunsPlugin), log, new List<string>());
                if (_hooks == null) return false;
                if (overrideOverlappingGunMods)
                    ReclaimOverlappingGunControl(log);
                else
                    WarnIfOverlappingGunControlInstalled(log);
                PillarHooks.ReportActive("Guns", _hooks, log);
                return true;
            }
            catch (Exception ex)
            {
                // Even if Harmony fails while unwinding a broken third-party replacement,
                // no init hook can register a mount until the entire owner has installed.
                _hooks = null;
                try { new Harmony(Owner).UnpatchSelf(); }
                catch (Exception rollback) { log.LogError($"[Guns] Hook removal failed: {rollback}"); }
                log.LogError($"[Guns] Initialization failed: {ex}");
                return false;
            }
        }

        internal static int ReclaimOverlappingGunControl(ManualLogSource? log)
        {
            var unpatcher = new Harmony(Owner);
            int reclaimed = 0;

            MethodBase?[] dedicatedGunTargets =
            {
                AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate), Type.EmptyTypes),
                AccessTools.Method(typeof(WeaponSystemGun), "NeedsSpottingFire", Type.EmptyTypes),
                AccessTools.Method(typeof(WeaponSystemGun), "CanObserveFallOfShot", Type.EmptyTypes),
                AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.GetFireControlSensor), Type.EmptyTypes),
                AccessTools.Method(typeof(WeaponSystemGun), "activatePreLaunchGuidance")
            };

            foreach (var target in dedicatedGunTargets)
            {
                if (target == null || !HasPatchFromOwner(target, AwcHarmonyOwner))
                    continue;
                unpatcher.Unpatch(target, HarmonyPatchType.All, AwcHarmonyOwner);
                reclaimed++;
            }

            // On WeaponSystem.EndEngageTask(bool), AWC also installs unrelated missile-repeat hooks
            // (EndEngagePrefix). Yield only its gun director-channel hooks (EndTaskPrefix/EndTaskPostfix).
            var endEngageTask = AccessTools.Method(typeof(WeaponSystem), "EndEngageTask", new[] { typeof(bool) });
            if (endEngageTask != null)
            {
                var patchInfo = Harmony.GetPatchInfo(endEngageTask);
                if (patchInfo != null)
                {
                    var toRemove = new List<MethodInfo>();
                    CollectAwcEndTaskPatches(patchInfo.Prefixes, toRemove);
                    CollectAwcEndTaskPatches(patchInfo.Postfixes, toRemove);
                    foreach (var patchMethod in toRemove)
                    {
                        unpatcher.Unpatch(endEngageTask, patchMethod);
                        reclaimed++;
                    }
                }
            }

            if (reclaimed > 0)
            {
                log?.LogInfo(
                    $"[Guns] Took over naval gunnery fire control from AlternativeWeaponsControl " +
                    $"({reclaimed} overlapping hook(s) yielded; AWC UI, orders, and missile features preserved).");
            }
            return reclaimed;
        }

        private static bool HasPatchFromOwner(MethodBase target, string owner)
        {
            var patchInfo = Harmony.GetPatchInfo(target);
            if (patchInfo?.Owners == null) return false;
            foreach (var o in patchInfo.Owners)
            {
                if (string.Equals(o, owner, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void CollectAwcEndTaskPatches(IReadOnlyCollection<Patch>? patches, List<MethodInfo> destination)
        {
            if (patches == null) return;
            foreach (var p in patches)
            {
                if (p?.PatchMethod == null) continue;
                if (!string.Equals(p.owner, AwcHarmonyOwner, StringComparison.OrdinalIgnoreCase)) continue;
                string name = p.PatchMethod.Name;
                if (string.Equals(name, "EndTaskPrefix", StringComparison.Ordinal) ||
                    string.Equals(name, "EndTaskPostfix", StringComparison.Ordinal))
                {
                    destination.Add(p.PatchMethod);
                }
            }
        }

        private static void WarnIfOverlappingGunControlInstalled(ManualLogSource log)
        {
            var onUpdate = AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate), Type.EmptyTypes);
            if (onUpdate == null || !HasPatchFromOwner(onUpdate, AwcHarmonyOwner))
                return;
            log.LogWarning(
                "[Guns] AlternativeWeaponsControl also patches WeaponSystemGun.OnUpdate and may overwrite naval gunnery " +
                "solutions and spotting cadence. Enable [Guns] OverrideOverlappingGunMods = true in com.spear.seapower.cfg " +
                "or disable AWC's overlapping keys (BigGunsLocalSolution, LocalControlKeepsFiring, GunOneDirector, " +
                "GunChannelLimit, StrictEmconOpticalShare = 0).");
        }

        internal static void Shutdown()
        {
            var hooks = _hooks;
            _hooks = null;
            if (hooks == null) return;
            CiwsMountState.Clear();
            DirectorCoordinator.Clear();
            CiwsTrackCoordinator.Clear();
            GunFeedCoordinator.Clear();
            ProjectileCoordinator.Clear();
            hooks.UnpatchSelf();
            Log = null;
        }
    }
}
