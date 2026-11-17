using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class PreviewCodeCacheTests
{
    private static string Executable => Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe");
    private const string SidA = "S-1-15-2-111-222-333-444-555-666-777";
    private const string SidB = "S-1-15-2-111-222-333-444-555-666-778";
    private static bool HasGrant(string directory, string sid) => new DirectoryInfo(directory).GetAccessControl()
        .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
        .Any(rule => rule.IdentityReference.Value == sid && rule.AccessControlType == AccessControlType.Allow);
    private static bool FileHasGrant(string directory, string sid) => new FileInfo(Path.Combine(directory, "StarvingDisk.dll")).GetAccessControl()
        .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
        .Any(rule => rule.IdentityReference.Value == sid && rule.AccessControlType == AccessControlType.Allow);

    [Fact]
    public async Task SecondRequestCopiesZeroBytesAndRetiresItsOwnGrant()
    {
        using var cache = new PreviewCodeCache();
        string code;
        using (var first = await cache.AcquireAsync(Executable, SidA, default))
        {
            code = Path.GetDirectoryName(first.Executable)!;
            Assert.True(first.CopiedBytes > 0);
            using (var second = await cache.AcquireAsync(Executable, SidB, default))
            {
                Assert.Equal(first.Executable, second.Executable);
                Assert.Equal(0, second.CopiedBytes);
                Assert.Equal(first.SnapshotBytes, second.SnapshotBytes);
                Assert.True(HasGrant(code, SidA));
                Assert.True(HasGrant(code, SidB));
                Assert.True(FileHasGrant(code, SidB));
            }
            Assert.True(HasGrant(code, SidA));
            Assert.False(HasGrant(code, SidB));
            Assert.False(FileHasGrant(code, SidB));
        }
        Assert.False(HasGrant(code, SidA));
        Assert.False(FileHasGrant(code, SidA));
        Assert.True(Directory.Exists(code));
        cache.Dispose();
        Assert.False(Directory.Exists(code));
    }
    [Fact]
    public async Task SourceAndSnapshotCannotBeOverwrittenOrDeletedUntilRetirement()
    {
        using var cache = new PreviewCodeCache();
        using (var access = await cache.AcquireAsync(Executable, SidA, default))
        {
            foreach (var path in new[] { Executable, access.Executable, Path.ChangeExtension(access.Executable, ".dll") })
            {
                Assert.Throws<IOException>(() => { using var write = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); });
                Assert.Throws<IOException>(() => File.Delete(path));
            }
        }
    }
    [Fact]
    public async Task CancellationDoesNotGrantAccessOrInvalidateAnExistingSnapshot()
    {
        using var cache = new PreviewCodeCache();
        using var first = await cache.AcquireAsync(Executable, SidA, default);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.AcquireAsync(Executable, SidB, canceled.Token));
        Assert.False(HasGrant(Path.GetDirectoryName(first.Executable)!, SidB));
        using var next = await cache.AcquireAsync(Executable, SidB, default);
        Assert.Equal(0, next.CopiedBytes);
    }
    [Fact]
    public async Task DuplicateGrantLivesUntilLastAccessAndActiveSnapshotIsNotRetired()
    {
        using var cache = new PreviewCodeCache();
        var first = await cache.AcquireAsync(Executable, SidA, default);
        var second = await cache.AcquireAsync(Executable, SidA, default);
        var code = Path.GetDirectoryName(first.Executable)!;
        try
        {
            cache.Dispose();
            first.Dispose();
            Assert.True(Directory.Exists(code));
            Assert.True(HasGrant(code, SidA));
        }
        finally { first.Dispose(); second.Dispose(); }
        Assert.False(HasGrant(code, SidA));
        cache.Dispose();
        Assert.False(Directory.Exists(code));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => cache.AcquireAsync(Executable, SidA, default));
    }
}
