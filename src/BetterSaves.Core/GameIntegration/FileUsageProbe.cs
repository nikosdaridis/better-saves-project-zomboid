using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BetterSaves.GameIntegration;

public sealed record FileUserInfo(int ProcessId, string ApplicationName);

/// <summary>
/// While Windows looks for the answer, other programs can fail to read, write or delete the files asked about.
/// </summary>
public static partial class FileUsageProbe
{
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>
    /// Returns an empty list when no process has one open, and also when the system cannot tell.
    /// </summary>
    public static List<FileUserInfo> FindProcessesUsing(IReadOnlyList<string> filePaths)
    {
        if (!OperatingSystem.IsWindows() || filePaths.Count == 0)
        {
            return [];
        }

        return FindProcessesUsingOnWindows(filePaths);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe List<FileUserInfo> FindProcessesUsingOnWindows(IReadOnlyList<string> filePaths)
    {
        List<FileUserInfo> fileUsers = [];
        char* sessionKey = stackalloc char[RestartManager.SESSION_KEY_LENGTH + 1];

        if (RestartManager.RmStartSession(out uint sessionHandle, 0, sessionKey) != RestartManager.ERROR_SUCCESS)
        {
            return fileUsers;
        }

        try
        {
            string[] registeredFilePaths = [.. filePaths];

            if (RestartManager.RmRegisterResources(sessionHandle, (uint)registeredFilePaths.Length, registeredFilePaths, 0, 0, 0, 0) != RestartManager.ERROR_SUCCESS)
            {
                return fileUsers;
            }

            uint processInfoCount = 0;
            int listResult = RestartManager.RmGetList(sessionHandle, out uint processInfoNeeded, ref processInfoCount, null, out _);

            // The first call only asks for the count, and the list can grow before the next call, so it retries.
            for (int attempt = 0; attempt < RestartManager.LIST_ATTEMPT_COUNT && listResult == RestartManager.ERROR_MORE_DATA && processInfoNeeded > 0; attempt++)
            {
                RestartManager.ProcessInfo[] processInfos = new RestartManager.ProcessInfo[processInfoNeeded];
                processInfoCount = processInfoNeeded;

                fixed (RestartManager.ProcessInfo* processInfoPointer = processInfos)
                {
                    listResult = RestartManager.RmGetList(sessionHandle, out processInfoNeeded, ref processInfoCount, processInfoPointer, out _);
                }

                if (listResult == RestartManager.ERROR_SUCCESS)
                {
                    for (int infoIndex = 0; infoIndex < processInfoCount; infoIndex++)
                    {
                        RestartManager.ProcessInfo processInfo = processInfos[infoIndex];
                        fileUsers.Add(new FileUserInfo(checked((int)processInfo.ProcessId), new string(processInfo.ApplicationName)));
                    }
                }
            }

            return fileUsers;
        }
        finally
        {
            _ = RestartManager.RmEndSession(sessionHandle);
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe partial class RestartManager
    {
        public const int ERROR_SUCCESS = 0;
        public const int ERROR_MORE_DATA = 234;
        public const int SESSION_KEY_LENGTH = 32;
        public const int LIST_ATTEMPT_COUNT = 3;

        private const string LIBRARY_NAME = "rstrtmgr.dll";
        private const int APPLICATION_NAME_LENGTH = 256;
        private const int SERVICE_NAME_LENGTH = 64;

        /// <summary>
        /// Mirrors <c>RM_PROCESS_INFO</c>, with the start time in two <c>uint</c> halves so the packing stays at 4 bytes.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInfo
        {
            public uint ProcessId;
            public uint ProcessStartTimeLow;
            public uint ProcessStartTimeHigh;
            public fixed char ApplicationName[APPLICATION_NAME_LENGTH];
            public fixed char ServiceShortName[SERVICE_NAME_LENGTH];
            public int ApplicationType;
            public uint ApplicationStatus;
            public uint TerminalServicesSessionId;
            public int IsRestartable;
        }

        [LibraryImport(LIBRARY_NAME, EntryPoint = "RmStartSession")]
        public static partial int RmStartSession(out uint sessionHandle, uint sessionFlags, char* sessionKey);

        [LibraryImport(LIBRARY_NAME, EntryPoint = "RmEndSession")]
        public static partial int RmEndSession(uint sessionHandle);

        [LibraryImport(LIBRARY_NAME, EntryPoint = "RmRegisterResources", StringMarshalling = StringMarshalling.Utf16)]
        public static partial int RmRegisterResources(
            uint sessionHandle,
            uint fileCount,
            string[] fileNames,
            uint applicationCount,
            nint applications,
            uint serviceCount,
            nint serviceNames);

        [LibraryImport(LIBRARY_NAME, EntryPoint = "RmGetList")]
        public static partial int RmGetList(
            uint sessionHandle,
            out uint processInfoNeeded,
            ref uint processInfoCount,
            ProcessInfo* affectedApplications,
            out uint rebootReasons);
    }
}
