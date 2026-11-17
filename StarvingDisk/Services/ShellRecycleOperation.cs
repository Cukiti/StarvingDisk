using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class ShellRecycleOperation
{
    // IFileOperation requires STA; no window/message UI is created by this worker.
    public static RecycleReceipt Recycle(string path) => Recycle(path, null);
    internal static RecycleReceipt Recycle(string path, FileItem? reviewed) => OnSta(() => RecycleCore(path, reviewed));
    internal static T OnSta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return action();
        T? result = default;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() => { try { result = action(); } catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); } });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result!;
    }
    private static RecycleReceipt RecycleCore(string path, FileItem? reviewed)
    {
        new ProtectionService().EnsurePathAllowed(path);
        var capability = new RecycleCapabilityService().Check(path);
        if (!capability.CanAttempt) throw new IOException(capability.Reason);
        var snapshot = reviewed ?? VerifiedFileHasher.Capture(path);
        var storage = new FileStorageInfoReader().Read(path, snapshot.SizeBytes);
        if (storage.Identity is not { } identity || storage.LinkCount != 1)
            throw new IOException("La identidad o los enlaces del archivo no permiten verificar el reciclaje.");
        if (snapshot.StorageInfo?.Identity is { } expected && expected != identity)
            throw new IOException("La identidad del archivo cambió antes del envío. Vuelve a analizar.");
        var sink = new RecycleProgressSink(snapshot, identity, capability.RootPath);
        IFileOperation? operation = null;
        IShellItem? item = null;
        try
        {
            operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), true)!)!;
            // Recycle explicitly, fail on errors, never elevate or show progress/confirmation UI.
            Marshal.ThrowExceptionForHR(operation.SetOperationFlags(0x00080000 | 0x20000000 | 0x00100000 | 0x0400 | 0x0004 | 0x0010 | 0x2000 | 0x1000));
            var iid = typeof(IShellItem).GUID;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(snapshot.FullPath, IntPtr.Zero, ref iid, out item));
            Marshal.ThrowExceptionForHR(operation.DeleteItem(item, sink));
            var result = operation.PerformOperations();
            // A verified per-item result takes precedence over a later batch-level abort.
            if (sink.Guard.RecyclingConfirmed && sink.Receipt is not null && !File.Exists(path)) return sink.Receipt;
            if (sink.Failure is { } failure) ExceptionDispatchInfo.Throw(failure);
            if (result < 0)
                throw new IOException("Windows no confirmó el envío a la Papelera. Revisa el origen y la Papelera.",
                    Marshal.GetExceptionForHR(result, new IntPtr(-1)));
            Marshal.ThrowExceptionForHR(operation.GetAnyOperationsAborted(out var aborted));
            if (aborted || !sink.Guard.RecyclingConfirmed || sink.Receipt is null || File.Exists(path))
                throw new IOException("Windows no confirmó el archivo en la Papelera. Revisa la ubicación original y la Papelera.");
            return sink.Receipt;
        }
        finally
        {
            GC.KeepAlive(sink);
            if (item is not null) Marshal.FinalReleaseComObject(item);
            if (operation is not null) Marshal.FinalReleaseComObject(operation);
        }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class RecycleProgressSink(FileItem snapshot, FileIdentity identity, string root) : IFileOperationProgressSink
{
    public RecycleOperationGuard Guard { get; } = new();
    public RecycleReceipt? Receipt { get; private set; }
    public string? Error => Failure?.Message;
    internal Exception? Failure { get; private set; }
    public int PreDeleteItem(uint flags, IShellItem item)
    {
        if (Guard.BeforeDelete(flags) < 0)
        {
            Failure = new IOException("Windows no indicó un envío a Papelera. Se canceló para evitar la eliminación permanente.");
            return RecycleOperationGuard.Abort;
        }
        try
        {
            new ProtectionService().EnsurePathAllowed(snapshot.FullPath);
            var info = new FileInfo(snapshot.FullPath);
            var current = new FileStorageInfoReader().Read(snapshot.FullPath, snapshot.SizeBytes);
            if (!string.Equals(item.FilePath(), snapshot.FullPath, StringComparison.OrdinalIgnoreCase) ||
                !info.Exists || info.Length != snapshot.SizeBytes || info.LastWriteTimeUtc != snapshot.ModifiedUtc ||
                info.CreationTimeUtc != snapshot.CreatedUtc || current.Identity != identity || current.LinkCount != 1)
                throw new IOException("El archivo cambió antes del envío. Vuelve a analizar.");
            return 0;
        }
        catch (Exception ex) { Failure = ex; return RecycleOperationGuard.Abort; }
    }
    public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? recycled)
    {
        try
        {
            if (result < 0 || recycled is null)
                throw new IOException("Windows no devolvió un archivo reciclado. Revisa la Papelera y el origen.",
                    result < 0 ? Marshal.GetExceptionForHR(result, new IntPtr(-1)) : null);
            var path = recycled.FilePath();
            var prefix = Path.Combine(root, "$Recycle.Bin") + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("No se pudo verificar la ubicación en la papelera.");
            var info = new FileInfo(path);
            var current = new FileStorageInfoReader().Read(path, snapshot.SizeBytes);
            if (!info.Exists || info.Length != snapshot.SizeBytes || info.LastWriteTimeUtc != snapshot.ModifiedUtc || current.Identity != identity)
                throw new IOException("No se pudo verificar la identidad del archivo en la papelera. Revisa la Papelera manualmente.");
            if (Guard.AfterDelete(result, true) < 0) return RecycleOperationGuard.Abort;
            Receipt = new(snapshot.FullPath, path, snapshot.SizeBytes, snapshot.ModifiedUtc, identity) { VolumeRoot = root };
            return 0;
        }
        catch (Exception ex) { Failure ??= ex; return Guard.AfterDelete(result, false); }
    }
    public int StartOperations() => 0;
    public int FinishOperations(int result) => 0;
    public int PreRenameItem(uint flags, IShellItem item, string name) => RecycleOperationGuard.Abort;
    public int PostRenameItem(uint flags, IShellItem item, string name, int result, IShellItem? created) => 0;
    public int PreMoveItem(uint flags, IShellItem item, IShellItem destination, string? name) => RecycleOperationGuard.Abort;
    public int PostMoveItem(uint flags, IShellItem item, IShellItem destination, string? name, int result, IShellItem? created) => 0;
    public int PreCopyItem(uint flags, IShellItem item, IShellItem destination, string? name) => RecycleOperationGuard.Abort;
    public int PostCopyItem(uint flags, IShellItem item, IShellItem destination, string? name, int result, IShellItem? created) => 0;
    public int PreNewItem(uint flags, IShellItem destination, string name) => RecycleOperationGuard.Abort;
    public int PostNewItem(uint flags, IShellItem destination, string name, string? template, uint attributes, int result, IShellItem? created) => 0;
    public int UpdateProgress(uint total, uint completed) => 0;
    public int ResetTimer() => 0;
    public int PauseTimer() => 0;
    public int ResumeTimer() => 0;
}

