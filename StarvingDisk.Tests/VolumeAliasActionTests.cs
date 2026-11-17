using System.Diagnostics;
using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void TargetAliasChangedWhileRecordingMoveCannotRedirectTheFile()
    {
        var source = CreateFile("entrada/archivo.txt", "contenido revisado");
        var originalTarget = Directory.CreateDirectory(Path.Combine(_root, "destino-original")).FullName;
        var newTarget = Directory.CreateDirectory(Path.Combine(_root, "otro-destino")).FullName;
        using var alias = new TestSubstitution(originalTarget);
        var writer = new JournalWriter { AfterWrite = record =>
        {
            if (record.State == OperationJournalState.Prepared) alias.Retarget(newTarget);
        } };
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        Assert.Throws<IOException>(() => actions.MoveFile(source.FullPath, Path.Combine(alias.Root, "Carpeta")));
        Assert.Equal("contenido revisado", File.ReadAllText(source.FullPath));
        Assert.Empty(Directory.GetFileSystemEntries(originalTarget));
        Assert.Empty(Directory.GetFileSystemEntries(newTarget));
        Assert.Equal(OperationJournalState.Failed, Assert.Single(actions.Journal.List().Records).State);
    }

    [Fact]
    public void UndoUsesTheVerifiedPhysicalDestinationAfterItsAliasIsRemapped()
    {
        var source = CreateFile("entrada/archivo.txt", "contenido revisado");
        var originalTarget = Directory.CreateDirectory(Path.Combine(_root, "destino-original")).FullName;
        var newTarget = Directory.CreateDirectory(Path.Combine(_root, "otro-destino")).FullName;
        using var alias = new TestSubstitution(originalTarget);
        var actions = JournalActions();
        var move = actions.MoveFile(source.FullPath, alias.Root);
        alias.Retarget(newTarget);
        Assert.Equal(Path.Combine(originalTarget, source.Name), move.ResultPath);
        Assert.NotNull(actions.UndoLast());
        Assert.Equal("contenido revisado", File.ReadAllText(source.FullPath));
        Assert.Empty(Directory.GetFileSystemEntries(originalTarget));
        Assert.Empty(Directory.GetFileSystemEntries(newTarget));
    }

    [Fact]
    public void SourceAliasChangedWhileRecordingRecycleKeepsBothFilesInPlace()
    {
        var original = CreateFile("origen-revisado/archivo.txt", "revisado");
        var substitute = CreateFile("otro-origen/archivo.txt", "sustituto");
        using var alias = new TestSubstitution(Path.GetDirectoryName(original.FullPath)!);
        var writer = new JournalWriter { AfterWrite = record =>
        {
            if (record.State == OperationJournalState.Prepared) alias.Retarget(Path.GetDirectoryName(substitute.FullPath)!);
        } };
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        Assert.Throws<IOException>(() => actions.TrashFile(Path.Combine(alias.Root, original.Name)));
        Assert.Equal("revisado", File.ReadAllText(original.FullPath));
        Assert.Equal("sustituto", File.ReadAllText(substitute.FullPath));
        Assert.DoesNotContain(actions.Journal.List().Records, record => record.Result is not null);
    }

    [Fact]
    public void DirectRecycleBindsTheOriginalIdentityBeforeWritingTheIntent()
    {
        var source = CreateFile("original.txt", "antes");
        var held = Path.Combine(_root, "conservado.txt");
        var writer = new JournalWriter { AfterWrite = record =>
        {
            if (record.State == OperationJournalState.Prepared) ReplaceReviewedFile(source.FullPath, held);
        } };
        var actions = JournalActions(new OperationJournal(JournalDirectory, writer));
        try
        {
            Assert.ThrowsAny<IOException>(() => actions.TrashFile(source.FullPath));
            Assert.Equal("nuevo", File.ReadAllText(source.FullPath));
            Assert.Equal("antes", File.ReadAllText(held));
            Assert.Equal(0, actions.UndoCount);
            Assert.Equal(OperationJournalState.Failed, Assert.Single(actions.Journal.List().Records).State);
        }
        finally
        {
            if (actions.LastUndoEntry is { } receipt)
                WindowsRecycleBinService.Restore(source.FullPath, receipt.ResultPath, receipt.ResultSizeBytes,
                    receipt.ResultModifiedUtc, receipt.ResultIdentity);
        }
    }

    private sealed class TestSubstitution : IDisposable
    {
        private string? _target;
        public string Root { get; }

        public TestSubstitution(string target)
        {
            var inUse = DriveInfo.GetDrives().Select(drive => drive.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Root = "ZYXWVUTSRQP".Select(letter => letter + @":\").First(root => !inUse.Contains(root));
            Retarget(target);
        }

        public void Retarget(string target)
        {
            Dispose();
            Run(target);
            _target = target;
        }

        public void Dispose()
        {
            if (_target is null) return;
            var actual = Path.TrimEndingDirectorySeparator(LocalVolumeAliases.Resolve(Root));
            if (!string.Equals(actual, _target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La asignación temporal cambió fuera de la prueba.");
            Run("/D");
            _target = null;
        }

        private void Run(string argument)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "subst.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add(Root[..2]);
            info.ArgumentList.Add(argument);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("No se pudo ejecutar subst.");
            if (!process.WaitForExit(5000) || process.ExitCode != 0) throw new IOException("Falló la asignación temporal de prueba.");
        }
    }
}
