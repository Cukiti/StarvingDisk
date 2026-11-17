using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StarvingDisk.Services;

// Resource/failure containment only. A Job Object does not restrict the user's file/network permissions.
internal sealed class PreviewProcessJob : IDisposable
{
    internal const uint LimitFlags = 0x2000 | 0x100 | 0x2 | 0x8 | 0x400;
    internal const long MemoryBytes = 384L * 1024 * 1024;
    internal static readonly TimeSpan CpuTime = TimeSpan.FromSeconds(2);
    private readonly SafeFileHandle _handle;
    internal SafeFileHandle Handle => _handle;

    internal PreviewProcessJob() : this(limitResources: true) { }

    internal static PreviewProcessJob ForLocalModel() => new(limitResources: false);

    private PreviewProcessJob(bool limitResources)
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        if (_handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var limits = limitResources ? new ExtendedLimits
            {
                Basic = new BasicLimits { Flags = LimitFlags, ProcessTime = CpuTime.Ticks, ActiveProcesses = 1 },
                ProcessMemory = (UIntPtr)MemoryBytes
            } : new ExtendedLimits { Basic = new BasicLimits { Flags = 0x2000 } };
            if (!SetInformationJobObject(_handle, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch { _handle.Dispose(); throw; }
    }
    internal void Assign(IntPtr process)
    {
        if (!AssignProcessToJobObject(_handle, process)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal bool Contains(IntPtr process)
    {
        if (!IsProcessInJob(process, _handle, out var result)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return result;
    }
    internal void AssociateCompletionPort(SafeFileHandle port)
    {
        var association = new CompletionPort { Key = (IntPtr)1, Port = port.DangerousGetHandle() };
        if (!SetInformationJobObject(_handle, 7, ref association, (uint)Marshal.SizeOf<CompletionPort>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal (uint Flags, ulong Memory, long CpuTicks, uint ActiveProcesses) ReadLimits()
    {
        if (!QueryInformationJobObject(_handle, 9, out var info, (uint)Marshal.SizeOf<ExtendedLimits>(), IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return (info.Basic.Flags, info.ProcessMemory.ToUInt64(), info.Basic.ProcessTime, info.Basic.ActiveProcesses);
    }
    public void Dispose() => _handle.Dispose(); // KILL_ON_JOB_CLOSE also covers abrupt parent termination.

    [StructLayout(LayoutKind.Sequential)]
    private struct CompletionPort { public IntPtr Key, Port; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref CompletionPort association, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int kind, out ExtendedLimits limits, uint size, IntPtr returnedSize);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(IntPtr process, SafeFileHandle job, [MarshalAs(UnmanagedType.Bool)] out bool result);
}
