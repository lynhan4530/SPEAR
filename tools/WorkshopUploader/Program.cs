using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WorkshopUploader;

internal static class Program
{
    private sealed class Options
    {
        public uint AppId { get; set; }
        public ulong PublishedFileId { get; set; }
        public bool CreateItem { get; set; }
        public string? ContentFolder { get; set; }
        public string? PreviewFile { get; set; }
        public string? Title { get; set; }
        public string? DescriptionFile { get; set; }
        public ERemoteStoragePublishedFileVisibility? Visibility { get; set; }
        public List<ulong> Dependencies { get; } = new();
        public List<string> Tags { get; } = new();
        public List<string> AdditionalPreviews { get; } = new();
        public string ChangeNote { get; set; } = string.Empty;
        public string SteamApiDll { get; set; } = string.Empty;
        public bool DryRun { get; set; }
        public int TimeoutSeconds { get; set; } = 300;
    }

    private static int Main(string[] args)
    {
        Options opts;
        try
        {
            opts = ParseArgs(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Argument error: {ex.Message}");
            PrintUsage();
            return 2;
        }

        if (!File.Exists(opts.SteamApiDll))
        {
            Console.Error.WriteLine($"ERROR: steam_api64.dll not found at: {opts.SteamApiDll}");
            return 3;
        }

        string? fullContentFolder = null;
        if (!string.IsNullOrWhiteSpace(opts.ContentFolder))
        {
            if (!Directory.Exists(opts.ContentFolder))
            {
                Console.Error.WriteLine($"ERROR: Content folder not found: {opts.ContentFolder}");
                return 3;
            }
            fullContentFolder = Path.GetFullPath(opts.ContentFolder);
        }

        string? fullPreviewFile = null;
        if (!string.IsNullOrWhiteSpace(opts.PreviewFile))
        {
            fullPreviewFile = Path.GetFullPath(opts.PreviewFile);
            if (!File.Exists(fullPreviewFile))
            {
                Console.Error.WriteLine($"ERROR: Preview file not found: {fullPreviewFile}");
                return 3;
            }
            var previewLen = new FileInfo(fullPreviewFile).Length;
            if (previewLen > 1_000_000)
            {
                Console.Error.WriteLine($"ERROR: Preview file ({previewLen:N0} bytes) exceeds Steam Workshop's 1,000,000-byte limit.");
                return 3;
            }
        }

        string? titleText = null;
        if (!string.IsNullOrWhiteSpace(opts.Title))
        {
            titleText = opts.Title.Trim();
            if (System.Text.Encoding.UTF8.GetByteCount(titleText) > 128)
            {
                Console.Error.WriteLine($"ERROR: Title exceeds Steam Workshop's 128-byte limit ({System.Text.Encoding.UTF8.GetByteCount(titleText)} bytes).");
                return 3;
            }
        }

        string? descriptionText = null;
        string? fullDescriptionFile = null;
        if (!string.IsNullOrWhiteSpace(opts.DescriptionFile))
        {
            fullDescriptionFile = Path.GetFullPath(opts.DescriptionFile);
            if (!File.Exists(fullDescriptionFile))
            {
                Console.Error.WriteLine($"ERROR: Description file not found: {fullDescriptionFile}");
                return 3;
            }
            descriptionText = File.ReadAllText(fullDescriptionFile).Replace("\r\n", "\n");
            if (System.Text.Encoding.UTF8.GetByteCount(descriptionText) > 8000)
            {
                Console.Error.WriteLine($"ERROR: Description exceeds Steam Workshop's 8,000-byte limit ({System.Text.Encoding.UTF8.GetByteCount(descriptionText)} bytes).");
                return 3;
            }
        }

        var fullAdditionalPreviews = new List<string>();
        foreach (string addPath in opts.AdditionalPreviews)
        {
            string fullAdd = Path.GetFullPath(addPath);
            if (!File.Exists(fullAdd))
            {
                Console.Error.WriteLine($"ERROR: Additional preview image not found: {fullAdd}");
                return 3;
            }
            var len = new FileInfo(fullAdd).Length;
            if (len > 1_000_000)
            {
                Console.Error.WriteLine($"ERROR: Additional preview image ({len:N0} bytes) exceeds Steam Workshop's 1,000,000-byte limit: {fullAdd}");
                return 3;
            }
            fullAdditionalPreviews.Add(fullAdd);
        }

        SteamNative.ConfigureDllPath(opts.SteamApiDll);

        // Provide AppId via both environment variables and a transient steam_appid.txt in the tool's output dir.
        Environment.SetEnvironmentVariable("SteamAppId", opts.AppId.ToString());
        Environment.SetEnvironmentVariable("SteamGameId", opts.AppId.ToString());
        string appIdFile = Path.Combine(AppContext.BaseDirectory, "steam_appid.txt");
        string prevCwd = Environment.CurrentDirectory;
        bool initialized = false;

        try
        {
            File.WriteAllText(appIdFile, opts.AppId.ToString());
            Environment.CurrentDirectory = AppContext.BaseDirectory;

            var versionBytes = SteamNative.BuildInterfaceVersionList(
                SteamNative.SteamUtilsVersion,
                SteamNative.SteamUgcVersion,
                SteamNative.SteamUserVersion,
                SteamNative.SteamFriendsVersion);

            IntPtr errBuf = Marshal.AllocHGlobal(1024);
            ESteamAPIInitResult initResult;
            string initErr;
            try
            {
                initResult = SteamNative.SteamInternal_SteamAPI_Init(versionBytes, errBuf);
                initErr = Marshal.PtrToStringUTF8(errBuf) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(errBuf);
            }

            if (initResult != ESteamAPIInitResult.OK)
            {
                Console.Error.WriteLine($"ERROR: SteamAPI init failed ({initResult}): {initErr}");
                Console.Error.WriteLine("Make sure the Steam desktop client is running and logged in.");
                return 4;
            }

            initialized = true;

            int hUser = SteamNative.SteamAPI_GetHSteamUser();
            int hPipe = SteamNative.SteamAPI_GetHSteamPipe();
            if (hPipe == 0)
            {
                Console.Error.WriteLine("ERROR: SteamAPI returned HSteamPipe = 0.");
                return 4;
            }

            IntPtr client = SteamNative.SteamInternal_CreateInterface(SteamNative.ToUtf8Z(SteamNative.SteamClientVersion));
            if (client == IntPtr.Zero)
            {
                Console.Error.WriteLine($"ERROR: Could not acquire {SteamNative.SteamClientVersion} interface.");
                return 4;
            }

            IntPtr user = SteamNative.ISteamClient_GetISteamUser(client, hUser, hPipe, SteamNative.ToUtf8Z(SteamNative.SteamUserVersion));
            IntPtr friends = SteamNative.ISteamClient_GetISteamFriends(client, hUser, hPipe, SteamNative.ToUtf8Z(SteamNative.SteamFriendsVersion));
            IntPtr utils = SteamNative.ISteamClient_GetISteamUtils(client, hPipe, SteamNative.ToUtf8Z(SteamNative.SteamUtilsVersion));
            IntPtr ugc = SteamNative.ISteamClient_GetISteamUGC(client, hUser, hPipe, SteamNative.ToUtf8Z(SteamNative.SteamUgcVersion));

            if (user == IntPtr.Zero || utils == IntPtr.Zero || ugc == IntPtr.Zero)
            {
                Console.Error.WriteLine("ERROR: Failed to obtain required Steam interfaces (ISteamUser / ISteamUtils / ISteamUGC).");
                return 4;
            }

            ulong steamId = SteamNative.ISteamUser_GetSteamID(user);
            string persona = friends != IntPtr.Zero
                ? (Marshal.PtrToStringUTF8(SteamNative.ISteamFriends_GetPersonaName(friends)) ?? "(unknown)")
                : "(unknown)";

            Console.WriteLine($"Connected to Steam as: {persona} (SteamID64: {steamId})");
            Console.WriteLine($"AppId:                 {opts.AppId}");
            Console.WriteLine($"Mode:                  {(opts.CreateItem ? "CREATE NEW ITEM" : "UPDATE EXISTING ITEM")}");
            Console.WriteLine($"PublishedFileId:       {(opts.CreateItem ? "(new item will be created)" : opts.PublishedFileId.ToString())}");
            Console.WriteLine($"Visibility:            {(opts.Visibility.HasValue ? opts.Visibility.Value.ToString() : "(unchanged)")}");
            Console.WriteLine($"Content folder:        {(fullContentFolder != null ? fullContentFolder : "(unchanged / metadata-only)")}");
            Console.WriteLine($"Preview update:        {(fullPreviewFile != null ? fullPreviewFile : "(unchanged)")}");
            Console.WriteLine($"Title update:          {(titleText != null ? titleText : "(unchanged)")}");
            Console.WriteLine($"Description update:    {(fullDescriptionFile != null ? $"{fullDescriptionFile} ({descriptionText!.Length} chars)" : "(unchanged)")}");
            Console.WriteLine($"Tags update:           {(opts.Tags.Count > 0 ? string.Join(", ", opts.Tags) : "(unchanged)")}");
            Console.WriteLine($"Dependencies to add:   {(opts.Dependencies.Count > 0 ? string.Join(", ", opts.Dependencies) : "(none)")}");
            Console.WriteLine($"Gallery images to add: {(fullAdditionalPreviews.Count > 0 ? fullAdditionalPreviews.Count.ToString() : "0")}");
            foreach (var p in fullAdditionalPreviews)
                Console.WriteLine($"  + {p}");
            Console.WriteLine($"Change note:           {(string.IsNullOrEmpty(opts.ChangeNote) ? "(empty)" : opts.ChangeNote)}");

            if (opts.DryRun)
            {
                Console.WriteLine();
                Console.WriteLine("DRY RUN OK: Steam connection, ISteamUGC interface, and local files verified. No changes were uploaded.");
                return 0;
            }

            ulong targetItemId = opts.PublishedFileId;
            if (opts.CreateItem)
            {
                Console.WriteLine();
                Console.WriteLine("Creating new Steam Workshop item...");
                // EWorkshopFileType.k_EWorkshopFileTypeCommunity = 0
                ulong createCall = SteamNative.ISteamUGC_CreateItem(ugc, opts.AppId, 0);
                if (createCall == 0)
                {
                    Console.Error.WriteLine("ERROR: ISteamUGC.CreateItem returned invalid SteamAPICall_t (0).");
                    return 5;
                }

                var createResult = WaitForCallResult<CreateItemResult_t>(utils, createCall, CreateItemResult_t.CallbackId, opts.TimeoutSeconds, out string? createErr);
                if (!createResult.HasValue)
                {
                    Console.Error.WriteLine($"ERROR: {createErr}");
                    return 6;
                }

                var cr = createResult.Value;
                Console.WriteLine($"CreateItem result: {SteamNative.DescribeEResult(cr.Result)} (code {cr.Result})");
                if (cr.UserNeedsToAcceptWorkshopLegalAgreement)
                {
                    Console.WriteLine("ACTION REQUIRED: Steam requires you to accept the Workshop Legal Agreement:");
                    Console.WriteLine("  https://steamcommunity.com/sharedfiles/workshoplegalagreement");
                }
                if (cr.Result != 1 || cr.PublishedFileId == 0)
                {
                    return 7;
                }

                targetItemId = cr.PublishedFileId;
                Console.WriteLine($"Created Workshop Item ID: {targetItemId}");
            }

            Console.WriteLine();
            Console.WriteLine("Starting Steam Workshop item update...");
            ulong updateHandle = SteamNative.ISteamUGC_StartItemUpdate(ugc, opts.AppId, targetItemId);
            if (updateHandle == 0)
            {
                Console.Error.WriteLine("ERROR: ISteamUGC.StartItemUpdate returned an invalid handle (0).");
                return 5;
            }

            if (fullContentFolder != null)
            {
                if (!SteamNative.ISteamUGC_SetItemContent(ugc, updateHandle, SteamNative.ToUtf8Z(fullContentFolder)))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.SetItemContent failed for: {fullContentFolder}");
                    return 5;
                }
            }

            if (titleText != null)
            {
                if (!SteamNative.ISteamUGC_SetItemTitle(ugc, updateHandle, SteamNative.ToUtf8Z(titleText)))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.SetItemTitle failed.");
                    return 5;
                }
            }

            if (descriptionText != null)
            {
                if (!SteamNative.ISteamUGC_SetItemDescription(ugc, updateHandle, SteamNative.ToUtf8Z(descriptionText)))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.SetItemDescription failed.");
                    return 5;
                }
            }

