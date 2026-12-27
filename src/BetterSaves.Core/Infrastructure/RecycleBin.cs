using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace BetterSaves.Infrastructure;

public interface IRecycleBin
{
    /// <summary>
    /// Throws <see cref="IOException"/> when it did not take every file, and those it did not take stay where they are.
    /// </summary>
    void Move(IReadOnlyList<string> filePaths);
}

public sealed partial class WindowsRecycleBin : IRecycleBin
{
    private static readonly TimeSpan TIMEOUT = TimeSpan.FromMinutes(2);

    public void Move(IReadOnlyList<string> filePaths)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new IOException("Only Windows has a Recycle Bin.");
        }

        MoveOnWindows(filePaths);
    }

    [SupportedOSPlatform("windows")]
    private static void MoveOnWindows(IReadOnlyList<string> filePaths)
    {
        Exception? failure = null;

        // An exception that left this thread would end the program.
        Thread shellThread = new(() =>
        {
            try
            {
                MoveOnShellThread(filePaths);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true
        };

        // Windows does this work only on a thread of this kind.
        shellThread.SetApartmentState(ApartmentState.STA);
        shellThread.Start();

        if (!shellThread.Join(TIMEOUT))
        {
            throw new IOException($"The Recycle Bin did not answer within {TIMEOUT.TotalSeconds:0} s.");
        }

        if (failure is not null)
        {
            throw new IOException($"The Recycle Bin did not take every file: {failure.Message}", failure);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void MoveOnShellThread(IReadOnlyList<string> filePaths)
    {
        Guid classId = Shell.FILE_OPERATION_CLASS_ID;
        Guid interfaceId = typeof(IFileOperation).GUID;
        Marshal.ThrowExceptionForHR(Shell.CoCreateInstance(in classId, 0, Shell.CLSCTX_INPROC_SERVER, in interfaceId, out IFileOperation operation));

        try
        {
            operation.SetOperationFlags(Shell.FOF_SILENT | Shell.FOF_NOCONFIRMATION | Shell.FOF_NOERRORUI | Shell.FOFX_RECYCLEONDELETE);
            RecycleOnlySink sink = new();

            foreach (string filePath in filePaths)
            {
                AddFile(operation, filePath, sink);
            }

            operation.PerformOperations();

            if (operation.GetAnyOperationsAborted())
            {
                throw new IOException("Windows refused at least one of them.");
            }
        }
        finally
        {
            // Not left to the garbage collector, since the thread that made it must also release it.
            ((ComObject)(object)operation).FinalRelease();
        }
    }

    [SupportedOSPlatform("windows")]
    private static void AddFile(IFileOperation operation, string filePath, RecycleOnlySink sink)
    {
        Guid interfaceId = Shell.SHELL_ITEM_INTERFACE_ID;
        Marshal.ThrowExceptionForHR(Shell.SHCreateItemFromParsingName(filePath, 0, in interfaceId, out nint shellItem));

        try
        {
            operation.DeleteItem(shellItem, sink);
        }
        finally
        {
            Marshal.Release(shellItem);
        }
    }

    [SupportedOSPlatform("windows")]
    private static partial class Shell
    {
        public const uint CLSCTX_INPROC_SERVER = 1;
        public const uint FOF_SILENT = 0x4;
        public const uint FOF_NOCONFIRMATION = 0x10;
        public const uint FOF_NOERRORUI = 0x400;
        public const uint FOFX_RECYCLEONDELETE = 0x80000;
        public const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
        public const int S_OK = 0;
        public const int E_ABORT = unchecked((int)0x80004004);

        public static readonly Guid FILE_OPERATION_CLASS_ID = new("3ad05575-8857-4850-9277-11b85bdb8e09");
        public static readonly Guid SHELL_ITEM_INTERFACE_ID = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

        [LibraryImport("ole32.dll")]
        public static partial int CoCreateInstance(
            in Guid classId,
            nint outerObject,
            uint context,
            in Guid interfaceId,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IFileOperation>))] out IFileOperation instance);

        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        public static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid interfaceId, out nint shellItem);
    }

    /// <summary>
    /// The interface of Windows of the same name, so no method may be moved or left out.
    /// </summary>
    [GeneratedComInterface]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    internal partial interface IFileOperation
    {
        uint Advise(nint sink);

        void Unadvise(uint cookie);

        void SetOperationFlags(uint flags);

        void SetProgressMessage(nint message);

        void SetProgressDialog(nint dialog);

        void SetProperties(nint properties);

        void SetOwnerWindow(nint window);

        void ApplyPropertiesToItem(nint item);

        void ApplyPropertiesToItems(nint items);

        void RenameItem(nint item, nint newName, nint sink);

        void RenameItems(nint items, nint newName);

        void MoveItem(nint item, nint destinationFolder, nint newName, nint sink);

        void MoveItems(nint items, nint destinationFolder);

        void CopyItem(nint item, nint destinationFolder, nint newName, nint sink);

        void CopyItems(nint items, nint destinationFolder);

        void DeleteItem(nint item, IFileOperationProgressSink sink);

        void DeleteItems(nint items);

        void NewItem(nint destinationFolder, uint attributes, nint name, nint templateName, nint sink);

        void PerformOperations();

        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetAnyOperationsAborted();
    }

    /// <summary>
    /// The interface of Windows of the same name, so no method may be moved or left out.
    /// </summary>
    [GeneratedComInterface]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    internal partial interface IFileOperationProgressSink
    {
        void StartOperations();

        void FinishOperations(int result);

        void PreRenameItem(uint flags, nint item, nint newName);

        void PostRenameItem(uint flags, nint item, nint newName, int result, nint newItem);

        void PreMoveItem(uint flags, nint item, nint destinationFolder, nint newName);

        void PostMoveItem(uint flags, nint item, nint destinationFolder, nint newName, int result, nint newItem);

        void PreCopyItem(uint flags, nint item, nint destinationFolder, nint newName);

        void PostCopyItem(uint flags, nint item, nint destinationFolder, nint newName, int result, nint newItem);

        [PreserveSig]
        int PreDeleteItem(uint flags, nint item);

        [PreserveSig]
        int PostDeleteItem(uint flags, nint item, int result, nint recycledItem);

        void PreNewItem(uint flags, nint destinationFolder, nint newName);

        void PostNewItem(uint flags, nint destinationFolder, nint newName, nint templateName, uint attributes, int result, nint newItem);

        void UpdateProgress(uint totalWork, uint doneWork);

        void ResetTimer();

        void PauseTimer();

        void ResumeTimer();
    }

    [GeneratedComClass]
    [SupportedOSPlatform("windows")]
    private sealed partial class RecycleOnlySink : IFileOperationProgressSink
    {
        // Without the flag Windows would delete the file for good.
        public int PreDeleteItem(uint flags, nint item) =>
            (flags & Shell.TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0 ? Shell.S_OK : Shell.E_ABORT;

        // A file that was deleted for good all the same must be the last one.
        public int PostDeleteItem(uint flags, nint item, int result, nint recycledItem) =>
            result >= Shell.S_OK && recycledItem == 0 ? Shell.E_ABORT : Shell.S_OK;

        public void StartOperations()
        {
        }

        public void FinishOperations(int result)
        {
        }

        public void PreRenameItem(uint flags, nint item, nint newName)
        {
        }

        public void PostRenameItem(uint flags, nint item, nint newName, int result, nint newItem)
        {
        }

        public void PreMoveItem(uint flags, nint item, nint destinationFolder, nint newName)
        {
        }

        public void PostMoveItem(uint flags, nint item, nint destinationFolder, nint newName, int result, nint newItem)
        {
        }

        public void PreCopyItem(uint flags, nint item, nint destinationFolder, nint newName)
        {
        }

        public void PostCopyItem(uint flags, nint item, nint destinationFolder, nint newName, int result, nint newItem)
        {
        }

        public void PreNewItem(uint flags, nint destinationFolder, nint newName)
        {
        }

        public void PostNewItem(uint flags, nint destinationFolder, nint newName, nint templateName, uint attributes, int result, nint newItem)
        {
        }

        public void UpdateProgress(uint totalWork, uint doneWork)
        {
        }

        public void ResetTimer()
        {
        }

        public void PauseTimer()
        {
        }

        public void ResumeTimer()
        {
        }
    }
}
