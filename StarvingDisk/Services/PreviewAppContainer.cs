using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace StarvingDisk.Services;

// Each image owns a fresh profile; immutable code is shared only within the parent process.
internal sealed class PreviewAppContainer : IDisposable
{
    private readonly PreviewContainerRecovery.Lease _lease;
    private PreviewAppContainer(PreviewContainerRecovery.Lease lease) { _lease = lease; }
    internal string Name => _lease.ProfileName;
    internal string DirectoryPath => _lease.DirectoryPath;
    internal string Sid { get; private set; } = "";
    internal string ProfilePath { get; private set; } = "";
    internal IntPtr SidPointer { get; private set; }
    internal string Executable { get; private set; } = "";
    private bool _disposed;
    private PreviewCodeCache.Access? _code;
    internal string CodeDirectory => Path.GetDirectoryName(Executable)!;

    internal static async Task<PreviewAppContainer> CreateAsync(string executable, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await PreviewContainerRecovery.Startup.WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var context = new PreviewAppContainer(new PreviewContainerRecovery().Begin());
        try
        {
            var hr = CreateAppContainerProfile(context.Name, "StarvingDisk Preview", "Temporary image decoder, no capabilities", IntPtr.Zero, 0, out var sid);
            Marshal.ThrowExceptionForHR(hr);
            context.SidPointer = sid;
            context.Sid = new SecurityIdentifier(sid).Value;
            Marshal.ThrowExceptionForHR(GetAppContainerFolderPath(context.Sid, out var profile));
            try { context.ProfilePath = Marshal.PtrToStringUni(profile) ?? throw new IOException("No se obtuvo la carpeta del contenedor."); }
            finally { Marshal.FreeCoTaskMem(profile); }
            context._code = await PreviewCodeCache.Shared.AcquireAsync(executable, context.Sid, token).ConfigureAwait(false);
            context.Executable = context._code.Executable;
            token.ThrowIfCancellationRequested();
            return context;
        }
        catch { context.Dispose(); throw; }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            try { _code?.Dispose(); }
            finally { _lease.Dispose(); }
        }
        finally
        {
            if (SidPointer != IntPtr.Zero) { FreeSid(SidPointer); SidPointer = IntPtr.Zero; }
        }
    }
    internal static void DeleteOwnedProfile(string name)
    {
        var id = name.StartsWith(PreviewContainerRecovery.ProfilePrefix, StringComparison.Ordinal) ? name[PreviewContainerRecovery.ProfilePrefix.Length..] : "";
        if (!Guid.TryParseExact(id, "N", out _)) throw new IOException("Perfil de recuperación no válido.");
        Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(name, out var sid));
        string? profilePath = null;
        try
        {
            var sidText = new SecurityIdentifier(sid).Value;
            var hr = GetAppContainerFolderPath(sidText, out var path);
            if (hr != unchecked((int)0x80070002) && hr != unchecked((int)0x80070003) && hr != unchecked((int)0x80070490))
                Marshal.ThrowExceptionForHR(hr); // Intent may precede creation; a missing profile is an expected state.
            if (hr >= 0)
            {
                try { profilePath = Marshal.PtrToStringUni(path); }
                finally { Marshal.FreeCoTaskMem(path); }
            }
            Marshal.ThrowExceptionForHR(DeleteAppContainerProfile(name));
            if (profilePath is not null)
            {
                try { _ = File.GetAttributes(profilePath); throw new IOException("El perfil conserva almacenamiento; se preserva su registro para reintentar."); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
        finally { FreeSid(sid); }
    }
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateAppContainerProfile(string name, string displayName, string description, IntPtr capabilities, uint count, out IntPtr sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int GetAppContainerFolderPath(string sid, out IntPtr path);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeleteAppContainerProfile(string name);
    [DllImport("advapi32.dll")]
    private static extern IntPtr FreeSid(IntPtr sid);
}