            if (opts.Visibility.HasValue)
            {
                if (!SteamNative.ISteamUGC_SetItemVisibility(ugc, updateHandle, opts.Visibility.Value))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.SetItemVisibility failed for: {opts.Visibility.Value}");
                    return 5;
                }
            }

            if (opts.Tags.Count > 0)
            {
                var tagPtrs = new IntPtr[opts.Tags.Count];
                try
                {
                    for (int t = 0; t < opts.Tags.Count; t++)
                    {
                        var utf8 = SteamNative.ToUtf8Z(opts.Tags[t]);
                        tagPtrs[t] = Marshal.AllocHGlobal(utf8.Length);
                        Marshal.Copy(utf8, 0, tagPtrs[t], utf8.Length);
                    }
                    IntPtr arrayPtr = Marshal.AllocHGlobal(IntPtr.Size * tagPtrs.Length);
                    try
                    {
                        Marshal.Copy(tagPtrs, 0, arrayPtr, tagPtrs.Length);
                        var tagArray = new SteamParamStringArray_t { Strings = arrayPtr, NumStrings = tagPtrs.Length };
                        if (!SteamNative.ISteamUGC_SetItemTags(ugc, updateHandle, ref tagArray, false))
                        {
                            Console.Error.WriteLine("ERROR: ISteamUGC.SetItemTags failed.");
                            return 5;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(arrayPtr);
                    }
                }
                finally
                {
                    foreach (var p in tagPtrs)
                    {
                        if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
                    }
                }
            }

            if (fullPreviewFile != null)
            {
                if (!SteamNative.ISteamUGC_SetItemPreview(ugc, updateHandle, SteamNative.ToUtf8Z(fullPreviewFile)))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.SetItemPreview failed for: {fullPreviewFile}");
                    return 5;
                }
            }

            foreach (var addPreview in fullAdditionalPreviews)
            {
                // EItemPreviewType.k_EItemPreviewType_Image = 0
                if (!SteamNative.ISteamUGC_AddItemPreviewFile(ugc, updateHandle, SteamNative.ToUtf8Z(addPreview), 0))
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.AddItemPreviewFile failed for: {addPreview}");
                    return 5;
                }
            }

            ulong apiCall = SteamNative.ISteamUGC_SubmitItemUpdate(ugc, updateHandle, SteamNative.ToUtf8Z(opts.ChangeNote));
            if (apiCall == 0)
            {
                Console.Error.WriteLine("ERROR: ISteamUGC.SubmitItemUpdate returned invalid SteamAPICall_t (0).");
                return 5;
            }

            var sw = Stopwatch.StartNew();
            EItemUpdateStatus lastStatus = EItemUpdateStatus.Invalid;
            int lastPercent = -1;

            while (true)
            {
                SteamNative.SteamAPI_RunCallbacks();

                var status = SteamNative.ISteamUGC_GetItemUpdateProgress(ugc, updateHandle, out ulong processed, out ulong total);
                int pct = total > 0 ? (int)Math.Min(100, (processed * 100UL) / total) : -1;

                if (status != EItemUpdateStatus.Invalid && (status != lastStatus || pct != lastPercent))
                {
                    if (total > 0)
                        Console.WriteLine($"  [{status}] {pct}% ({processed:N0} / {total:N0} bytes)");
                    else
                        Console.WriteLine($"  [{status}]...");
                    lastStatus = status;
                    lastPercent = pct;
                }

                if (SteamNative.ISteamUtils_IsAPICallCompleted(utils, apiCall, out bool callFailed))
                {
                    if (callFailed)
                    {
                        Console.Error.WriteLine("ERROR: Steam API call failed before returning a result.");
                        return 6;
                    }

                    int structSize = Marshal.SizeOf<SubmitItemUpdateResult_t>();
                    IntPtr resultPtr = Marshal.AllocHGlobal(structSize);
                    try
                    {
                        bool gotResult = SteamNative.ISteamUtils_GetAPICallResult(
                            utils,
                            apiCall,
                            resultPtr,
                            structSize,
                            SubmitItemUpdateResult_t.CallbackId,
                            out bool resultFailed);

                        if (!gotResult || resultFailed)
                        {
                            Console.Error.WriteLine("ERROR: Failed to read SubmitItemUpdateResult_t from Steam.");
                            return 6;
                        }

                        var result = Marshal.PtrToStructure<SubmitItemUpdateResult_t>(resultPtr);
                        Console.WriteLine();
                        Console.WriteLine($"Steam Workshop result: {SteamNative.DescribeEResult(result.Result)} (code {result.Result})");

                        if (result.UserNeedsToAcceptWorkshopLegalAgreement)
                        {
                            Console.WriteLine("ACTION REQUIRED: Steam requires you to accept the Workshop Legal Agreement:");
                            Console.WriteLine($"  https://steamcommunity.com/sharedfiles/workshoplegalagreement");
                        }

                        if (result.Result != 1)
                        {
                            return 7;
                        }

                        targetItemId = result.PublishedFileId != 0 ? result.PublishedFileId : targetItemId;
                        break;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(resultPtr);
                    }
                }

                if (sw.Elapsed.TotalSeconds > opts.TimeoutSeconds)
                {
                    Console.Error.WriteLine($"ERROR: Timed out waiting for Steam Workshop upload after {opts.TimeoutSeconds}s.");
                    return 6;
                }

                Thread.Sleep(100);
            }

            foreach (ulong depId in opts.Dependencies)
            {
                Console.WriteLine($"Adding required dependency {depId} to {targetItemId}...");
                ulong depCall = SteamNative.ISteamUGC_AddDependency(ugc, targetItemId, depId);
                if (depCall == 0)
                {
                    Console.Error.WriteLine($"ERROR: ISteamUGC.AddDependency returned invalid SteamAPICall_t (0) for {depId}.");
                    return 5;
                }

                var depResult = WaitForCallResult<AddUGCDependencyResult_t>(utils, depCall, AddUGCDependencyResult_t.CallbackId, opts.TimeoutSeconds, out string? depErr);
                if (!depResult.HasValue)
                {
                    Console.Error.WriteLine($"ERROR: {depErr}");
                    return 6;
                }

                Console.WriteLine($"  AddDependency({depId}): {SteamNative.DescribeEResult(depResult.Value.Result)} (code {depResult.Value.Result})");
                if (depResult.Value.Result != 1)
                {
                    return 7;
                }
            }

            Console.WriteLine($"Workshop URL: https://steamcommunity.com/sharedfiles/filedetails/?id={targetItemId}");
            return 0;
        }
        finally
        {
            if (initialized)
            {
                try { SteamNative.SteamAPI_Shutdown(); } catch { }
            }
            Environment.CurrentDirectory = prevCwd;
            try
            {
                if (File.Exists(appIdFile))
                    File.Delete(appIdFile);
            }
            catch { }
        }
    }

    private static T? WaitForCallResult<T>(IntPtr utils, ulong apiCall, int callbackId, int timeoutSeconds, out string? error) where T : struct
    {
        error = null;
        var sw = Stopwatch.StartNew();
        while (true)
        {
            SteamNative.SteamAPI_RunCallbacks();
            if (SteamNative.ISteamUtils_IsAPICallCompleted(utils, apiCall, out bool callFailed))
            {
                if (callFailed)
                {
                    error = $"Steam API call failed for callback {callbackId}.";
                    return null;
                }

                int structSize = Marshal.SizeOf<T>();
                IntPtr ptr = Marshal.AllocHGlobal(structSize);
                try
                {
                    bool ok = SteamNative.ISteamUtils_GetAPICallResult(utils, apiCall, ptr, structSize, callbackId, out bool resultFailed);
                    if (!ok || resultFailed)
                    {
                        error = $"Failed to read callback {callbackId} result from Steam.";
                        return null;
                    }
                    return Marshal.PtrToStructure<T>(ptr);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }

            if (sw.Elapsed.TotalSeconds > timeoutSeconds)
            {
                error = $"Timed out waiting for Steam callback {callbackId} after {timeoutSeconds}s.";
                return null;
            }
            Thread.Sleep(100);
        }
    }

    private static ERemoteStoragePublishedFileVisibility ParseVisibility(string value) => value.Trim().ToLowerInvariant() switch
    {
        "public" => ERemoteStoragePublishedFileVisibility.Public,
        "friends" or "friendsonly" or "friends-only" => ERemoteStoragePublishedFileVisibility.FriendsOnly,
        "private" => ERemoteStoragePublishedFileVisibility.Private,
        "unlisted" => ERemoteStoragePublishedFileVisibility.Unlisted,
        _ => throw new ArgumentException($"Invalid --visibility '{value}'. Expected: public, friends, private, or unlisted.")
    };

    private static Options ParseArgs(string[] args)
    {
        var opts = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--app-id":
                    opts.AppId = uint.Parse(RequireNext(args, ref i, arg));
                    break;
                case "--item-id":
                    opts.PublishedFileId = ulong.Parse(RequireNext(args, ref i, arg));
                    break;
                case "--create":
                    opts.CreateItem = true;
                    break;
                case "--content":
                    opts.ContentFolder = RequireNext(args, ref i, arg);
                    break;
                case "--preview":
                    opts.PreviewFile = RequireNext(args, ref i, arg);
                    break;
                case "--title":
                    opts.Title = RequireNext(args, ref i, arg);
                    break;
                case "--description-file":
                    opts.DescriptionFile = RequireNext(args, ref i, arg);
                    break;
                case "--visibility":
                    opts.Visibility = ParseVisibility(RequireNext(args, ref i, arg));
                    break;
                case "--dependency":
                    opts.Dependencies.Add(ulong.Parse(RequireNext(args, ref i, arg)));
                    break;
                case "--tag":
                    opts.Tags.Add(RequireNext(args, ref i, arg));
                    break;
                case "--add-preview":
                    opts.AdditionalPreviews.Add(RequireNext(args, ref i, arg));
                    break;
                case "--note":
                    opts.ChangeNote = RequireNext(args, ref i, arg);
                    break;
                case "--steam-api":
                    opts.SteamApiDll = RequireNext(args, ref i, arg);
                    break;
                case "--timeout":
                    opts.TimeoutSeconds = int.Parse(RequireNext(args, ref i, arg));
                    break;
                case "--dry-run":
                    opts.DryRun = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument: {arg}");
            }
        }

        if (opts.AppId == 0) throw new ArgumentException("--app-id is required.");
        if (!opts.CreateItem && opts.PublishedFileId == 0) throw new ArgumentException("Either --create or --item-id is required.");
        if (opts.CreateItem && opts.PublishedFileId != 0) throw new ArgumentException("Do not specify both --create and --item-id.");
        if (string.IsNullOrWhiteSpace(opts.ContentFolder) && string.IsNullOrWhiteSpace(opts.Title) && string.IsNullOrWhiteSpace(opts.DescriptionFile) && string.IsNullOrWhiteSpace(opts.PreviewFile) && opts.AdditionalPreviews.Count == 0 && !opts.Visibility.HasValue && opts.Dependencies.Count == 0 && opts.Tags.Count == 0)
            throw new ArgumentException("At least one update option (--content, --title, --description-file, --preview, --add-preview, --visibility, --dependency, or --tag) is required.");
        if (string.IsNullOrWhiteSpace(opts.SteamApiDll)) throw new ArgumentException("--steam-api is required.");
        return opts;
    }

    private static string RequireNext(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"Missing value after {flag}");
        return args[++index];
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: WorkshopUploader --app-id <id> (--item-id <workshopId> | --create) --steam-api <steam_api64.dll> [--content <dir>] [--title <text>] [--visibility <public|friends|private|unlisted>] [--dependency <workshopId> ...] [--tag <tag> ...] [--note <text>] [--preview <file>] [--description-file <file>] [--add-preview <file> ...] [--dry-run] [--timeout <sec>]");
    }
}
