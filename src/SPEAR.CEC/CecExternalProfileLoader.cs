#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using SeaPower;

namespace SPEAR.CEC
{
    public enum ProfileSourceKind
    {
        BuiltIn = 0,
        External = 1,
        DefaultTier3 = 2
    }

    public readonly struct ProfileSourceInfo
    {
        public static readonly ProfileSourceInfo BuiltIn =
            new ProfileSourceInfo(ProfileSourceKind.BuiltIn, string.Empty, string.Empty, false);

        public static readonly ProfileSourceInfo DefaultTier3 =
            new ProfileSourceInfo(ProfileSourceKind.DefaultTier3, string.Empty, string.Empty, false);

        public ProfileSourceKind Kind { get; }
        public string ModName { get; }
        public string FilePath { get; }
        public bool OverrodeBuiltIn { get; }

        public ProfileSourceInfo(ProfileSourceKind kind, string modName, string filePath, bool overrodeBuiltIn)
        {
            Kind = kind;
            ModName = modName ?? string.Empty;
            FilePath = filePath ?? string.Empty;
            OverrodeBuiltIn = overrodeBuiltIn;
        }

        public string DisplayTag
        {
            get
            {
                switch (Kind)
                {
                    case ProfileSourceKind.BuiltIn:
                        return "Built-in";
                    case ProfileSourceKind.External:
                        string baseTag = string.IsNullOrEmpty(ModName) ? "External" : $"External: {ModName}";
                        return OverrodeBuiltIn ? $"{baseTag} (Override)" : baseTag;
                    default:
                        return "Default Tier 3";
                }
            }
        }
    }

    public readonly struct ExternalModDirectory
    {
        public string ModName { get; }
        public string RootPath { get; }

        public ExternalModDirectory(string modName, string rootPath)
        {
            ModName = modName ?? string.Empty;
            RootPath = rootPath ?? string.Empty;
        }
    }

    public readonly struct ExternalIniSource
    {
        public string ModName { get; }
        public string FilePath { get; }
        public string Content { get; }

        public ExternalIniSource(string modName, string filePath, string content)
        {
            ModName = modName ?? string.Empty;
            FilePath = filePath ?? string.Empty;
            Content = content ?? string.Empty;
        }
    }

    public sealed class ExternalProfileLoadSummary
    {
        public bool Enabled { get; }
        public bool AllowExternalOverrides { get; }
        public bool Loaded { get; }
        public int ScannedModCount { get; }
        public int LoadedModCount { get; }
        public int LoadedFileCount { get; }
        public int PlatformCount { get; }
        public int RadarCount { get; }
        public int MissileCount { get; }
        public int ClampedCount { get; }
        public int BlockedOverrideCount { get; }
        public int AppliedOverrideCount { get; }
        public IReadOnlyList<string> Warnings { get; }

