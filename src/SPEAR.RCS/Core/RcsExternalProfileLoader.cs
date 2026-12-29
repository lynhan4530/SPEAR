#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace DynamicRcsMod.Core
{
    internal static class RcsExternalProfileLoader
    {
        private static object _directories;
        private static bool _enabled;
        private static bool _refreshRequested;
        internal static string Status { get; private set; } = "External RCS profiles pending";

        internal static void Reset()
        {
            _directories = null;
            _refreshRequested = false;
            RcsTables.External = new RcsExternalProfiles();
            StoreCatalogResolver.ClearCache();
            DynamicRcsManager.ClearAll();
        }

        // Called by the persistent overlay even when its window is closed. A refresh
        // can mutate the same list in place. Defer that reload until FileManager is done.
        internal static void Update()
        {
            if (!DynamicRcsPlugin.IsActive)
                return;
            if (_refreshRequested || _enabled != DynamicRcsConfig.EnableExternalProfiles.Value ||
                RcsTables.External.AllowOverrides != DynamicRcsConfig.AllowExternalOverrides.Value)
            {
                Reload();
                return;
            }

            if (!_enabled)
                return;
            var dirs = Singleton<FileManager>.InstanceExists() ? Singleton<FileManager>.Instance?.directories : null;
            if (!ReferenceEquals(_directories, dirs == null || dirs.Count == 0 ? null : dirs))
                Reload();
        }

        internal static void Reload(bool newMission = false)
        {
            _refreshRequested = false;
            _enabled = DynamicRcsConfig.EnableExternalProfiles.Value;
            bool allow = DynamicRcsConfig.AllowExternalOverrides.Value;
            _directories = null;
            if (newMission)
                DynamicRcsManager.ClearAll();

            try
            {
                var roots = new List<string>();
                if (_enabled && Singleton<FileManager>.InstanceExists())
                {
                    var dirs = Singleton<FileManager>.Instance?.directories;
                    if (dirs != null && dirs.Count != 0)
                    {
                        _directories = dirs;
                        for (int i = 0; i < dirs.Count; i++)
                        {
                            var item = dirs[i];
                            if (item?.IsChecked == true && item.Kind != LayerKind.Base && item.DirectoryInfo != null)
                                roots.Add(item.DirectoryInfo.FullName);
                        }
                    }
                }

                RcsExternalProfiles.Load(roots, allow);
                var profiles = RcsTables.External;
                Status = !_enabled ? "External RCS profiles disabled" :
                    _directories == null ? "External RCS profiles pending" :
                    $"External RCS: {profiles.Files} files, {profiles.Rules} rules, {profiles.Warnings.Count} warnings";
                DynamicRcsPlugin.Log?.LogInfo("[RCS] " + Status);
                foreach (string warning in profiles.Warnings)
                    DynamicRcsPlugin.Log?.LogWarning("[RCS] " + warning);
            }
            catch (Exception ex)
            {
                RcsTables.External = new RcsExternalProfiles { AllowOverrides = allow };
                Status = "External RCS profiles unavailable";
                RcsTables.External.Warnings.Add(ex.Message);
                DynamicRcsPlugin.Log?.LogWarning($"[RCS] {Status}: {ex}");
            }

            StoreCatalogResolver.ClearCache();
            if (!newMission)
            {
                try
                {
                    DynamicRcsManager.RecomputeAllProfiles();
                }
                catch (Exception ex)
                {
                    // Drop partially updated profiles so the next lookup rebuilds them.
                    DynamicRcsManager.ClearAll();
                    DynamicRcsPlugin.Log?.LogWarning($"[RCS] Profile recompute: {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(FileManager), nameof(FileManager.RefreshSearchDirectories))]
        internal static class DirectoryRefresh
        {
            private static void Postfix() => _refreshRequested = true;
        }

        [HarmonyPatch(typeof(ObjectsManager), nameof(ObjectsManager.Awake))]
        internal static class MissionStart
        {
            private static void Prefix() => Reload(newMission: true);
        }
    }
}
