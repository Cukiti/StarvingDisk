using System.Runtime.InteropServices;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public interface IWindowsFolderResolver
{
    string? Resolve(WindowsFolder folder);
}

public sealed class WindowsFolderResolver : IWindowsFolderResolver
{
    public string? Resolve(WindowsFolder folder)
    {
        var id = folder switch
        {
            WindowsFolder.Desktop => new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
            WindowsFolder.Downloads => new Guid("374DE290-123F-4565-9164-39C4925E467B"),
            WindowsFolder.Documents => new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
            WindowsFolder.Pictures => new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"),
            WindowsFolder.Music => new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"),
            WindowsFolder.Videos => new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
            _ => Guid.Empty
        };
        if (id == Guid.Empty) return null;
        var buffer = IntPtr.Zero;
        try
        {
            // DONT_VERIFY reads Windows' configured location without creating or probing the folder.
            return SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out buffer) == 0
                ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally { if (buffer != IntPtr.Zero) Marshal.FreeCoTaskMem(buffer); }
    }
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