        internal ExternalProfileLoadSummary(
            bool enabled,
            bool allowExternalOverrides,
            bool loaded,
            int scannedModCount,
            int loadedModCount,
            int loadedFileCount,
            int platformCount,
            int radarCount,
            int missileCount,
            int clampedCount,
            int blockedOverrideCount,
            int appliedOverrideCount,
            IReadOnlyList<string> warnings)
        {
            Enabled = enabled;
            AllowExternalOverrides = allowExternalOverrides;
            Loaded = loaded;
            ScannedModCount = scannedModCount;
            LoadedModCount = loadedModCount;
            LoadedFileCount = loadedFileCount;
            PlatformCount = platformCount;
            RadarCount = radarCount;
            MissileCount = missileCount;
            ClampedCount = clampedCount;
            BlockedOverrideCount = blockedOverrideCount;
            AppliedOverrideCount = appliedOverrideCount;
            Warnings = warnings ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Scans enabled Sea Power Mod Manager folders for <c>&lt;ModRoot&gt;/cec_profiles.ini</c>
    /// and <c>&lt;ModRoot&gt;/cec/*.ini</c>, resolves <c>CopyFrom=</c> inheritance with cycle and
    /// missing-target guards, enforces real-world doctrinal sanity clamping, protects built-in
    /// <see cref="CecDataTables"/> entries by default, and serves O(1) lock-free profile lookups.
    /// </summary>
    public static class CecExternalProfileLoader
    {
        private const string P2027Suffix = " (P2027)";
        private const int MaxInheritanceDepth = 16;

        private enum SectionKind
        {
            None = 0,
            Platform = 1,
            Radar = 2,
            Missile = 3
        }

        private sealed class ProfileStore
        {
            public static readonly ProfileStore Empty = new ProfileStore(
                new Dictionary<string, PlatformProfile>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, RadarProfile>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, MissileProfile>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<string>(),
                0, 0, 0, 0, 0, 0);

            public readonly Dictionary<string, PlatformProfile> Platforms;
            public readonly Dictionary<string, RadarProfile> Radars;
            public readonly HashSet<string> SyntheticNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, MissileProfile> Missiles;
            public readonly Dictionary<string, ProfileSourceInfo> PlatformSources;
            public readonly Dictionary<string, ProfileSourceInfo> RadarSources;
            public readonly Dictionary<string, ProfileSourceInfo> MissileSources;
            public readonly IReadOnlyList<string> Warnings;
            public readonly int ScannedModCount;
            public readonly int LoadedModCount;
            public readonly int LoadedFileCount;
            public readonly int ClampedCount;
            public readonly int BlockedOverrideCount;
            public readonly int AppliedOverrideCount;
            public readonly bool HasPlatforms;
            public readonly bool HasRadars;
            public readonly bool HasMissiles;

            private void AddSyntheticName(string name)
            {
                SyntheticNames.Add(name);
                SyntheticNames.Add(name + P2027Suffix);
            }

            public ProfileStore(
                Dictionary<string, PlatformProfile> platforms,
                Dictionary<string, RadarProfile> radars,
                Dictionary<string, MissileProfile> missiles,
                Dictionary<string, ProfileSourceInfo> platformSources,
                Dictionary<string, ProfileSourceInfo> radarSources,
                Dictionary<string, ProfileSourceInfo> missileSources,
                IReadOnlyList<string> warnings,
                int scannedModCount,
                int loadedModCount,
                int loadedFileCount,
                int clampedCount,
                int blockedOverrideCount,
                int appliedOverrideCount)
            {
                Platforms = platforms;
                Radars = radars;
                // Expand aliases once at load. Avoid NormalizeKey substring allocations in the damage scan.
                foreach (var item in CecDataTables.Radars)
                    if (item.Value.IsSyntheticDatalink && !radars.ContainsKey(item.Key))
                        AddSyntheticName(item.Key);
                foreach (var item in radars)
                    if (item.Value.IsSyntheticDatalink)
                        AddSyntheticName(item.Key);
                Missiles = missiles;
                PlatformSources = platformSources;
                RadarSources = radarSources;
                MissileSources = missileSources;
                Warnings = warnings;
                ScannedModCount = scannedModCount;
                LoadedModCount = loadedModCount;
                LoadedFileCount = loadedFileCount;
                ClampedCount = clampedCount;
                BlockedOverrideCount = blockedOverrideCount;
                AppliedOverrideCount = appliedOverrideCount;
                HasPlatforms = platforms.Count > 0;
                HasRadars = radars.Count > 0;
                HasMissiles = missiles.Count > 0;
            }
        }

        private sealed class RawSection
        {
            public SectionKind Kind;
            public string RawId;
            public string NormalizedId;
            public string ModName;
            public string FilePath;
            public int HeaderLine;
            public bool OverridesBuiltIn;

            public string CopyFrom;
            public bool HasCopyFrom;

            public string DisplayName;
            public bool HasDisplayName;

            public CecTier CecTier;
            public bool HasCecTier;

            public DatalinkStandard Datalinks;
            public bool HasDatalinks;

            public SarhIllumFamily SarhIllumFamily;
            public bool HasSarhIllumFamily;

            public bool IsGateway;
            public bool HasIsGateway;

            public bool IsAwacs;
            public bool HasIsAwacs;

            public bool IsSyntheticDatalink;
            public bool HasIsSyntheticDatalink;

            public bool IsPureCwIlluminator;
            public bool HasIsPureCwIlluminator;

            public bool IsMfr;
            public bool HasIsMfr;

            public GuidanceFamily GuidanceFamily;
            public bool HasGuidanceFamily;

            public bool AllowLaunchOnRemote;
            public bool HasAllowLaunchOnRemote;

            public bool AllowMidCourseHandoff;
            public bool HasAllowMidCourseHandoff;

            public SarhIllumFamily RequiredSarhFamily;
            public bool HasRequiredSarhFamily;
        }

        private static readonly object _loadLock = new object();
        private static volatile bool _loaded;
        private static volatile ProfileStore _store = ProfileStore.Empty;
        private static int _loadedRefreshGeneration = -1;

        public static bool IsLoaded => _loaded;
        public static IReadOnlyList<string> Warnings => _store.Warnings;

        public static ExternalProfileLoadSummary GetSummary()
        {
            ProfileStore store = _store;
            return new ExternalProfileLoadSummary(
                enabled: CecConfig.EnableExternalProfiles,
                allowExternalOverrides: CecConfig.AllowExternalOverrides,
                loaded: _loaded,
                scannedModCount: store.ScannedModCount,
                loadedModCount: store.LoadedModCount,
                loadedFileCount: store.LoadedFileCount,
                platformCount: store.Platforms.Count,
                radarCount: store.Radars.Count,
                missileCount: store.Missiles.Count,
                clampedCount: store.ClampedCount,
                blockedOverrideCount: store.BlockedOverrideCount,
                appliedOverrideCount: store.AppliedOverrideCount,
                warnings: store.Warnings);
        }

        /// <summary>
        /// Normalizes an entity or radar key by trimming whitespace and stripping a trailing
        /// <c>" (P2027)"</c> suffix, matching <see cref="CecCapability.NormalizeRadarKey"/>.
        /// </summary>
        public static string NormalizeKey(string rawKey)
        {
            if (string.IsNullOrEmpty(rawKey))
                return string.Empty;

            string trimmed = rawKey.Trim();
            if (trimmed.EndsWith(P2027Suffix, StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(0, trimmed.Length - P2027Suffix.Length).TrimEnd();
            }

            return trimmed;
        }

        /// <summary>
        /// O(1) hot-path check ensuring external profiles have been loaded once
        /// <see cref="FileManager"/> is ready.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void EnsureLoaded()
        {
            if (_loaded)
                return;

            EnsureLoadedSlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void EnsureLoadedSlow()
        {
            lock (_loadLock)
            {
                if (_loaded)
                    return;

                if (!CecConfig.EnableExternalProfiles)
                {
                    _store = ProfileStore.Empty;
                    _loaded = true;
                    CecExternalLogBridge.LogInfo("[CEC] External profiles disabled via CecConfig.EnableExternalProfiles=false.");
                    return;
                }

                if (!CecFileManagerScanner.TryGetEnabledModDirectories(out List<ExternalModDirectory> dirs, out int refreshGen))
                {
                    // FileManager is not ready yet (e.g. early BepInEx Awake before FileManager.OnStart).
                    // Leave _loaded=false so the first lookup after FileManager initializes (or the
                    // FileManager.RefreshSearchDirectories postfix) loads all enabled mods cleanly.
                    return;
                }

                LoadFromDirectoriesLocked(dirs, CecConfig.AllowExternalOverrides, refreshGen, logToGame: true);
            }
        }

        /// <summary>
        /// Reloads configuration from disk (when bound to BepInEx) and rescans all enabled
        /// Mod Manager folders. Safe to invoke from the F10 <see cref="CecDebugOverlay"/>.
        /// </summary>
        public static ExternalProfileLoadSummary Reload(bool reloadConfig = true)
        {
            lock (_loadLock)
            {
                if (reloadConfig)
                {
                    CecConfig.ReloadFromDisk();
                }

                if (!CecConfig.EnableExternalProfiles)
                {
                    _store = ProfileStore.Empty;
                    _loaded = true;
                    _loadedRefreshGeneration = -1;
                    CecExternalLogBridge.LogInfo("[CEC] External profiles disabled via CecConfig.EnableExternalProfiles=false.");
                    return GetSummary();
                }

                if (!CecFileManagerScanner.TryGetEnabledModDirectories(out List<ExternalModDirectory> dirs, out int refreshGen, allowPropertyFallback: true))
                {
                    _store = ProfileStore.Empty;
                    _loaded = false;
                    _loadedRefreshGeneration = -1;
                    CecExternalLogBridge.LogWarning("[CEC] Reload External Profiles deferred: Sea Power FileManager is not initialized yet.");
                    return GetSummary();
                }

                LoadFromDirectoriesLocked(dirs, CecConfig.AllowExternalOverrides, refreshGen, logToGame: true);
                return GetSummary();
            }
        }

        /// <summary>
        /// Invoked by <see cref="FileManagerRefreshPatch"/> whenever Sea Power rebuilds its enabled
        /// mod search directories (startup, Mod Manager Apply, or MissionBundle mount).
        /// </summary>
        internal static void OnFileManagerRefreshed()
        {
            lock (_loadLock)
            {
                if (!CecConfig.EnableExternalProfiles)
                {
                    _store = ProfileStore.Empty;
                    _loaded = true;
                    return;
                }

                if (!CecFileManagerScanner.TryGetEnabledModDirectories(out List<ExternalModDirectory> dirs, out int refreshGen))
                    return;

                if (_loaded && refreshGen == _loadedRefreshGeneration)
                    return;

                LoadFromDirectoriesLocked(dirs, CecConfig.AllowExternalOverrides, refreshGen, logToGame: true);
            }
        }

        /// <summary>
        /// Resets loader state back to unloaded/empty (primarily for unit tests).
        /// </summary>
        public static void ResetForTests(bool markLoaded = false)
        {
            lock (_loadLock)
            {
                _store = ProfileStore.Empty;
                _loaded = markLoaded;
                _loadedRefreshGeneration = -1;
            }
        }

        /// <summary>
        /// Scans the supplied mod directories for <c>cec_profiles.ini</c> and <c>cec/*.ini</c>.
        /// Directories must be ordered <b>highest priority first</b> (index 0 = highest priority,
        /// matching <c>FileManager.Instance.Directories</c>).
        /// </summary>
        public static ExternalProfileLoadSummary LoadFromDirectories(
            IEnumerable<ExternalModDirectory> directoriesHighestPriorityFirst,
            bool allowExternalOverrides = false)
        {
            lock (_loadLock)
            {
                var list = directoriesHighestPriorityFirst != null
                    ? new List<ExternalModDirectory>(directoriesHighestPriorityFirst)
                    : new List<ExternalModDirectory>();
                LoadFromDirectoriesLocked(list, allowExternalOverrides, refreshGen: 0, logToGame: false);
                return GetSummary();
            }
        }

        /// <summary>
        /// Parses and loads in-memory INI sources directly (for unit tests).
        /// Sources must be ordered <b>lowest priority first</b> (later sources override earlier sources).
        /// </summary>
        public static ExternalProfileLoadSummary LoadFromSourcesLowestPriorityFirst(
            IEnumerable<ExternalIniSource> sourcesLowestPriorityFirst,
            bool allowExternalOverrides = false,
            int scannedModCount = 0)
        {
            lock (_loadLock)
            {
                if (!CecConfig.EnableExternalProfiles)
                {
                    _store = ProfileStore.Empty;
                    _loaded = true;
                    return GetSummary();
                }

                var list = sourcesLowestPriorityFirst != null
                    ? new List<ExternalIniSource>(sourcesLowestPriorityFirst)
                    : new List<ExternalIniSource>();

                ProfileStore store = BuildStore(list, allowExternalOverrides, scannedModCount);
                _store = store;
                _loaded = true;
                _loadedRefreshGeneration = 0;
                return GetSummary();
            }
        }

        // =========================================================================================
        // O(1) FAST-PATH PROFILE LOOKUPS
        // =========================================================================================

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetPlatformProfile(string normalizedKey, out PlatformProfile profile)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            if (string.IsNullOrEmpty(normalizedKey))
            {
                profile = null;
                return false;
            }

            ProfileStore store = _store;
            if (store.HasPlatforms && store.Platforms.TryGetValue(normalizedKey, out profile))
                return true;

            return CecDataTables.Platforms.TryGetValue(normalizedKey, out profile);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsSyntheticName(string name) =>
            name != null && _store.SyntheticNames.Contains(name);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetRadarProfile(string normalizedKey, out RadarProfile profile)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            if (string.IsNullOrEmpty(normalizedKey))
            {
                profile = null;
                return false;
            }

            ProfileStore store = _store;
            if (store.HasRadars && store.Radars.TryGetValue(normalizedKey, out profile))
                return true;

            return CecDataTables.Radars.TryGetValue(normalizedKey, out profile);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetMissileProfile(string normalizedKey, out MissileProfile profile)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            if (string.IsNullOrEmpty(normalizedKey))
            {
                profile = null;
                return false;
            }

            ProfileStore store = _store;
            if (store.HasMissiles && store.Missiles.TryGetValue(normalizedKey, out profile))
                return true;

            return CecDataTables.Missiles.TryGetValue(normalizedKey, out profile);
        }

        public static ProfileSourceInfo GetPlatformProfileSource(string rawKey)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            string key = NormalizeKey(rawKey);
            if (string.IsNullOrEmpty(key))
                return ProfileSourceInfo.DefaultTier3;

            ProfileStore store = _store;
            if (store.HasPlatforms && store.PlatformSources.TryGetValue(key, out ProfileSourceInfo ext))
                return ext;

            return CecDataTables.Platforms.ContainsKey(key)
                ? ProfileSourceInfo.BuiltIn
                : ProfileSourceInfo.DefaultTier3;
        }

        public static ProfileSourceInfo GetRadarProfileSource(string rawKey)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            string key = NormalizeKey(rawKey);
            if (string.IsNullOrEmpty(key))
                return ProfileSourceInfo.DefaultTier3;

            ProfileStore store = _store;
            if (store.HasRadars && store.RadarSources.TryGetValue(key, out ProfileSourceInfo ext))
                return ext;

            return CecDataTables.Radars.ContainsKey(key)
                ? ProfileSourceInfo.BuiltIn
                : ProfileSourceInfo.DefaultTier3;
        }

        public static ProfileSourceInfo GetMissileProfileSource(string rawKey)
        {
            if (!_loaded)
                EnsureLoadedSlow();

            string key = NormalizeKey(rawKey);
            if (string.IsNullOrEmpty(key))
                return ProfileSourceInfo.DefaultTier3;

            ProfileStore store = _store;
            if (store.HasMissiles && store.MissileSources.TryGetValue(key, out ProfileSourceInfo ext))
                return ext;

            return CecDataTables.Missiles.ContainsKey(key)
                ? ProfileSourceInfo.BuiltIn
                : ProfileSourceInfo.DefaultTier3;
        }

        // =========================================================================================
        // DIRECTORY SCANNING & CORE PIPELINE
        // =========================================================================================

        private static void LoadFromDirectoriesLocked(
            List<ExternalModDirectory> directoriesHighestPriorityFirst,
            bool allowExternalOverrides,
            int refreshGen,
            bool logToGame)
        {
            if (!CecConfig.EnableExternalProfiles)
            {
                _store = ProfileStore.Empty;
                _loaded = true;
                _loadedRefreshGeneration = refreshGen;
                return;
            }

            // Deduplicate highest-priority-first so duplicates keep their highest-priority slot,
            // then reverse so we apply lowest-priority -> highest-priority (highest priority wins).
            var dedupedHighToLow = new List<ExternalModDirectory>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < directoriesHighestPriorityFirst.Count; i++)
            {
                ExternalModDirectory dir = directoriesHighestPriorityFirst[i];
                if (string.IsNullOrWhiteSpace(dir.RootPath))
                    continue;

                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(dir.RootPath)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                catch
                {
                    continue;
                }

                if (!Directory.Exists(fullPath) || !seenPaths.Add(fullPath))
                    continue;

                string modName = string.IsNullOrWhiteSpace(dir.ModName)
                    ? Path.GetFileName(fullPath)
                    : dir.ModName.Trim();

                dedupedHighToLow.Add(new ExternalModDirectory(modName, fullPath));
            }

            var sourcesLowestToHighest = new List<ExternalIniSource>();
            var ioWarnings = new List<string>();

            for (int i = dedupedHighToLow.Count - 1; i >= 0; i--)
            {
                ExternalModDirectory modDir = dedupedHighToLow[i];
                DiscoverFilesInModRoot(modDir, sourcesLowestToHighest, ioWarnings);
            }

            ProfileStore store = BuildStore(
                sourcesLowestToHighest,
                allowExternalOverrides,
                scannedModCount: dedupedHighToLow.Count,
                initialWarnings: ioWarnings);

            _store = store;
            _loaded = true;
            _loadedRefreshGeneration = refreshGen;

            if (logToGame)
            {
                LogSummaryToGame(store, allowExternalOverrides);
            }
        }

