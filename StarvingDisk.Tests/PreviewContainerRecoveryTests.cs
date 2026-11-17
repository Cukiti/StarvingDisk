using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class PreviewContainerRecoveryTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "StarvingDisk-RecoveryTests");
    private readonly string _fixture;
    private readonly string _root;
    private readonly List<string> _deleted = [];
    public PreviewContainerRecoveryTests()
    {
        _fixture = Path.Combine(_base, Guid.NewGuid().ToString("N"));
        _root = Path.Combine(_fixture, "store");
        Directory.CreateDirectory(_root);
    }
    private PreviewContainerRecovery Store(Action<string>? action = null) => new(_root, action ?? (name => _deleted.Add(name)));
    private (string Directory, PreviewContainerOwner Owner) Abandoned(string? fixedId = null)
    {
        var id = fixedId ?? Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_root, id);
        Directory.CreateDirectory(directory);
        using var identity = WindowsIdentity.GetCurrent();
        var owner = new PreviewContainerOwner(1, PreviewContainerRecovery.Marker, id, PreviewContainerRecovery.ProfilePrefix + id,
            identity.User!.Value, int.MaxValue, DateTime.UtcNow.AddMinutes(-1).Ticks);
        Write(directory, owner);
        File.WriteAllText(Path.Combine(directory, "code.dll"), "código desechable");
        return (directory, owner);
    }
    private static void Write(string directory, PreviewContainerOwner owner) =>
        AtomicJsonFile.Write(Path.Combine(directory, PreviewContainerRecovery.OwnerFile), owner, keepBackup: false, maxBytes: 4096);

    [Fact]
    public void RemovesRecordedDeadOwnerAndIsIdempotent()
    {
        var item = Abandoned();
        var store = Store();
        Assert.Equal(1, store.Recover().Recovered);
        Assert.False(Directory.Exists(item.Directory));
        Assert.Equal(item.Owner.ProfileName, Assert.Single(_deleted));
        Assert.Equal(0, store.Recover().Recovered);
        Assert.Single(_deleted);
    }
    [Fact]
    public void ActiveLeaseIsPreservedEvenWithDeadPidInReceipt()
    {
        var item = Abandoned();
        using var held = new FileStream(Path.Combine(_root, item.Owner.Id + ".lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(1, Store().Recover().Busy);
        Assert.True(File.Exists(Path.Combine(item.Directory, "code.dll")));
        Assert.Empty(_deleted);
    }
    [Fact]
    public void LiveOwnerIsPreservedEvenWithoutAFileLock()
    {
        var item = Abandoned();
        using var self = Process.GetCurrentProcess();
        Write(item.Directory, item.Owner with { ProcessId = Environment.ProcessId, ProcessStartUtcTicks = self.StartTime.ToUniversalTime().Ticks });
        Assert.Equal(1, Store().Recover().Busy);
        Assert.True(Directory.Exists(item.Directory));
        Assert.Empty(_deleted);
    }
    [Fact]
    public void ReusedPidWithDifferentStartTimeDoesNotKeepAnAbandonedReceiptForever()
    {
        var item = Abandoned();
        using var self = Process.GetCurrentProcess();
        Write(item.Directory, item.Owner with { ProcessId = Environment.ProcessId, ProcessStartUtcTicks = self.StartTime.ToUniversalTime().Ticks - 1 });
        Assert.Equal(1, Store().Recover().Recovered);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("oversized")]
    [InlineData("version")]
    [InlineData("user")]
    [InlineData("profile")]
    [InlineData("id")]
    [InlineData("marker")]
    [InlineData("future_ticks")]
    public void AmbiguousOrForeignRecordsNeverAuthorizeDeletion(string kind)
    {
        var item = Abandoned();
        var path = Path.Combine(item.Directory, PreviewContainerRecovery.OwnerFile);
        switch (kind)
        {
            case "missing": File.Delete(path); break;
            case "malformed": File.WriteAllText(path, "{incompleto"); break;
            case "oversized": File.WriteAllText(path, new string('x', 4097)); break;
            case "version": Write(item.Directory, item.Owner with { Version = 9 }); break;
            case "user": Write(item.Directory, item.Owner with { UserSid = "S-1-5-18" }); break;
            case "profile": Write(item.Directory, item.Owner with { ProfileName = "Other.Application" }); break;
            case "id": Write(item.Directory, item.Owner with { Id = Guid.NewGuid().ToString("N") }); break;
            case "marker": Write(item.Directory, item.Owner with { Marker = "Other.Application" }); break;
            case "future_ticks": Write(item.Directory, item.Owner with { ProcessStartUtcTicks = long.MaxValue }); break;
        }
        Assert.Equal(1, Store().Recover().Preserved);
        Assert.True(File.Exists(Path.Combine(item.Directory, "code.dll")));
        Assert.Empty(_deleted);
    }
    [Fact]
    public void ProfileFailurePreservesReceiptAndCodeForRetry()
    {
        var item = Abandoned();
        var fail = true;
        var store = Store(name => { if (fail) throw new IOException("simulado"); _deleted.Add(name); });
        Assert.Equal(1, store.Recover().Failed);
        Assert.True(File.Exists(Path.Combine(item.Directory, PreviewContainerRecovery.OwnerFile)));
        Assert.True(File.Exists(Path.Combine(item.Directory, "code.dll")));
        fail = false;
        Assert.Equal(1, store.Recover().Recovered);
        Assert.False(Directory.Exists(item.Directory));
    }
    [Fact]
    public void BoundedSweepReportsTruncationAndCanContinueLater()
    {
        Abandoned(); Abandoned();
        var store = Store();
        var first = store.Recover(maxCandidates: 1);
        Assert.True(first.Truncated);
        Assert.Equal(1, first.Recovered);
        Assert.Equal(1, store.Recover().Recovered);
    }
    [Fact]
    public void PersistedCursorPassesPreservedPagesAndReachesAbandonedOwner()
    {
        // More than a production page of ambiguous directories must not starve later code.
        for (var i = 0; i < 130; i++) Directory.CreateDirectory(Path.Combine(_root, i.ToString("x32")));
        var item = Abandoned(new string('f', 32));
        var first = Store().Recover();
        Assert.True(first.Truncated);
        Assert.Equal(128, first.Preserved);
        Assert.Empty(_deleted);
        var second = Store().Recover(); // A fresh service reads the persisted checkpoint.
        Assert.False(second.Truncated);
        Assert.Equal(2, second.Preserved);
        Assert.Equal(1, second.Recovered);
        Assert.False(Directory.Exists(item.Directory));
        Assert.Equal(128, Store().Recover().Preserved); // Completed cycle starts again.
    }
    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"Version\":99,\"After\":\"ffffffffffffffffffffffffffffffff\"}")]
    [InlineData("{\"Version\":1,\"After\":\"../outside\"}")]
    [InlineData("oversized")]
    public void InvalidCursorRestartsWithoutAuthorizingAnyExtraDeletion(string contents)
    {
        var item = Abandoned();
        File.WriteAllText(Path.Combine(_root, PreviewContainerRecovery.CursorFile),
            contents == "oversized" ? new string('x', 4097) : contents);
        Assert.Equal(1, Store().Recover().Recovered);
        Assert.Equal(item.Owner.ProfileName, Assert.Single(_deleted));
    }
    [Fact]
    public void DisappearingTailWrapsAndFindsNewEarlierEntries()
    {
        var low = Abandoned(new string('1', 32));
        var high = Abandoned(new string('f', 32));
        Assert.True(Store().Recover(1).Truncated);
        Directory.Delete(high.Directory, recursive: true); // Disposable fixture; simulate another cleanup.
        var earlier = Abandoned(new string('0', 32));
        Assert.Equal(1, Store().Recover(1).Recovered);
        Assert.False(Directory.Exists(earlier.Directory));
        Assert.False(Directory.Exists(low.Directory));
    }
    [Fact]
    public void FailedProfileDoesNotStarveLaterPagesAndIsRetriedNextCycle()
    {
        var first = Abandoned(new string('1', 32));
        var second = Abandoned(new string('2', 32));
        Assert.Equal(1, Store(_ => throw new IOException("simulado")).Recover(1).Failed);
        Assert.Equal(1, Store().Recover(1).Recovered);
        Assert.True(Directory.Exists(first.Directory));
        Assert.False(Directory.Exists(second.Directory));
        Assert.Equal(1, Store().Recover(1).Recovered);
    }
    [Fact]
    public void ConcurrentSweepDoesNotOverwriteCheckpointOrTouchCode()
    {
        var item = Abandoned();
        var cursor = Path.Combine(_root, PreviewContainerRecovery.CursorFile);
        File.WriteAllText(cursor, "checkpoint unchanged");
        using var held = new FileStream(Path.Combine(_root, "recovery.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var report = Store().Recover();
        Assert.Equal(1, report.Busy);
        Assert.Equal("sweep_busy", Assert.Single(report.Items).Status);
        Assert.Equal("checkpoint unchanged", File.ReadAllText(cursor));
        Assert.True(Directory.Exists(item.Directory));
        Assert.Empty(_deleted);
    }
    [Fact]
    public void NestedJunctionPreservesOutsideDataAndDoesNotDeleteProfile()
    {
        var item = Abandoned();
        var outside = Path.Combine(_fixture, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "conservar");
        var link = Path.Combine(item.Directory, "link");
        using var command = Process.Start(new ProcessStartInfo("cmd.exe")
        { Arguments = $"/c mklink /J \"{link}\" \"{outside}\"", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        command.WaitForExit();
        Assert.Equal(0, command.ExitCode);
        try
        {
            Assert.Equal(1, Store().Recover().Failed);
            Assert.Equal("conservar", File.ReadAllText(Path.Combine(outside, "keep.txt")));
            Assert.Empty(_deleted);
        }
        finally { Directory.Delete(link); }
    }
    [Fact]
    public void NewLeaseWritesDurableIntentBeforeProfileWorkAndDeletesNormally()
    {
        var store = Store(name =>
        {
            var id = name[PreviewContainerRecovery.ProfilePrefix.Length..];
            Assert.True(File.Exists(Path.Combine(_root, id, PreviewContainerRecovery.OwnerFile)));
            _deleted.Add(name);
        });
        var lease = store.Begin();
        Assert.True(File.Exists(Path.Combine(lease.DirectoryPath, PreviewContainerRecovery.OwnerFile)));
        Assert.Equal(1, store.Recover().Busy);
        lease.Dispose();
        Assert.False(Directory.Exists(lease.DirectoryPath));
        Assert.Single(_deleted);
    }
    [Fact]
    public void NativeCleanupAlsoHandlesIntentWrittenBeforeAProfileWasCreated()
    {
        var lease = new PreviewContainerRecovery().Begin();
        var directory = lease.DirectoryPath;
        lease.Dispose();
        Assert.False(Directory.Exists(directory));
    }
    public void Dispose()
    {
        var absolute = Path.GetFullPath(_fixture);
        if (Path.GetDirectoryName(absolute) != Path.GetFullPath(_base) || !Guid.TryParseExact(Path.GetFileName(absolute), "N", out _))
            throw new IOException("Carpeta de limpieza de pruebas no válida.");
        Directory.Delete(absolute, recursive: true);
    }
}
