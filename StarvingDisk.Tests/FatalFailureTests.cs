using System.IO;
using System.Text.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void FailureReportContainsOnlyMinimalMetadataAndNoExceptionPayload()
    {
        var directory = Path.Combine(_root, "diagnostics");
        var error = new IOException(@"PRIVATE C:\Users\Someone\password.txt", new Exception("PRIVATE inner payload"));
        error.Data["private"] = "PRIVATE document contents";
        var path = new LocalFailureStore(directory).TryCapture(error, FailureOrigin.Dispatcher);
        Assert.NotNull(path);
        var json = File.ReadAllText(path);
        Assert.DoesNotContain("PRIVATE", json); Assert.DoesNotContain(_root, json);
        Assert.True(new FileInfo(path).Length <= LocalFailureStore.MaxReportBytes);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(new[] { "SchemaVersion", "Id", "OccurredUtc", "Origin", "Kind", "ErrorCode", "ApplicationVersion", "RuntimeVersion" },
            document.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("InputOutput", document.RootElement.GetProperty("Kind").GetString());
        Assert.Equal("Dispatcher", document.RootElement.GetProperty("Origin").GetString());
        Assert.Equal(error.HResult, document.RootElement.GetProperty("ErrorCode").GetInt32());
    }

    [Fact]
    public void FailureReportsAreBoundedAndNeverPurgeUnknownEntries()
    {
        var directory = Path.Combine(_root, "diagnostics"); Directory.CreateDirectory(directory);
        var unknown = Path.Combine(directory, "retain.txt"); File.WriteAllText(unknown, "retain this record");
        var store = new LocalFailureStore(directory);
        for (var i = 0; i < LocalFailureStore.MaxReports - 1; i++) Assert.NotNull(store.TryCapture(new Exception("not logged"), FailureOrigin.Startup));
        var snapshots = Directory.GetFiles(directory, "*.json").ToDictionary(path => path, File.ReadAllBytes);
        Assert.Null(store.TryCapture(new Exception(), FailureOrigin.Startup));
        foreach (var file in snapshots) Assert.Equal(file.Value, File.ReadAllBytes(file.Key));
        Assert.Equal("retain this record", File.ReadAllText(unknown)); Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public void UnavailableDiagnosticDestinationPreservesExistingFile()
    {
        var path = Path.Combine(_root, "diagnostics"); File.WriteAllText(path, "existing file");
        Assert.Null(new LocalFailureStore(path).TryCapture(new Exception(), FailureOrigin.Startup));
        Assert.Null(new LocalFailureStore("relative-diagnostics").TryCapture(new Exception(), FailureOrigin.Startup));
        Assert.Equal("existing file", File.ReadAllText(path));
    }

    [Fact]
    public void FatalHandlerInhibitsWorkBeforeLoggingAndNeverContinuesTheFailedSession()
    {
        var gate = new ApplicationWorkGate(); var order = new List<string>();
        FatalFailureHandler? handler = null;
        handler = new((error, origin) => { Assert.True(gate.IsHalted); order.Add("capture"); return null; },
            message =>
            {
                order.Add("notice"); Assert.Contains("No se puede confirmar", message);
                Assert.DoesNotContain("Ctrl+Z", message); Assert.DoesNotContain("PRIVATE", message);
                handler!.Handle(new Exception("PRIVATE nested"), FailureOrigin.Background);
            }, code => { Assert.Equal(1, code); order.Add("terminate"); }, () => { gate.Halt(); order.Add("halt"); });
        handler.Handle(new Exception("PRIVATE outer"), FailureOrigin.Dispatcher);
        handler.Handle(new Exception(), FailureOrigin.Startup);
        Assert.Equal(new[] { "halt", "capture", "notice", "terminate" }, order);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FatalTerminationStillRunsWhenLoggingOrNoticeFails(bool loggingFails, bool noticeFails)
    {
        var stopped = 0; var notified = false;
        var handler = new FatalFailureHandler((_, _) => loggingFails ? throw new IOException("PRIVATE") : null,
            message => { notified = true; Assert.Contains("No se pudo guardar", message); if (noticeFails) throw new InvalidOperationException(); },
            code => { Assert.Equal(1, code); stopped++; });
        handler.Handle(new Exception("PRIVATE"), FailureOrigin.Startup);
        Assert.True(notified); Assert.Equal(1, stopped);
    }

    [Fact]
    public void HaltBetweenDurableIntentAndMutationPreventsTheFileChange()
    {
        var gate = new ApplicationWorkGate();
        var writer = new JournalWriter { AfterWrite = record => { if (record.State == OperationJournalState.Prepared) gate.Halt(); } };
        var journal = new OperationJournal(JournalDirectory, writer);
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "fatal-projects.json")), journal, gate);
        var file = CreateFile("fatal-source.txt");
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(file.FullPath, Path.Combine(_root, "target")));
        Assert.True(File.Exists(file.FullPath)); Assert.False(Directory.Exists(Path.Combine(_root, "target")));
        Assert.Equal(0, actions.UndoCount);
        Assert.Equal(OperationJournalState.Failed, Assert.Single(journal.List().Records).State);
    }

    [Fact]
    public void HaltedSessionCannotMoveTrashUndoOrRestoreEvenWithAReviewedReceipt()
    {
        var gate = new ApplicationWorkGate();
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "fatal-projects.json")),
            new OperationJournal(JournalDirectory), gate);
        var first = CreateFile("first.txt"); var second = CreateFile("second.txt");
        var entry = actions.MoveFile(first.FullPath, Path.Combine(_root, "moved"));
        var plan = actions.ReviewRecovery(entry.JournalId!.Value); var journal = RecordBytes(plan.Id);
        gate.Halt();
        Assert.False(actions.CanUndo);
        Assert.Throws<InvalidOperationException>(() => actions.MoveFile(second.FullPath, Path.Combine(_root, "target")));
        Assert.Throws<InvalidOperationException>(() => actions.TrashFile(second.FullPath));
        Assert.Throws<InvalidOperationException>(() => actions.UndoLast());
        Assert.Throws<InvalidOperationException>(() => actions.RestoreReviewed(plan));
        Assert.Equal(journal, RecordBytes(plan.Id)); Assert.True(File.Exists(entry.ResultPath));
        Assert.True(File.Exists(second.FullPath)); Assert.False(File.Exists(first.FullPath));
        Assert.Single(actions.Journal.List().Records);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HaltAfterRestoreIntentDoesNotStartTheNativeRestore(bool reviewedRestore)
    {
        var gate = new ApplicationWorkGate();
        var writer = new JournalWriter { AfterWrite = record => { if (record.State == OperationJournalState.RestorePrepared) gate.Halt(); } };
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "fatal-projects.json")),
            new OperationJournal(JournalDirectory, writer), gate);
        var file = CreateFile("restore-source.txt");
        var entry = actions.MoveFile(file.FullPath, Path.Combine(_root, "moved"));
        var plan = actions.ReviewRecovery(entry.JournalId!.Value);
        if (reviewedRestore) Assert.Throws<InvalidOperationException>(() => actions.RestoreReviewed(plan));
        else Assert.Throws<InvalidOperationException>(() => actions.UndoLast());
        Assert.True(File.Exists(entry.ResultPath)); Assert.False(File.Exists(file.FullPath));
        Assert.Equal(OperationJournalState.RestorePrepared, actions.Journal.Read(plan.Id).State);
        Assert.Equal(1, actions.UndoCount);
    }
}