        private static void DiscoverFilesInModRoot(
            ExternalModDirectory modDir,
            List<ExternalIniSource> output,
            List<string> ioWarnings)
        {
            // 1. <ModRoot>/cec_profiles.ini (canonical)
            string rootIni = Path.Combine(modDir.RootPath, "cec_profiles.ini");
            if (File.Exists(rootIni))
            {
                TryReadIniFile(modDir.ModName, rootIni, output, ioWarnings);
            }

            // 1b. <ModRoot>/cec-profiles.ini (common hyphenated filename typo fallback)
            string hyphenIni = Path.Combine(modDir.RootPath, "cec-profiles.ini");
            if (File.Exists(hyphenIni))
            {
                ioWarnings.Add($"[{modDir.ModName}] Loaded hyphenated filename 'cec-profiles.ini' — rename to 'cec_profiles.ini' (canonical).");
                TryReadIniFile(modDir.ModName, hyphenIni, output, ioWarnings);
            }

            // 2. <ModRoot>/cec/*.ini (deterministic case-insensitive alphabetical order)
            string cecSubDir = Path.Combine(modDir.RootPath, "cec");
            if (Directory.Exists(cecSubDir))
            {
                try
                {
                    string[] files = Directory.GetFiles(cecSubDir, "*.ini", SearchOption.TopDirectoryOnly);
                    Array.Sort(files, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(
                        Path.GetFileName(a), Path.GetFileName(b)));

                    for (int i = 0; i < files.Length; i++)
                    {
                        TryReadIniFile(modDir.ModName, files[i], output, ioWarnings);
                    }
                }
                catch (Exception ex)
                {
                    ioWarnings.Add($"[{modDir.ModName}] Failed to scan '{cecSubDir}': {ex.Message}");
                }
            }
        }

        private static void TryReadIniFile(
            string modName,
            string filePath,
            List<ExternalIniSource> output,
            List<string> ioWarnings)
        {
            try
            {
                string content;
                using (var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    content = reader.ReadToEnd();
                }

                output.Add(new ExternalIniSource(modName, filePath, content));
            }
            catch (Exception ex)
            {
                ioWarnings.Add($"[{modName}] Failed to read '{Path.GetFileName(filePath)}': {ex.Message}");
            }
        }

        private static ProfileStore BuildStore(
            List<ExternalIniSource> sourcesLowestPriorityFirst,
            bool allowExternalOverrides,
            int scannedModCount,
            List<string> initialWarnings = null)
        {
            var warnings = initialWarnings != null ? new List<string>(initialWarnings) : new List<string>();
            var rawPlatforms = new Dictionary<string, RawSection>(StringComparer.OrdinalIgnoreCase);
            var rawRadars = new Dictionary<string, RawSection>(StringComparer.OrdinalIgnoreCase);
            var rawMissiles = new Dictionary<string, RawSection>(StringComparer.OrdinalIgnoreCase);
            var modsWithFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int blockedOverrideCount = 0;

            // PASS 1: Parse all files in priority order (lowest -> highest)
            for (int i = 0; i < sourcesLowestPriorityFirst.Count; i++)
            {
                ExternalIniSource src = sourcesLowestPriorityFirst[i];
                if (!string.IsNullOrEmpty(src.ModName))
                    modsWithFiles.Add(src.ModName);

                ParseIniSource(
                    src,
                    allowExternalOverrides,
                    rawPlatforms,
                    rawRadars,
                    rawMissiles,
                    warnings,
                    ref blockedOverrideCount);
            }

            // PASS 2 & 3: Resolve CopyFrom= inheritance (with cycle & missing-target guards)
            // and apply real-world doctrinal sanity clamping.
            var platforms = new Dictionary<string, PlatformProfile>(StringComparer.OrdinalIgnoreCase);
            var radars = new Dictionary<string, RadarProfile>(StringComparer.OrdinalIgnoreCase);
            var missiles = new Dictionary<string, MissileProfile>(StringComparer.OrdinalIgnoreCase);

            var platformSources = new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase);
            var radarSources = new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase);
            var missileSources = new Dictionary<string, ProfileSourceInfo>(StringComparer.OrdinalIgnoreCase);

            int clampedCount = 0;
            int appliedOverrideCount = 0;

