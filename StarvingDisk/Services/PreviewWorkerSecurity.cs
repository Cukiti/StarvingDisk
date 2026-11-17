using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StarvingDisk.Services;

// MIC write protection and privilege removal. AppContainer identity/capabilities supply read/network isolation.
internal static class PreviewWorkerSecurity
{
    internal const uint LowIntegrity = 0x1000;
    internal readonly record struct State(uint Integrity, int PrivilegeCount, uint MandatoryPolicy, bool OnlyTraversePrivileges)
    {
        internal bool IsHardened => Integrity <= LowIntegrity && OnlyTraversePrivileges && (MandatoryPolicy & 1) != 0;
    }

    internal static State ApplyToCurrentProcess()
    {
        using var process = Process.GetCurrentProcess();
        using var token = Open(process.Handle, 0x8 | 0x20 | 0x80); // Query, adjust privileges/default.
        var isContainer = ReadContainer(process.Handle).IsAppContainer;
        if (!LookupPrivilegeValueW(null, "SeChangeNotifyPrivilege", out var traverse)) ThrowLastError();
        if (ReadState(token).Integrity > LowIntegrity)
        {
            if (!ConvertStringSidToSidW("S-1-16-4096", out var sid)) ThrowLastError();
            try
            {
                var label = new SidAndAttributes { Sid = sid, Attributes = 0x20 }; // SE_GROUP_INTEGRITY
                if (!SetTokenInformation(token, 25, ref label, (uint)Marshal.SizeOf<SidAndAttributes>() + GetLengthSid(sid))) ThrowLastError();
            }
            finally { LocalFree(sid); }
        }
        var privileges = Query(token, 3);
        try
        {
            var count = Marshal.ReadInt32(privileges);
            for (var i = 0; i < count; i++)
                Marshal.WriteInt32(privileges, 4 + i * 12 + 8, isContainer && Marshal.ReadInt64(privileges, 4 + i * 12) == traverse ? 2 : 4);
            if (!AdjustTokenPrivileges(token, false, privileges, 0, IntPtr.Zero, IntPtr.Zero)) ThrowLastError();
            if (Marshal.GetLastWin32Error() != 0) ThrowLastError();
        }
        finally { Marshal.FreeHGlobal(privileges); }
        var state = ReadState(token);
        if (!state.IsHardened) throw new InvalidOperationException("No se pudieron restringir los permisos del trabajador.");
        return state;
    }

    internal static State Read(IntPtr process)
    {
        using var token = Open(process, 0x8);
        return ReadState(token);
    }
    internal readonly record struct ContainerState(bool IsAppContainer, int CapabilityCount, string? Sid);
    internal static ContainerState ReadContainer(IntPtr process)
    {
        using var token = Open(process, 0x8);
        var state = Query(token, 29);
        var capabilities = IntPtr.Zero;
        var sidInfo = IntPtr.Zero;
        try
        {
            var isContainer = Marshal.ReadInt32(state) != 0;
            capabilities = Query(token, 30);
            if (isContainer) sidInfo = Query(token, 31);
            var sid = sidInfo == IntPtr.Zero ? null : new System.Security.Principal.SecurityIdentifier(Marshal.ReadIntPtr(sidInfo)).Value;
            return new(isContainer, Marshal.ReadInt32(capabilities), sid);
        }
        finally { Marshal.FreeHGlobal(state); Marshal.FreeHGlobal(capabilities); Marshal.FreeHGlobal(sidInfo); }
    }
    private static State ReadState(SafeAccessTokenHandle token)
    {
        var label = IntPtr.Zero;
        var privileges = IntPtr.Zero;
        var policy = IntPtr.Zero;
        try
        {
            label = Query(token, 25);
            privileges = Query(token, 3);
            policy = Query(token, 27);
            var sid = Marshal.ReadIntPtr(label);
            var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            if (count == 0) throw new InvalidOperationException("Etiqueta de integridad inválida.");
            var integrity = unchecked((uint)Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)count - 1)));
            var privilegeCount = Marshal.ReadInt32(privileges);
            if (!LookupPrivilegeValueW(null, "SeChangeNotifyPrivilege", out var traverse)) ThrowLastError();
            var onlyTraverse = true;
            for (var i = 0; i < privilegeCount; i++) onlyTraverse &= Marshal.ReadInt64(privileges, 4 + i * 12) == traverse;
            return new(integrity, privilegeCount, unchecked((uint)Marshal.ReadInt32(policy)), onlyTraverse);
        }
        finally { Marshal.FreeHGlobal(label); Marshal.FreeHGlobal(privileges); Marshal.FreeHGlobal(policy); }
    }
    private static SafeAccessTokenHandle Open(IntPtr process, uint rights)
    {
        if (!OpenProcessToken(process, rights, out var token))
        {
            var error = Marshal.GetLastWin32Error();
            token.Dispose();
            throw new Win32Exception(error);
        }
        return token;
    }
    private static IntPtr Query(SafeAccessTokenHandle token, int kind)
    {
        GetTokenInformation(token, kind, IntPtr.Zero, 0, out var size);
        if (size is < 4 or > 65536) throw new InvalidOperationException("Tamaño de información de token no válido.");
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (!GetTokenInformation(token, kind, buffer, size, out _)) ThrowLastError();
            if (kind == 3 && (Marshal.ReadInt32(buffer) is < 0 or > 128 || 4L + Marshal.ReadInt32(buffer) * 12L > size))
                throw new InvalidOperationException("Lista de privilegios no válida.");
            return buffer;
        }
        catch { Marshal.FreeHGlobal(buffer); throw; }
    }
    private static void ThrowLastError() => throw new Win32Exception(Marshal.GetLastWin32Error());
    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes { public IntPtr Sid; public uint Attributes; }
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, IntPtr info, uint length, out uint required);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int kind, ref SidAndAttributes info, uint length);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, IntPtr state, uint size, IntPtr previous, IntPtr required);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSidToSidW(string text, out IntPtr sid);
    [DllImport("advapi32.dll")]
    private static extern uint GetLengthSid(IntPtr sid);
    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
