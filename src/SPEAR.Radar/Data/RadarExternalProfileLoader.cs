#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar.State;

namespace SPEAR.Radar.Data
{
    internal static class RadarExternalProfileLoader
    {
        private static object _loadedDirectories;
        internal static RadarExternalLoadSummary Summary { get; private set; } = new RadarExternalLoadSummary();
        internal static string Status { get; private set; } = "External profiles pending";

        internal static void Reset()
        {
            _loadedDirectories = null;
            RadarStateManager.Catalog.ResetExternalEntries();
            RadarStateManager.ClearRadarMetaCache();
            Summary = new RadarExternalLoadSummary
            {
                Enabled = RadarConfig.EnableExternalProfiles,
                AllowOverrides = RadarConfig.AllowExternalOverrides
            };
            Status = Summary.Enabled ? "External profiles pending" : Summary.ToString();
        }

        internal static void EnsureLoaded()
        {
            if (Summary.Enabled != RadarConfig.EnableExternalProfiles ||
                Summary.AllowOverrides != RadarConfig.AllowExternalOverrides)
            {
                Reset();
            }

            if (!Summary.Enabled || !Singleton<FileManager>.InstanceExists())
                return;

            var dirs = Singleton<FileManager>.Instance?.directories;
            if (dirs != null && dirs.Count != 0 && !ReferenceEquals(_loadedDirectories, dirs))
                Reload();
        }

        internal static void Reload()
        {
            Reset();
            if (!Summary.Enabled || !Singleton<FileManager>.InstanceExists())
                return;

            var dirs = Singleton<FileManager>.Instance?.directories;
            if (dirs == null || dirs.Count == 0)
                return;

            _loadedDirectories = dirs;
            var sources = new List<RadarExternalIniSource>();
            var warnings = new List<string>();
            int scanned = 0;

            void Read(string root, string path)
            {
                if (path.EndsWith(".template.ini", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                    return;
                try
                {
                    sources.Add(new RadarExternalIniSource(root, path, File.ReadAllText(path)));
                }
                catch (Exception ex)
                {
                    warnings.Add(path + " " + ex.Message);
                }
            }

            for (int i = dirs.Count - 1; i >= 0; i--)
            {
                var entry = dirs[i];
                if (entry?.IsChecked != true || entry.DirectoryInfo == null)
                    continue;
                scanned++;
                try
                {
                    string root = entry.DirectoryInfo.FullName;
                    Read(root, Path.Combine(root, "radar_profiles.ini"));
                    string folder = Path.Combine(root, "radar");
                    if (!Directory.Exists(folder))
                        continue;
                    string[] paths = Directory.GetFiles(folder, "*.ini");
                    Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
                    for (int p = 0; p < paths.Length; p++)
                        Read(root, paths[p]);
                }
                catch (Exception ex)
                {
                    warnings.Add(entry.DirectoryInfo + " " + ex.Message);
                }
            }

            Summary = RadarExternalProfileParser.ParseAndApply(
                RadarStateManager.Catalog,
                sources,
                RadarConfig.AllowExternalOverrides,
                scanned,
                warnings);
            Status = Summary.ToString();

            if (RadarPlugin.Log != null)
            {
                RadarPlugin.Log.LogInfo($"[Radar] External profiles: {Status}");
                for (int i = 0; i < Summary.Warnings.Count; i++)
                    RadarPlugin.Log.LogWarning($"[Radar] {Summary.Warnings[i]}");
            }
        }
    }
}