            var failedPlatforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in rawPlatforms.Keys)
            {
                var visiting = new List<string>();
                PlatformProfile resolved = ResolvePlatform(
                    id, rawPlatforms, platforms, failedPlatforms, visiting, 0, warnings, ref clampedCount);

                if (resolved != null)
                {
                    RawSection raw = rawPlatforms[id];
                    platformSources[id] = new ProfileSourceInfo(
                        ProfileSourceKind.External, raw.ModName, raw.FilePath, raw.OverridesBuiltIn);
                    if (raw.OverridesBuiltIn)
                        appliedOverrideCount++;
                }
            }

            var failedRadars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in rawRadars.Keys)
            {
                var visiting = new List<string>();
                RadarProfile resolved = ResolveRadar(
                    id, rawRadars, radars, failedRadars, visiting, 0, warnings, ref clampedCount);

                if (resolved != null)
                {
                    RawSection raw = rawRadars[id];
                    radarSources[id] = new ProfileSourceInfo(
                        ProfileSourceKind.External, raw.ModName, raw.FilePath, raw.OverridesBuiltIn);
                    if (raw.OverridesBuiltIn)
                        appliedOverrideCount++;
                }
            }

            var failedMissiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in rawMissiles.Keys)
            {
                var visiting = new List<string>();
                MissileProfile resolved = ResolveMissile(
                    id, rawMissiles, missiles, failedMissiles, visiting, 0, warnings, ref clampedCount);

                if (resolved != null)
                {
                    RawSection raw = rawMissiles[id];
                    missileSources[id] = new ProfileSourceInfo(
                        ProfileSourceKind.External, raw.ModName, raw.FilePath, raw.OverridesBuiltIn);
                    if (raw.OverridesBuiltIn)
                        appliedOverrideCount++;
                }
            }

            return new ProfileStore(
                platforms,
                radars,
                missiles,
                platformSources,
                radarSources,
                missileSources,
                warnings,
                scannedModCount: scannedModCount > 0 ? scannedModCount : modsWithFiles.Count,
                loadedModCount: modsWithFiles.Count,
                loadedFileCount: sourcesLowestPriorityFirst.Count,
                clampedCount: clampedCount,
                blockedOverrideCount: blockedOverrideCount,
                appliedOverrideCount: appliedOverrideCount);
        }

        // =========================================================================================
        // INI PARSER (BOM / COMMENT / QUOTE / ALIAS / TYPO TOLERANT)
        // =========================================================================================

        private static void ParseIniSource(
            ExternalIniSource src,
            bool allowExternalOverrides,
            Dictionary<string, RawSection> rawPlatforms,
            Dictionary<string, RawSection> rawRadars,
            Dictionary<string, RawSection> rawMissiles,
            List<string> warnings,
            ref int blockedOverrideCount)
        {
            string fileLabel = FormatFileLabel(src.ModName, src.FilePath);
            if (string.IsNullOrEmpty(src.Content))
                return;

            var seenInThisFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RawSection currentSection = null;
            bool skipCurrentSection = false;

            using (var reader = new StringReader(src.Content))
            {
                string rawLine;
                int lineNo = 0;

                while ((rawLine = reader.ReadLine()) != null)
                {
                    lineNo++;

                    // Strip UTF-8 BOM if present (handles BOM even in string-fed inputs)
                    if (rawLine.Length > 0 && rawLine[0] == '\uFEFF')
                    {
                        rawLine = rawLine.Substring(1);
                    }

                    string trimmed = rawLine.Trim();
                    if (trimmed.Length == 0 || IsCommentStart(trimmed, 0))
                        continue;

                    if (trimmed[0] == '[')
                    {
                        currentSection = null;
                        skipCurrentSection = false;

                        int closeIdx = trimmed.IndexOf(']');
                        if (closeIdx < 0)
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Malformed section header (missing ']'): '{trimmed}'");
                            skipCurrentSection = true;
                            continue;
                        }

                        // Check trailing text after ']' (only comments or whitespace allowed)
                        string trailing = trimmed.Substring(closeIdx + 1).Trim();
                        if (trailing.Length > 0 && !IsCommentStart(trailing, 0))
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Ignoring unexpected trailing text after section header: '{trailing}'");
                        }

                        string headerInner = trimmed.Substring(1, closeIdx - 1).Trim();
                        int colonIdx = headerInner.IndexOf(':');
                        if (colonIdx <= 0)
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Expected [Platform:<id>], [Radar:<id>], or [Missile:<id>], got '[{headerInner}]'");
                            skipCurrentSection = true;
                            continue;
                        }

                        string kindToken = headerInner.Substring(0, colonIdx).Trim();
                        string rawId = headerInner.Substring(colonIdx + 1).Trim();

                        SectionKind kind = ParseSectionKind(kindToken, out bool wasAlias);
                        if (kind == SectionKind.None)
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Unknown section type '{kindToken}' in '[{headerInner}]' — skipping section.");
                            skipCurrentSection = true;
                            continue;
                        }

                        if (wasAlias)
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Section type '{kindToken}' normalized to '{kind}' (prefer '[{kind}:{rawId}]').");
                        }

                        string normalizedId = NormalizeKey(rawId);
                        if ((kind == SectionKind.Platform || kind == SectionKind.Missile)
                            && normalizedId.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                        {
                            string stripped = normalizedId.Substring(0, normalizedId.Length - 4).TrimEnd();
                            if (!string.IsNullOrEmpty(stripped))
                            {
                                warnings.Add($"{fileLabel}:{lineNo}: Stripped '.ini' extension from [{kind}:{rawId}] -> '{stripped}'.");
                                normalizedId = stripped;
                            }
                        }
                        if (string.IsNullOrEmpty(normalizedId))
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Empty entity ID in '[{headerInner}]' — skipping section.");
                            skipCurrentSection = true;
                            continue;
                        }

                        bool isBuiltIn = IsBuiltInEntity(kind, normalizedId);
                        if (isBuiltIn && !allowExternalOverrides)
                        {
                            blockedOverrideCount++;
                            warnings.Add($"{fileLabel}:{lineNo}: Protected built-in {kind} '{normalizedId}' cannot be overridden (set AllowExternalOverrides=true in com.cecmod.seapower.cfg to permit overrides).");
                            skipCurrentSection = true;
                            continue;
                        }

                        string fileSectionKey = $"{kind}:{normalizedId}";
                        if (!seenInThisFile.Add(fileSectionKey))
                        {
                            warnings.Add($"{fileLabel}:{lineNo}: Duplicate section '[{kind}:{normalizedId}]' in same file — later definition replaces earlier one.");
                        }

                        var section = new RawSection
                        {
                            Kind = kind,
                            RawId = rawId,
                            NormalizedId = normalizedId,
                            ModName = src.ModName ?? string.Empty,
                            FilePath = src.FilePath ?? string.Empty,
                            HeaderLine = lineNo,
                            OverridesBuiltIn = isBuiltIn
                        };

                        switch (kind)
                        {
                            case SectionKind.Platform:
                                rawPlatforms[normalizedId] = section;
                                break;
                            case SectionKind.Radar:
                                rawRadars[normalizedId] = section;
                                break;
                            case SectionKind.Missile:
                                rawMissiles[normalizedId] = section;
                                break;
                        }

                        currentSection = section;
                        continue;
                    }

                    if (skipCurrentSection)
                        continue;

                    if (currentSection == null)
                    {
                        warnings.Add($"{fileLabel}:{lineNo}: Key-value line outside any section: '{trimmed}'");
                        continue;
                    }

                    int eqIdx = trimmed.IndexOf('=');
                    if (eqIdx <= 0)
                    {
                        warnings.Add($"{fileLabel}:{lineNo}: Malformed line in [{currentSection.Kind}:{currentSection.NormalizedId}] (missing '='): '{trimmed}'");
                        continue;
                    }

                    string rawKey = trimmed.Substring(0, eqIdx).Trim();
                    string rawVal = StripInlineCommentAndUnquote(trimmed.Substring(eqIdx + 1));

                    ApplyKeyValue(currentSection, rawKey, rawVal, fileLabel, lineNo, warnings);
                }
            }
        }

        private static bool IsCommentStart(string s, int index)
        {
            if (index >= s.Length)
                return false;
            char c = s[index];
            if (c == ';' || c == '#')
                return true;
            if (c == '/' && index + 1 < s.Length && s[index + 1] == '/')
                return true;
            return false;
        }

        private static string StripInlineCommentAndUnquote(string rawValue)
        {
            if (string.IsNullOrEmpty(rawValue))
                return string.Empty;

            bool inQuotes = false;
            int endIdx = rawValue.Length;
            for (int i = 0; i < rawValue.Length; i++)
            {
                char c = rawValue[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }

                if (!inQuotes && IsCommentStart(rawValue, i))
                {
                    endIdx = i;
                    break;
                }
            }

            string trimmed = rawValue.Substring(0, endIdx).Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2).Trim();
            }

            return trimmed;
        }

        private static SectionKind ParseSectionKind(string token, out bool wasAlias)
        {
            wasAlias = false;
            string canonical = CanonicalizeToken(token);
            switch (canonical)
            {
                case "platform":
                    return SectionKind.Platform;
                case "platforms":
                case "ship":
                case "vessel":
                case "aircraft":
                case "unit":
                    wasAlias = true;
                    return SectionKind.Platform;
                case "radar":
                    return SectionKind.Radar;
                case "radars":
                case "sensor":
                    wasAlias = true;
                    return SectionKind.Radar;
                case "missile":
                    return SectionKind.Missile;
                case "missiles":
                case "ammo":
                case "ammunition":
                case "weapon":
                    wasAlias = true;
                    return SectionKind.Missile;
                default:
                    return SectionKind.None;
            }
        }

        private static bool IsBuiltInEntity(SectionKind kind, string normalizedId)
        {
            switch (kind)
            {
                case SectionKind.Platform:
                    return CecDataTables.Platforms.ContainsKey(normalizedId);
                case SectionKind.Radar:
                    return CecDataTables.Radars.ContainsKey(normalizedId);
                case SectionKind.Missile:
                    return CecDataTables.Missiles.ContainsKey(normalizedId);
                default:
                    return false;
            }
        }

        private static void ApplyKeyValue(
            RawSection sec,
            string rawKey,
            string value,
            string fileLabel,
            int lineNo,
            List<string> warnings)
        {
            string key = CanonicalizeToken(rawKey);
            string ctx = $"{fileLabel}:{lineNo} [{sec.Kind}:{sec.NormalizedId}]";

            // Common keys across all 3 section types
            switch (key)
            {
                case "copyfrom":
                case "inherits":
                case "inherit":
                case "base":
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        warnings.Add($"{ctx}: Empty CopyFrom target ignored.");
                    }
                    else
                    {
                        sec.CopyFrom = value.Trim();
                        sec.HasCopyFrom = true;
                    }
                    return;

                case "displayname":
                case "name":
                    sec.DisplayName = value;
                    sec.HasDisplayName = true;
                    return;

                case "cectier":
                case "tier":
                    if (TryParseTier(value, out CecTier tier))
                    {
                        sec.CecTier = tier;
                        sec.HasCecTier = true;
                    }
                    else
                    {
                        warnings.Add($"{ctx}: Invalid CecTier value '{value}' (expected Tier0, Tier1, Tier2, or Tier3).");
                    }
                    return;
            }

            if (sec.Kind == SectionKind.Platform)
            {
                switch (key)
                {
                    case "datalinks":
                    case "datalink":
                    case "datalinkstandards":
                    case "datalinktype":
                        sec.Datalinks = ParseDatalinks(value, ctx, warnings);
                        sec.HasDatalinks = true;
                        return;

                    case "sarhillumfamily":
                    case "sarhfamily":
                    case "sarhillum":
                    case "illumfamily":
                        if (TryParseSarhFamily(value, out SarhIllumFamily fam))
                        {
                            sec.SarhIllumFamily = fam;
                            sec.HasSarhIllumFamily = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid SarhIllumFamily '{value}'.");
                        }
                        return;

                    case "isgateway":
                    case "gateway":
                        if (TryParseBool(value, out bool gw))
                        {
                            sec.IsGateway = gw;
                            sec.HasIsGateway = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    default:
                        warnings.Add($"{ctx}: Unknown Platform key '{rawKey}' ignored.");
                        return;
                }
            }

            if (sec.Kind == SectionKind.Radar)
            {
                switch (key)
                {
                    case "datalinks":
                    case "datalink":
                    case "datalinkstandards":
                    case "datalinktype":
                        sec.Datalinks = ParseDatalinks(value, ctx, warnings);
                        sec.HasDatalinks = true;
                        return;

                    case "sarhillumfamily":
                    case "sarhfamily":
                    case "sarhillum":
                    case "illumfamily":
                        if (TryParseSarhFamily(value, out SarhIllumFamily fam))
                        {
                            sec.SarhIllumFamily = fam;
                            sec.HasSarhIllumFamily = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid SarhIllumFamily '{value}'.");
                        }
                        return;

                    case "isawacs":
                    case "awacs":
                        if (TryParseBool(value, out bool isAwacs))
                        {
                            sec.IsAwacs = isAwacs;
                            sec.HasIsAwacs = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    case "issyntheticdatalink":
                    case "syntheticdatalink":
                    case "synthetic":
                        if (TryParseBool(value, out bool isSynth))
                        {
                            sec.IsSyntheticDatalink = isSynth;
                            sec.HasIsSyntheticDatalink = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    case "ispurecwilluminator":
                    case "purecwilluminator":
                    case "ispurecw":
                    case "purecw":
                    case "cwilluminator":
                        if (TryParseBool(value, out bool isCw))
                        {
                            sec.IsPureCwIlluminator = isCw;
                            sec.HasIsPureCwIlluminator = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    case "ismfr":
                    case "mfr":
                        if (TryParseBool(value, out bool isMfr))
                        {
                            sec.IsMfr = isMfr;
                            sec.HasIsMfr = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    default:
                        warnings.Add($"{ctx}: Unknown Radar key '{rawKey}' ignored.");
                        return;
                }
            }

            if (sec.Kind == SectionKind.Missile)
            {
                switch (key)
                {
                    case "guidancefamily":
                    case "guidance":
                        if (TryParseGuidanceFamily(value, out GuidanceFamily gf))
                        {
                            sec.GuidanceFamily = gf;
                            sec.HasGuidanceFamily = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid GuidanceFamily '{value}' (expected ARH, SARH, TVM, Command, IR, ARM, Other, or Unknown).");
                        }
                        return;

                    case "allowlaunchonremote":
                    case "launchonremote":
                    case "allowlor":
                    case "lor":
                    case "allowremotelaunch":
                        if (TryParseBool(value, out bool lor))
                        {
                            sec.AllowLaunchOnRemote = lor;
                            sec.HasAllowLaunchOnRemote = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    case "allowmidcoursehandoff":
                    case "midcoursehandoff":
                    case "allowhandoff":
                    case "handoff":
                        if (TryParseBool(value, out bool handoff))
                        {
                            sec.AllowMidCourseHandoff = handoff;
                            sec.HasAllowMidCourseHandoff = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid boolean for {rawKey}: '{value}'.");
                        }
                        return;

                    case "requiredsarhfamily":
                    case "sarhillumfamily":
                    case "sarhfamily":
                    case "requiredsarh":
                    case "illumfamily":
                        if (TryParseSarhFamily(value, out SarhIllumFamily fam))
                        {
                            sec.RequiredSarhFamily = fam;
                            sec.HasRequiredSarhFamily = true;
                        }
                        else
                        {
                            warnings.Add($"{ctx}: Invalid RequiredSarhFamily '{value}'.");
                        }
                        return;

                    default:
                        warnings.Add($"{ctx}: Unknown Missile key '{rawKey}' ignored.");
                        return;
                }
            }
        }

        // =========================================================================================
        // COPYFROM INHERITANCE & DOCTRINAL SANITY CLAMPING
        // =========================================================================================

        private static PlatformProfile ResolvePlatform(
            string id,
            Dictionary<string, RawSection> rawMap,
            Dictionary<string, PlatformProfile> resolvedMap,
            HashSet<string> failedSet,
            List<string> visiting,
            int depth,
            List<string> warnings,
            ref int clampedCount)
        {
            if (resolvedMap.TryGetValue(id, out PlatformProfile cached))
                return cached;
            if (failedSet.Contains(id))
                return null;

            RawSection raw = rawMap[id];
            string ctx = $"{FormatFileLabel(raw.ModName, raw.FilePath)}:{raw.HeaderLine} [Platform:{raw.NormalizedId}]";

            if (depth > MaxInheritanceDepth)
            {
                warnings.Add($"{ctx}: CopyFrom inheritance depth exceeded ({MaxInheritanceDepth}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            if (ContainsIgnoreCase(visiting, id))
            {
                warnings.Add($"{ctx}: CopyFrom cycle detected ({string.Join(" -> ", visiting)} -> {id}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            visiting.Add(id);
            try
            {
                PlatformProfile parent = null;
                if (raw.HasCopyFrom)
                {
                    string parentId = NormalizeKey(raw.CopyFrom);
                    if (parentId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"{ctx}: Self-referencing CopyFrom='{raw.CopyFrom}' cycle detected — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }

                    if (rawMap.ContainsKey(parentId))
                    {
                        parent = ResolvePlatform(parentId, rawMap, resolvedMap, failedSet, visiting, depth + 1, warnings, ref clampedCount);
                        if (parent == null)
                        {
                            warnings.Add($"{ctx}: Skipping profile because CopyFrom='{raw.CopyFrom}' failed to resolve.");
                            failedSet.Add(id);
                            return null;
                        }
                    }
                    else if (CecDataTables.Platforms.TryGetValue(parentId, out PlatformProfile builtInParent))
                    {
                        parent = builtInParent;
                    }
                    else
                    {
                        warnings.Add($"{ctx}: CopyFrom target Platform '{raw.CopyFrom}' not found — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }
                }

                string displayName = raw.HasDisplayName && !string.IsNullOrWhiteSpace(raw.DisplayName)
                    ? raw.DisplayName
                    : raw.RawId;
                CecTier tier = raw.HasCecTier ? raw.CecTier : (parent != null ? parent.CecTier : CecTier.Tier3);
                DatalinkStandard datalinks = raw.HasDatalinks ? raw.Datalinks : (parent != null ? parent.Datalinks : DatalinkStandard.None);
                SarhIllumFamily sarhFamily = raw.HasSarhIllumFamily ? raw.SarhIllumFamily : (parent != null ? parent.SarhIllumFamily : SarhIllumFamily.None);
                bool isGateway = raw.HasIsGateway ? raw.IsGateway : (parent != null && parent.IsGateway);

                // Doctrinal sanity clamping (Platform)
                if (tier == CecTier.Tier0)
                {
                    if (datalinks != DatalinkStandard.None)
                    {
                        warnings.Add($"{ctx}: Clamped Datalinks to None because Tier0 platforms have no datalink.");
                        datalinks = DatalinkStandard.None;
                        clampedCount++;
                    }
                    if (isGateway)
                    {
                        warnings.Add($"{ctx}: Clamped IsGateway=false because Tier0 platforms cannot act as stealth gateways.");
                        isGateway = false;
                        clampedCount++;
                    }
                }
                else if (tier == CecTier.Tier3 && isGateway)
                {
                    warnings.Add($"{ctx}: Clamped IsGateway=false because Tier3 legacy platforms cannot act as Tier1 stealth gateways.");
                    isGateway = false;
                    clampedCount++;
                }

                if (tier == CecTier.Tier1 && datalinks == DatalinkStandard.None)
                {
                    warnings.Add($"{ctx}: Tier1 platform has Datalinks=None — it will not link with cooperators until a DatalinkStandard is configured.");
                }

                var profile = new PlatformProfile(raw.NormalizedId, displayName, tier, datalinks, sarhFamily, isGateway);
                resolvedMap[id] = profile;
                return profile;
            }
            finally
            {
                visiting.RemoveAt(visiting.Count - 1);
            }
        }

        private static RadarProfile ResolveRadar(
            string id,
            Dictionary<string, RawSection> rawMap,
            Dictionary<string, RadarProfile> resolvedMap,
            HashSet<string> failedSet,
            List<string> visiting,
            int depth,
            List<string> warnings,
            ref int clampedCount)
        {
            if (resolvedMap.TryGetValue(id, out RadarProfile cached))
                return cached;
            if (failedSet.Contains(id))
                return null;

            RawSection raw = rawMap[id];
            string ctx = $"{FormatFileLabel(raw.ModName, raw.FilePath)}:{raw.HeaderLine} [Radar:{raw.NormalizedId}]";

            if (depth > MaxInheritanceDepth)
            {
                warnings.Add($"{ctx}: CopyFrom inheritance depth exceeded ({MaxInheritanceDepth}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            if (ContainsIgnoreCase(visiting, id))
            {
                warnings.Add($"{ctx}: CopyFrom cycle detected ({string.Join(" -> ", visiting)} -> {id}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            visiting.Add(id);
            try
            {
                RadarProfile parent = null;
                if (raw.HasCopyFrom)
                {
                    string parentId = NormalizeKey(raw.CopyFrom);
                    if (parentId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"{ctx}: Self-referencing CopyFrom='{raw.CopyFrom}' cycle detected — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }

                    if (rawMap.ContainsKey(parentId))
                    {
                        parent = ResolveRadar(parentId, rawMap, resolvedMap, failedSet, visiting, depth + 1, warnings, ref clampedCount);
                        if (parent == null)
                        {
                            warnings.Add($"{ctx}: Skipping profile because CopyFrom='{raw.CopyFrom}' failed to resolve.");
                            failedSet.Add(id);
                            return null;
                        }
                    }
                    else if (CecDataTables.Radars.TryGetValue(parentId, out RadarProfile builtInParent))
                    {
                        parent = builtInParent;
                    }
                    else
                    {
                        warnings.Add($"{ctx}: CopyFrom target Radar '{raw.CopyFrom}' not found — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }
                }

                string displayName = raw.HasDisplayName && !string.IsNullOrWhiteSpace(raw.DisplayName)
                    ? raw.DisplayName
                    : raw.RawId;
                CecTier tier = raw.HasCecTier ? raw.CecTier : (parent != null ? parent.CecTier : CecTier.Tier3);
                DatalinkStandard datalinks = raw.HasDatalinks ? raw.Datalinks : (parent != null ? parent.Datalinks : DatalinkStandard.None);
                SarhIllumFamily sarhFamily = raw.HasSarhIllumFamily ? raw.SarhIllumFamily : (parent != null ? parent.SarhIllumFamily : SarhIllumFamily.None);
                bool isAwacs = raw.HasIsAwacs ? raw.IsAwacs : (parent != null && parent.IsAwacs);
                bool isSynth = raw.HasIsSyntheticDatalink ? raw.IsSyntheticDatalink : (parent != null && parent.IsSyntheticDatalink);
                bool isPureCw = raw.HasIsPureCwIlluminator ? raw.IsPureCwIlluminator : (parent != null && parent.IsPureCwIlluminator);
                bool isMfr = raw.HasIsMfr ? raw.IsMfr : (parent != null && parent.IsMfr);

                // Doctrinal sanity clamping (Radar)
                // 1. No AWACS CW SARH illumination
                if (isAwacs)
                {
                    if (isPureCw)
                    {
                        warnings.Add($"{ctx}: Clamped IsPureCwIlluminator=false because AWACS radars have no CW SARH illuminators.");
                        isPureCw = false;
                        clampedCount++;
                    }
                    if (sarhFamily != SarhIllumFamily.None)
                    {
                        warnings.Add($"{ctx}: Clamped SarhIllumFamily=None because AWACS radars cannot illuminate SARH terminals.");
                        sarhFamily = SarhIllumFamily.None;
                        clampedCount++;
                    }
                }

                // 2. Synthetic datalink carriers are not physical AWACS or CW illuminators
                if (isSynth)
                {
                    if (isAwacs)
                    {
                        warnings.Add($"{ctx}: Clamped IsAwacs=false because synthetic datalink nodes are not AWACS search radars.");
                        isAwacs = false;
                        clampedCount++;
                    }
                    if (isPureCw)
                    {
                        warnings.Add($"{ctx}: Clamped IsPureCwIlluminator=false because synthetic datalink nodes are not physical CW illuminators.");
                        isPureCw = false;
                        clampedCount++;
                    }
                    if (sarhFamily != SarhIllumFamily.None)
                    {
                        warnings.Add($"{ctx}: Clamped SarhIllumFamily=None because synthetic datalink nodes cannot illuminate SARH terminals.");
                        sarhFamily = SarhIllumFamily.None;
                        clampedCount++;
                    }
                }

                // 3. Pure CW illuminators are dedicated dishes, not 32-channel MFR search radars
                if (isPureCw && isMfr)
                {
                    warnings.Add($"{ctx}: Clamped IsMfr=false because a pure CW illuminator dish is not a multi-function search radar.");
                    isMfr = false;
                    clampedCount++;
                }

                // 4. Tier 0 radars carry no datalink
                if (tier == CecTier.Tier0 && datalinks != DatalinkStandard.None)
                {
                    warnings.Add($"{ctx}: Clamped Datalinks=None because Tier0 radars have no datalink.");
                    datalinks = DatalinkStandard.None;
                    clampedCount++;
                }

                var profile = new RadarProfile(raw.NormalizedId, displayName, tier, datalinks, sarhFamily, isAwacs, isSynth, isPureCw, isMfr);
                resolvedMap[id] = profile;
                return profile;
            }
            finally
            {
                visiting.RemoveAt(visiting.Count - 1);
            }
        }

        private static MissileProfile ResolveMissile(
            string id,
            Dictionary<string, RawSection> rawMap,
            Dictionary<string, MissileProfile> resolvedMap,
            HashSet<string> failedSet,
            List<string> visiting,
            int depth,
            List<string> warnings,
            ref int clampedCount)
        {
            if (resolvedMap.TryGetValue(id, out MissileProfile cached))
                return cached;
            if (failedSet.Contains(id))
                return null;

            RawSection raw = rawMap[id];
            string ctx = $"{FormatFileLabel(raw.ModName, raw.FilePath)}:{raw.HeaderLine} [Missile:{raw.NormalizedId}]";

            if (depth > MaxInheritanceDepth)
            {
                warnings.Add($"{ctx}: CopyFrom inheritance depth exceeded ({MaxInheritanceDepth}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            if (ContainsIgnoreCase(visiting, id))
            {
                warnings.Add($"{ctx}: CopyFrom cycle detected ({string.Join(" -> ", visiting)} -> {id}) — skipping profile.");
                failedSet.Add(id);
                return null;
            }

            visiting.Add(id);
            try
            {
                MissileProfile parent = null;
                if (raw.HasCopyFrom)
                {
                    string parentId = NormalizeKey(raw.CopyFrom);
                    if (parentId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"{ctx}: Self-referencing CopyFrom='{raw.CopyFrom}' cycle detected — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }

                    if (rawMap.ContainsKey(parentId))
                    {
                        parent = ResolveMissile(parentId, rawMap, resolvedMap, failedSet, visiting, depth + 1, warnings, ref clampedCount);
                        if (parent == null)
                        {
                            warnings.Add($"{ctx}: Skipping profile because CopyFrom='{raw.CopyFrom}' failed to resolve.");
                            failedSet.Add(id);
                            return null;
                        }
                    }
                    else if (CecDataTables.Missiles.TryGetValue(parentId, out MissileProfile builtInParent))
                    {
                        parent = builtInParent;
                    }
                    else
                    {
                        warnings.Add($"{ctx}: CopyFrom target Missile '{raw.CopyFrom}' not found — skipping profile.");
                        failedSet.Add(id);
                        return null;
                    }
                }

                string displayName = raw.HasDisplayName && !string.IsNullOrWhiteSpace(raw.DisplayName)
                    ? raw.DisplayName
                    : raw.RawId;
                CecTier tier = raw.HasCecTier ? raw.CecTier : (parent != null ? parent.CecTier : CecTier.Tier3);
                GuidanceFamily guidance = raw.HasGuidanceFamily ? raw.GuidanceFamily : (parent != null ? parent.GuidanceFamily : GuidanceFamily.Unknown);
                SarhIllumFamily requiredSarh = raw.HasRequiredSarhFamily ? raw.RequiredSarhFamily : (parent != null ? parent.RequiredSarhFamily : SarhIllumFamily.None);

                bool defaultLor = tier == CecTier.Tier1 && SupportsBlindLorGuidance(guidance);
                bool defaultHandoff = tier == CecTier.Tier1 || tier == CecTier.Tier2;

                bool allowLor = raw.HasAllowLaunchOnRemote
                    ? raw.AllowLaunchOnRemote
                    : (parent != null ? parent.AllowLaunchOnRemote : defaultLor);

                bool allowHandoff = raw.HasAllowMidCourseHandoff
                    ? raw.AllowMidCourseHandoff
                    : (parent != null ? parent.AllowMidCourseHandoff : defaultHandoff);

                // Doctrinal sanity clamping (Missile)
                if (tier == CecTier.Tier0 || tier == CecTier.Tier3)
                {
                    if (allowLor)
                    {
                        warnings.Add($"{ctx}: Clamped AllowLaunchOnRemote=false because {tier} missiles cannot Launch-on-Remote.");
                        allowLor = false;
                        clampedCount++;
                    }
                    if (allowHandoff)
                    {
                        warnings.Add($"{ctx}: Clamped AllowMidCourseHandoff=false because {tier} missiles cannot perform mid-course handoff.");
                        allowHandoff = false;
                        clampedCount++;
                    }
                }
                else if (tier == CecTier.Tier2)
                {
                    if (allowLor)
                    {
                        warnings.Add($"{ctx}: Clamped AllowLaunchOnRemote=false because Tier2 missiles cannot blind Launch-on-Remote (SARH/TVM Forward Pass uses RequiredSarhFamily on Tier1 shooters).");
                        allowLor = false;
                        clampedCount++;
                    }
                }

                if ((guidance == GuidanceFamily.SARH || guidance == GuidanceFamily.TVM) && allowLor)
                {
                    warnings.Add($"{ctx}: Clamped AllowLaunchOnRemote=false for {guidance} missile (SARH/TVM remote launch requires Forward Pass or Own-Ship Terminal illuminator coverage via RequiredSarhFamily).");
                    allowLor = false;
                    clampedCount++;
                }

                if (requiredSarh != SarhIllumFamily.None
                    && guidance != GuidanceFamily.SARH
                    && guidance != GuidanceFamily.TVM
                    && guidance != GuidanceFamily.Unknown)
                {
                    warnings.Add($"{ctx}: Clamped RequiredSarhFamily=None because GuidanceFamily={guidance} does not use CW/TVM SARH illumination.");
                    requiredSarh = SarhIllumFamily.None;
                    clampedCount++;
                }

                var profile = new MissileProfile(raw.NormalizedId, displayName, tier, guidance, allowLor, allowHandoff, requiredSarh);
                resolvedMap[id] = profile;
                return profile;
            }
            finally
            {
                visiting.RemoveAt(visiting.Count - 1);
            }
        }

        private static bool SupportsBlindLorGuidance(GuidanceFamily g)
        {
            return g == GuidanceFamily.ARH
                || g == GuidanceFamily.IR
                || g == GuidanceFamily.ARM
                || g == GuidanceFamily.Command;
        }

        // =========================================================================================
        // VALUE PARSERS (TOLERANT ALIASES)
        // =========================================================================================

        private static string CanonicalizeToken(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '_' || c == '-' || c == ' ' || c == '\t' || c == '/')
                    continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static bool TryParseTier(string raw, out CecTier tier)
        {
            string c = CanonicalizeToken(raw);
            switch (c)
            {
                case "0":
                case "t0":
                case "tier0":
                case "none":
                case "standalone":
                    tier = CecTier.Tier0;
                    return true;
                case "1":
                case "t1":
                case "tier1":
                case "cec":
                case "fullcec":
                    tier = CecTier.Tier1;
                    return true;
                case "2":
                case "t2":
                case "tier2":
                case "midcourse":
                    tier = CecTier.Tier2;
                    return true;
                case "3":
                case "t3":
                case "tier3":
                case "local":
                case "legacy":
                    tier = CecTier.Tier3;
                    return true;
                default:
                    tier = CecTier.Tier3;
                    return false;
            }
        }

        private static bool TryParseBool(string raw, out bool value)
        {
            string c = CanonicalizeToken(raw);
            switch (c)
            {
                case "true":
                case "1":
                case "yes":
                case "y":
                case "on":
                    value = true;
                    return true;
                case "false":
                case "0":
                case "no":
                case "n":
                case "off":
                    value = false;
                    return true;
                default:
                    value = false;
                    return false;
            }
        }

        private static DatalinkStandard ParseDatalinks(string raw, string ctx, List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DatalinkStandard.None;

            string[] parts = raw.Split(new[] { ',', '|', '+', ';' }, StringSplitOptions.RemoveEmptyEntries);
            DatalinkStandard result = DatalinkStandard.None;

            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (token.Length == 0)
                    continue;

                if (TryParseSingleDatalink(token, out DatalinkStandard flag))
                {
                    result |= flag;
                }
                else
                {
                    warnings.Add($"{ctx}: Unknown DatalinkStandard token '{token}' ignored.");
                }
            }

            return result;
        }

        private static bool TryParseSingleDatalink(string raw, out DatalinkStandard flag)
        {
            string c = CanonicalizeToken(raw);
            switch (c)
            {
                case "none":
                    flag = DatalinkStandard.None;
                    return true;
                case "usg2cec":
                case "usg2":
                case "usg3":
                case "usg23":
                case "cec":
                case "nifcca":
                    flag = DatalinkStandard.Usg2Cec;
                    return true;
                case "ttnt":
                    flag = DatalinkStandard.Ttnt;
                    return true;
                case "link16":
                case "l16":
                case "mids":
                case "jtids":
                case "tadlj":
                case "tadilj":
                case "meteordl":
                case "paamsc2":
                case "paams":
                    flag = DatalinkStandard.Link16;
                    return true;
                case "link11":
                case "l11":
                case "tadila":
                    flag = DatalinkStandard.Link11;
                    return true;
                case "ifdl":
                    flag = DatalinkStandard.Ifdl;
                    return true;
                case "madl":
                    flag = DatalinkStandard.Madl;
                    return true;
                case "jsidls":
                case "planjsidls":
                case "plajoint":
                    flag = DatalinkStandard.Jsidls;
                    return true;
                case "hn900":
                case "datalink4":
                    flag = DatalinkStandard.Hn900;
                    return true;
                case "ruforttvm":
                case "forttvm":
                case "fort":
                case "fortpoliment":
                case "poliment":
                    flag = DatalinkStandard.RuFortTvm;
                    return true;
                case "tks2apd518":
                case "tks2":
                case "apd518":
                case "shmel":
                case "s111":
                    flag = DatalinkStandard.Tks2Apd518;
                    return true;
                case "runavaltactical":
                case "runaval":
                case "ruc4i":
                    flag = DatalinkStandard.RuNavalTactical;
                    return true;
                case "satcomuplink":
                case "satcom":
                    flag = DatalinkStandard.SatcomUplink;
                    return true;
                default:
                    flag = DatalinkStandard.None;
                    return false;
            }
        }

        private static bool TryParseSarhFamily(string raw, out SarhIllumFamily family)
        {
            string c = CanonicalizeToken(raw);
            switch (c)
            {
                case "none":
                case "":
                    family = SarhIllumFamily.None;
                    return true;
                case "usnatoxbandcw":
                case "usnato":
                case "natocw":
                case "xbandcw":
                case "spg62":
                case "euroicwi":
                case "icwi":
                case "aspidecw":
                case "aspide":
                case "taiwanskybow":
                case "skybow":
                    family = SarhIllumFamily.UsNatoXBandCw;
                    return true;
                case "ruforttvm":
                case "forttvm":
                case "fort":
                    family = SarhIllumFamily.RuFortTvm;
                    return true;
                case "rushtilcw":
                case "shtilcw":
                case "shtil":
                case "rubukcw":
                case "bukcw":
                case "buk":
                    family = SarhIllumFamily.RuShtilCw;
                    return true;
                case "planhhq9":
                case "plantvm":
                case "hhq9":
                case "hq9":
                    family = SarhIllumFamily.PlanHhq9;
                    return true;
                case "planhhq16":
                case "planshtilcw":
                case "hhq16":
                case "hq16":
                    family = SarhIllumFamily.PlanHhq16;
                    return true;
                case "ruzaslonpesa":
                case "zaslonpesa":
                case "zaslon":
                    family = SarhIllumFamily.RuZaslonPesa;
                    return true;
                default:
                    family = SarhIllumFamily.None;
                    return false;
            }
        }

        private static bool TryParseGuidanceFamily(string raw, out GuidanceFamily family)
        {
            string c = CanonicalizeToken(raw);
            switch (c)
            {
                case "unknown":
                case "":
                    family = GuidanceFamily.Unknown;
                    return true;
                case "arh":
                case "active":
                case "activeradar":
                case "activeradarhoming":
                    family = GuidanceFamily.ARH;
                    return true;
                case "sarh":
                case "semiactive":
                case "semiactiveradar":
                case "semiactiveradarhoming":
                    family = GuidanceFamily.SARH;
                    return true;
                case "tvm":
                case "trackviamissile":
                    family = GuidanceFamily.TVM;
                    return true;
                case "command":
                case "radiocommand":
                case "cmd":
                    family = GuidanceFamily.Command;
                    return true;
                case "ir":
                case "infrared":
                case "irhoming":
                    family = GuidanceFamily.IR;
                    return true;
                case "arm":
                case "antiradiation":
                case "antiradar":
                case "passive":
                case "passiveradar":
                case "passiveradarhoming":
                    family = GuidanceFamily.ARM;
                    return true;
                case "other":
                    family = GuidanceFamily.Other;
                    return true;
                default:
                    family = GuidanceFamily.Unknown;
                    return false;
            }
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Equals(value, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string FormatFileLabel(string modName, string filePath)
        {
            string file = string.IsNullOrEmpty(filePath) ? "<memory>" : Path.GetFileName(filePath);
            return string.IsNullOrEmpty(modName) ? file : $"[{modName}] {file}";
        }

        private static void LogSummaryToGame(ProfileStore store, bool allowOverrides)
        {
            int totalEntries = store.Platforms.Count + store.Radars.Count + store.Missiles.Count;
            if (store.LoadedFileCount > 0 || store.Warnings.Count > 0)
            {
                CecExternalLogBridge.LogInfo(
                    $"[CEC] External profiles loaded: {store.Platforms.Count} platforms, {store.Radars.Count} radars, {store.Missiles.Count} missiles " +
                    $"from {store.LoadedFileCount} file(s) across {store.LoadedModCount}/{store.ScannedModCount} enabled mod(s) " +
                    $"(AllowExternalOverrides={allowOverrides}, Overrides={store.AppliedOverrideCount}, BlockedOverrides={store.BlockedOverrideCount}, Clamped={store.ClampedCount}, Warnings={store.Warnings.Count}).");

                for (int i = 0; i < store.Warnings.Count; i++)
                {
                    CecExternalLogBridge.LogWarning($"[CEC] External profile warning: {store.Warnings[i]}");
                }
            }
            else if (totalEntries == 0)
            {
                CecExternalLogBridge.LogInfo(
                    $"[CEC] External profile scan complete: 0 external profile files found across {store.ScannedModCount} enabled mod(s).");
            }
        }
    }

    /// <summary>
    /// Isolated Sea Power <see cref="FileManager"/> directory reader so
    /// <see cref="CecExternalProfileLoader"/> stays testable without Unity/SeaPower runtime types.
    /// </summary>
    internal static class CecFileManagerScanner
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryGetEnabledModDirectories(
            out List<ExternalModDirectory> directoriesHighestPriorityFirst,
            out int refreshGeneration,
            bool allowPropertyFallback = false)
        {
            directoriesHighestPriorityFirst = null;
            refreshGeneration = -1;

            try
            {
                if (!Singleton<FileManager>.InstanceExists())
                    return false;

                FileManager fm = Singleton<FileManager>.Instance;
                if (fm == null)
                    return false;

                // Read the backing field first so early BepInEx Awake() does not trigger
                // FileManager.RebuildDirectories() before SteamManager.Initialized completes.
                var dirs = fm.directories;
                if (dirs == null || dirs.Count == 0)
                {
                    if (!allowPropertyFallback)
                        return false;

                    dirs = fm.Directories;
                    if (dirs == null || dirs.Count == 0)
                        return false;
                }

                // Verified from SeaPower.FileManager & FileLayerSnapshot:
                // Directories[0] is highest priority (runtime mounts -> user -> Mod1 -> ... -> ModN -> original).
                var result = new List<ExternalModDirectory>(dirs.Count);
                for (int i = 0; i < dirs.Count; i++)
                {
                    SearchDirectory item = dirs[i];
                    if (item == null || !item.IsChecked || item.Kind == LayerKind.Base)
                        continue;

                    DirectoryInfo di = item.DirectoryInfo;
                    if (di == null || !di.Exists)
                        continue;

                    string modName = !string.IsNullOrWhiteSpace(item.Name)
                        ? item.Name.Trim()
                        : di.Name;

                    result.Add(new ExternalModDirectory(modName, di.FullName));
                }

                directoriesHighestPriorityFirst = result;
                refreshGeneration = fm.RefreshGeneration;
                return true;
            }
            catch (Exception ex)
            {
                CecExternalLogBridge.LogWarning($"[CEC] Failed to inspect FileManager.Directories: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Isolated logging bridge so <see cref="CecExternalProfileLoader"/> does not bind BepInEx
    /// logging types during standalone unit tests.
    /// </summary>
    internal static class CecExternalLogBridge
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LogInfo(string message)
        {
            CecPlugin.Log?.LogInfo(message);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LogWarning(string message)
        {
            CecPlugin.Log?.LogWarning(message);
        }
    }

    /// <summary>
    /// Auto-loads or refreshes external CEC profiles whenever Sea Power rebuilds its Mod Manager
    /// search directories (startup after Steam UGC init, Mod Manager Apply, or MissionBundle mount).
    /// </summary>
    [HarmonyPatch(typeof(FileManager), nameof(FileManager.RefreshSearchDirectories))]
    internal static class FileManagerRefreshPatch
    {
        [HarmonyPostfix]
        private static void RefreshSearchDirectories_Postfix()
        {
            try
            {
                CecExternalProfileLoader.OnFileManagerRefreshed();
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] FileManagerRefreshPatch error: {ex.Message}");
            }
        }
    }
}
