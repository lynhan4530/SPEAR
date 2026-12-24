using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace WorkshopUploader;

internal enum ESteamAPIInitResult : int
{
    OK = 0,
    FailedGeneric = 1,
    NoSteamClient = 2,
    VersionMismatch = 3,
}

internal enum EItemUpdateStatus : int
{
    Invalid = 0,
    PreparingConfig = 1,
    PreparingContent = 2,
    UploadingContent = 3,
    UploadingPreviewFile = 4,
    CommittingChanges = 5,
}

internal enum ERemoteStoragePublishedFileVisibility : int
{
    Public = 0,
    FriendsOnly = 1,
    Private = 2,
    Unlisted = 3,
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
internal struct CreateItemResult_t
{
    public const int CallbackId = 3403;
    public int Result;
    public ulong PublishedFileId;
    [MarshalAs(UnmanagedType.I1)]
    public bool UserNeedsToAcceptWorkshopLegalAgreement;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
internal struct SubmitItemUpdateResult_t
{
    public const int CallbackId = 3404;
    public int Result;
    [MarshalAs(UnmanagedType.I1)]
    public bool UserNeedsToAcceptWorkshopLegalAgreement;
    public ulong PublishedFileId;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
internal struct AddUGCDependencyResult_t
{
    public const int CallbackId = 3412;
    public int Result;
    public ulong PublishedFileId;
    public ulong ChildPublishedFileId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SteamParamStringArray_t
{
    public IntPtr Strings;
    public int NumStrings;
}

internal static class SteamNative
{
    private const string DllName = "steam_api64";
    private static string? _resolvedDllPath;

    public const string SteamClientVersion = "SteamClient023";
    public const string SteamUserVersion = "SteamUser023";
    public const string SteamFriendsVersion = "SteamFriends018";
    public const string SteamUtilsVersion = "SteamUtils010";
    public const string SteamUgcVersion = "STEAMUGC_INTERFACE_VERSION021";

    public static void ConfigureDllPath(string steamApiDllPath)
    {
        _resolvedDllPath = steamApiDllPath;
        NativeLibrary.SetDllImportResolver(typeof(SteamNative).Assembly, ResolveLibrary);
    }

    private static IntPtr ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (string.Equals(libraryName, DllName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(_resolvedDllPath))
        {
            return NativeLibrary.Load(_resolvedDllPath);
        }
        return IntPtr.Zero;
    }

    [DllImport(DllName, EntryPoint = "SteamInternal_SteamAPI_Init", CallingConvention = CallingConvention.Cdecl)]
    public static extern ESteamAPIInitResult SteamInternal_SteamAPI_Init(byte[] pszInternalCheckInterfaceVersions, IntPtr pOutErrMsg);