public static class ShellItemPath
{
    public static string FilePath(this IShellItem item)
    {
        Marshal.ThrowExceptionForHR(item.GetDisplayName(0x80058000, out var pointer));
        try { return Marshal.PtrToStringUni(pointer) ?? throw new IOException("El elemento no tiene ruta de archivo."); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }
}

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr value);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint kind, out IntPtr name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name);
    [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, IShellItem? created);
    [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? created);
    [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name);
    [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, int result, IShellItem? created);
    [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
    [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem? recycled);
    [PreserveSig] int PreNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
    [PreserveSig] int PostNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, IShellItem? created);
    [PreserveSig] int UpdateProgress(uint total, uint completed);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperation
{
    [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
    [PreserveSig] int Unadvise(uint cookie);
    [PreserveSig] int SetOperationFlags(uint flags);
    [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
    [PreserveSig] int SetProgressDialog([MarshalAs(UnmanagedType.Interface)] object dialog);
    [PreserveSig] int SetProperties([MarshalAs(UnmanagedType.Interface)] object properties);
    [PreserveSig] int SetOwnerWindow(IntPtr owner);
    [PreserveSig] int ApplyPropertiesToItem(IShellItem item);
    [PreserveSig] int ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object items);
    [PreserveSig] int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IFileOperationProgressSink sink);
    [PreserveSig] int RenameItems([MarshalAs(UnmanagedType.IUnknown)] object items, [MarshalAs(UnmanagedType.LPWStr)] string name);
    [PreserveSig] int MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink sink);
    [PreserveSig] int MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem destination);
    [PreserveSig] int CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, IFileOperationProgressSink sink);
    [PreserveSig] int CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem destination);
    [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink sink);
    [PreserveSig] int DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
    [PreserveSig] int NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink sink);
    [PreserveSig] int PerformOperations();
    [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
}
