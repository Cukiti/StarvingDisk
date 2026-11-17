using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static StarvingDisk.Services.WindowsProcessStartup;

namespace StarvingDisk.Services;

internal sealed class PreviewContainerProcess : IDisposable
{
    internal sealed class Channel(Stream stream)
    {
        internal Stream BaseStream { get; } = stream;
        internal void Close() => BaseStream.Dispose();
    }
    private readonly AnonymousPipeServerStream _input = new(PipeDirection.Out, HandleInheritability.Inheritable);
    private readonly AnonymousPipeServerStream _output = new(PipeDirection.In, HandleInheritability.Inheritable);
    private readonly AnonymousPipeServerStream _errors = new(PipeDirection.In, HandleInheritability.Inheritable);
    private Process? _process;
    private SafeFileHandle? _nativeProcess;
    internal ProcessStartInfo StartInfo { get; private set; } = null!;
    internal Channel StandardInput => new(_input);
    internal Channel StandardOutput => new(_output);
    internal Channel StandardError => new(_errors);
    internal int Id => _process!.Id;
    internal IntPtr Handle => _nativeProcess!.DangerousGetHandle();
    internal int ExitCode { get { if (!GetExitCodeProcess(_nativeProcess!, out var code)) Fail(); return unchecked((int)code); } }
    internal bool HasExited => WaitForSingleObject(_nativeProcess!, 0) == 0;
    internal long ReadUserCpuTicks()
    {
        if (!GetProcessTimes(_nativeProcess!, out _, out _, out _, out var user)) Fail();
        return user;
    }
    internal IntPtr MainWindowHandle => _process!.MainWindowHandle;
    internal Task WaitForExitAsync(CancellationToken token = default) => _process!.WaitForExitAsync(token);
    internal void Kill(bool entireProcessTree = false) => _process!.Kill(entireProcessTree);

    internal static PreviewContainerProcess Start(PreviewAppContainer sandbox, PreviewProcessJob job, params string[] arguments)
    {
        var child = new PreviewContainerProcess();
        try
        {
            child.StartInfo = PreviewWorkerProcess.CreateStartInfo(sandbox.Executable);
            child.StartInfo.Environment["LOCALAPPDATA"] = sandbox.ProfilePath;
            child.StartInfo.Environment["TEMP"] = Path.Combine(sandbox.ProfilePath, "Temp");
            child.StartInfo.Environment["TMP"] = Path.Combine(sandbox.ProfilePath, "Temp");
            Directory.CreateDirectory(Path.Combine(sandbox.ProfilePath, "Temp"));
            var environment = string.Join('\0', child.StartInfo.Environment.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "=" + p.Value)) + "\0\0";
            var env = Marshal.StringToHGlobalUni(environment);
            var capabilities = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityCapabilities>());
            var handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
            var attributes = IntPtr.Zero;
            var initialized = false;
            try
            {
                Marshal.StructureToPtr(new SecurityCapabilities { Sid = sandbox.SidPointer }, capabilities, false);
                var handleValues = new[] { child._input.ClientSafePipeHandle.DangerousGetHandle(), child._output.ClientSafePipeHandle.DangerousGetHandle(), child._errors.ClientSafePipeHandle.DangerousGetHandle() };
                Marshal.Copy(handleValues, 0, handles, 3);
                UIntPtr size = UIntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
                attributes = Marshal.AllocHGlobal(checked((int)size.ToUInt64()));
                if (!InitializeProcThreadAttributeList(attributes, 2, 0, ref size)) Fail();
                initialized = true;
                if (!UpdateProcThreadAttribute(attributes, 0, (IntPtr)0x20009, capabilities, (UIntPtr)Marshal.SizeOf<SecurityCapabilities>(), IntPtr.Zero, IntPtr.Zero) ||
                    !UpdateProcThreadAttribute(attributes, 0, (IntPtr)0x20002, handles, (UIntPtr)(3 * IntPtr.Size), IntPtr.Zero, IntPtr.Zero)) Fail();
                var startup = new StartupInfoEx
                {
                    Info = new StartupInfo { Size = (uint)Marshal.SizeOf<StartupInfoEx>(), Flags = 0x101, Input = handleValues[0], Output = handleValues[1], Error = handleValues[2] },
                    Attributes = attributes
                };
                var command = new StringBuilder(Quote(sandbox.Executable) + " " + string.Join(' ', arguments.Select(Quote)));
                if (!CreateProcessW(sandbox.Executable, command, IntPtr.Zero, IntPtr.Zero, true, 0x08080404, env, sandbox.DirectoryPath, ref startup, out var info)) Fail();
                child._nativeProcess = new SafeFileHandle(info.Process, true);
                using var thread = new SafeFileHandle(info.Thread, true);
                child._process = Process.GetProcessById((int)info.ProcessId);
                child._input.DisposeLocalCopyOfClientHandle(); child._output.DisposeLocalCopyOfClientHandle(); child._errors.DisposeLocalCopyOfClientHandle();
                job.Assign(child.Handle);
                var identity = PreviewWorkerSecurity.ReadContainer(child.Handle);
                if (!identity.IsAppContainer || identity.CapabilityCount != 0 || identity.Sid != sandbox.Sid)
                    throw new IOException("El proceso no confirmó su identidad aislada.");
                if (ResumeThread(thread) == uint.MaxValue) Fail();
                return child;
            }
            finally
            {
                if (initialized) DeleteProcThreadAttributeList(attributes);
                if (attributes != IntPtr.Zero) Marshal.FreeHGlobal(attributes);
                Marshal.FreeHGlobal(capabilities); Marshal.FreeHGlobal(handles); Marshal.FreeHGlobal(env);
            }
        }
        catch { child.Dispose(); throw; }
    }
    public void Dispose()
    {
        try
        {
            if (_nativeProcess is { IsInvalid: false, IsClosed: false } && !HasExited)
            { TerminateProcess(_nativeProcess, 2); WaitForSingleObject(_nativeProcess, 1500); }
        }
        finally { _process?.Dispose(); _nativeProcess?.Dispose(); _input.Dispose(); _output.Dispose(); _errors.Dispose(); }
    }
    private static void Fail() => throw new Win32Exception(Marshal.GetLastWin32Error());
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityCapabilities { public IntPtr Sid, Capabilities; public uint Count, Reserved; }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeFileHandle thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeFileHandle process, out uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeFileHandle process, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeFileHandle process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeFileHandle handle, uint milliseconds);
}
