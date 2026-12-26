#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;

namespace SPEAR.Seeker.Data
{
    internal static class SeekerExternalProfileLoader
    {
        private static object _loadedDirectories;
        internal static SeekerExternalLoadSummary Summary { get; private set; } = new();
        internal static string Status { get; private set; } = "External profiles pending";

        internal static void Reset()
        {
            _loadedDirectories = null;
            SeekerStateManager.Classifier.ResetExternalEntries();
            SeekerStateManager.Countermeasures.ResetExternalEntries();
            SeekerStateManager.IrClassifier.ResetExternalEntries();
            SeekerStateManager.IrDecoys.ResetExternalEntries();
            SeekerStateManager.LandNavClassifier.ResetExternalEntries();
            SeekerStateManager.Catalog.Clear();
            SeekerStateManager.ClearIrProfileCache();
            SeekerStateManager.ClearHazardAndLandNavCaches();
            Summary = new SeekerExternalLoadSummary
            {
                Enabled = SeekerConfig.EnableExternalProfiles,
                AllowOverrides = SeekerConfig.AllowExternalOverrides
            };
            Status = Summary.Enabled ? "External profiles pending" : Summary.ToString();
        }

        internal static void EnsureLoaded()
        {
            if (Summary.Enabled != SeekerConfig.EnableExternalProfiles ||
                Summary.AllowOverrides != SeekerConfig.AllowExternalOverrides)
                Reset();
            if (!Summary.Enabled || !Singleton<FileManager>.InstanceExists()) return;
            // Directories' getter builds the search path when the backing collection is null.
            var dirs = Singleton<FileManager>.Instance?.directories;
            if (dirs != null && dirs.Count != 0 && !ReferenceEquals(_loadedDirectories, dirs))
                Reload();
        }

        internal static void Reload()
        {
            Reset();
            if (!Summary.Enabled || !Singleton<FileManager>.InstanceExists()) return;
            var dirs = Singleton<FileManager>.Instance?.directories;
            if (dirs == null || dirs.Count == 0) return;
            _loadedDirectories = dirs;
            var sources = new List<SeekerExternalIniSource>();
            var warnings = new List<string>();
            int scanned = 0;

            void Read(string root, string path)
            {
                if (path.EndsWith(".template.ini", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return;
                try { sources.Add(new SeekerExternalIniSource(root, path, File.ReadAllText(path))); }
                catch (Exception ex) { warnings.Add(path + " " + ex.Message); }
            }

            // Lower priority first, then root file before sorted fragments in each mod.
            for (int i = dirs.Count - 1; i >= 0; i--)
            {
                var entry = dirs[i];
                if (entry?.IsChecked != true || entry.DirectoryInfo == null) continue;
                scanned++;
                try
                {
                    string root = entry.DirectoryInfo.FullName;
                    Read(root, Path.Combine(root, "seeker_profiles.ini"));
                    string folder = Path.Combine(root, "seeker");
                    if (!Directory.Exists(folder)) continue;
                    var paths = Directory.GetFiles(folder, "*.ini");
                    Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
                    foreach (string path in paths) Read(root, path);
                }
                catch (Exception ex) { warnings.Add(entry.DirectoryInfo + " " + ex.Message); }
            }

            Summary = SeekerExternalProfileParser.ParseAndApply(SeekerStateManager.Classifier, sources,
                SeekerConfig.AllowExternalOverrides, scanned, SeekerStateManager.Countermeasures,
                SeekerStateManager.IrClassifier, SeekerStateManager.IrDecoys,
                SeekerStateManager.LandNavClassifier);
            Summary.Messages.AddRange(warnings);
            Status = Summary.ToString();
            SeekerPlugin.Log?.LogInfo("[Seeker] " + Status);
            foreach (var warning in Summary.Warnings) SeekerPlugin.Log?.LogWarning("[Seeker] " + warning);
        }
    }
}