    [DllImport(DllName, EntryPoint = "SteamAPI_Shutdown", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SteamAPI_Shutdown();

    [DllImport(DllName, EntryPoint = "SteamAPI_RunCallbacks", CallingConvention = CallingConvention.Cdecl)]
    public static extern void SteamAPI_RunCallbacks();

    [DllImport(DllName, EntryPoint = "SteamAPI_GetHSteamPipe", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SteamAPI_GetHSteamPipe();

    [DllImport(DllName, EntryPoint = "SteamAPI_GetHSteamUser", CallingConvention = CallingConvention.Cdecl)]
    public static extern int SteamAPI_GetHSteamUser();

    [DllImport(DllName, EntryPoint = "SteamInternal_CreateInterface", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr SteamInternal_CreateInterface(byte[] ver);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamClient_GetISteamUser", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ISteamClient_GetISteamUser(IntPtr client, int hSteamUser, int hSteamPipe, byte[] pchVersion);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamClient_GetISteamFriends", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ISteamClient_GetISteamFriends(IntPtr client, int hSteamUser, int hSteamPipe, byte[] pchVersion);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamClient_GetISteamUtils", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ISteamClient_GetISteamUtils(IntPtr client, int hSteamPipe, byte[] pchVersion);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamClient_GetISteamUGC", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ISteamClient_GetISteamUGC(IntPtr client, int hSteamUser, int hSteamPipe, byte[] pchVersion);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUser_GetSteamID", CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong ISteamUser_GetSteamID(IntPtr user);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamFriends_GetPersonaName", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ISteamFriends_GetPersonaName(IntPtr friends);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_CreateItem", CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong ISteamUGC_CreateItem(IntPtr ugc, uint nConsumerAppId, int eFileType);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_StartItemUpdate", CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong ISteamUGC_StartItemUpdate(IntPtr ugc, uint nConsumerAppId, ulong nPublishedFileId);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemContent", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemContent(IntPtr ugc, ulong handle, byte[] pszContentFolder);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemTitle", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemTitle(IntPtr ugc, ulong handle, byte[] pchTitle);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemDescription", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemDescription(IntPtr ugc, ulong handle, byte[] pchDescription);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemVisibility", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemVisibility(IntPtr ugc, ulong handle, ERemoteStoragePublishedFileVisibility eVisibility);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemTags", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemTags(IntPtr ugc, ulong handle, ref SteamParamStringArray_t pTags, [MarshalAs(UnmanagedType.I1)] bool bAllowAdminTags);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SetItemPreview", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_SetItemPreview(IntPtr ugc, ulong handle, byte[] pszPreviewFile);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_AddItemPreviewFile", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUGC_AddItemPreviewFile(IntPtr ugc, ulong handle, byte[] pszPreviewFile, int type);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_SubmitItemUpdate", CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong ISteamUGC_SubmitItemUpdate(IntPtr ugc, ulong handle, byte[] pchChangeNote);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_AddDependency", CallingConvention = CallingConvention.Cdecl)]
    public static extern ulong ISteamUGC_AddDependency(IntPtr ugc, ulong nParentPublishedFileID, ulong nChildPublishedFileID);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUGC_GetItemUpdateProgress", CallingConvention = CallingConvention.Cdecl)]
    public static extern EItemUpdateStatus ISteamUGC_GetItemUpdateProgress(IntPtr ugc, ulong handle, out ulong punBytesProcessed, out ulong punBytesTotal);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUtils_IsAPICallCompleted", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUtils_IsAPICallCompleted(IntPtr utils, ulong hSteamAPICall, [MarshalAs(UnmanagedType.I1)] out bool pbFailed);

    [DllImport(DllName, EntryPoint = "SteamAPI_ISteamUtils_GetAPICallResult", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool ISteamUtils_GetAPICallResult(IntPtr utils, ulong hSteamAPICall, IntPtr pCallback, int cubCallback, int iCallbackExpected, [MarshalAs(UnmanagedType.I1)] out bool pbFailed);

    public static byte[] ToUtf8Z(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var result = new byte[bytes.Length + 1];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    public static byte[] BuildInterfaceVersionList(params string[] versions)
    {
        using var ms = new MemoryStream();
        foreach (var v in versions)
        {
            var b = Encoding.ASCII.GetBytes(v);
            ms.Write(b, 0, b.Length);
            ms.WriteByte(0);
        }
        ms.WriteByte(0); // double-NUL terminator required by SteamInternal_SteamAPI_Init
        return ms.ToArray();
    }

    public static string DescribeEResult(int code) => code switch
    {
        1 => "OK (Success)",
        2 => "Fail (Generic failure)",
        3 => "NoConnection (No connection to Steam servers)",
        8 => "InvalidParam (Invalid parameter — check content folder path or Workshop ID)",
        9 => "FileNotFound (Workshop item not found — verify PublishedFileId)",
        15 => "AccessDenied (Signed-in Steam account is not the owner/contributor of this Workshop item)",
        16 => "Timeout (Steam server timed out)",
        20 => "ServiceUnavailable (Steam Workshop servers temporarily unavailable)",
        21 => "NotLoggedOn (Desktop Steam is not logged in)",
        24 => "InsufficientPrivilege (Account lacks Workshop upload privileges)",
        25 => "LimitExceeded (Preview image > 1 MB or Workshop quota exceeded)",
        29 => "DuplicateRequest (An upload for this item is already in progress)",
        44 => "Locked (Workshop item is locked)",
        _ => $"EResult({code})"
    };
}
