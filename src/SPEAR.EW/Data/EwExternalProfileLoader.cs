#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using SeaPower;

namespace DynamicEwMod.Data
{
    internal static class EwExternalProfileLoader
    {
        private static bool _loaded;
        internal static EwExternalLoadSummary Summary { get; private set; } = new();

        internal static void EnsureLoaded(Action<string> logInfo = null)
        {
            if (_loaded || !EwConfig.EnableExternalEwProfiles || !Singleton<FileManager>.InstanceExists()) return;
            var dirs = Singleton<FileManager>.Instance?.directories;
            if (dirs != null && dirs.Count != 0) Reload(logInfo);
        }

        internal static void LoadFromActiveMods(Action<string> logInfo = null) => Reload(logInfo);

        internal static void Reload(Action<string> logInfo = null)
        {
            EwTableDatabase.ResetExternalEntries();

            bool enabled = EwConfig.EnableExternalEwProfiles;
            var sources = new List<EwExternalIniSource>();
            var warnings = new List<string>();
            int scanned = 0;
            _loaded = !enabled;
            void Read(string mod, string path)
            {
                if (!File.Exists(path) || path.EndsWith(".template.ini", StringComparison.OrdinalIgnoreCase)) return;
                try { sources.Add(new EwExternalIniSource(mod, path, File.ReadAllText(path))); }
                catch (Exception ex) { warnings.Add(path + " " + ex.Message); }
            }

            try
            {
                // Do not force FileManager to build its search path during plugin startup.
                var fm = enabled && Singleton<FileManager>.InstanceExists() ? Singleton<FileManager>.Instance : null;
                if (fm?.directories != null && fm.directories.Count != 0)
                {
                    var dirs = fm.Directories;
                    for (int i = dirs.Count - 1; i >= 0; i--)
                    {
                        var entry = dirs[i];
                        if (entry?.IsChecked != true || entry.DirectoryInfo == null) continue;
                        scanned++;
                        string root = entry.DirectoryInfo.FullName;
                        Read(root, Path.Combine(root, "ew_profiles.ini"));
                        string folder = Path.Combine(root, "ew");
                        if (!Directory.Exists(folder)) continue;
                        try
                        {
                            var paths = Directory.GetFiles(folder, "*.ini");
                            Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
                            foreach (string path in paths) Read(root, path);
                        }
                        catch (Exception ex) { warnings.Add(folder + " " + ex.Message); }
                    }
                    _loaded = true;
                }
            }
            catch (Exception ex)
            {
                // A broken directory should not cause a disk scan on every sensor update.
                _loaded = true;
                warnings.Add(ex.Message);
            }
            Summary = EwExternalProfileParser.ParseAndApply(sources, EwConfig.AllowExternalEwOverrides, scanned);
            Summary.Enabled = enabled;
            Summary.Messages.AddRange(warnings);
            EwCapabilityBridge.Reapply();
            EwUnitStateManager.InvalidateProfileCaches();
            if (logInfo != null) logInfo(Summary.ToString());
            else EwPlugin.Log?.LogInfo(Summary.ToString());
            foreach (var message in Summary.Warnings)
                if (logInfo != null) logInfo(message);
                else EwPlugin.Log?.LogWarning(message);
        }
    }
}
