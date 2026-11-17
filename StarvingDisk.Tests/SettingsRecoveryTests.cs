using System.IO;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    private byte[] RecoveryFixture()
    {
        _store.Update(settings =>
        {
            settings.ProtectRecentDays = 17; settings.WhitelistPatterns = ["*private*"];
            settings.Rules = []; settings.Theme = AppTheme.Dark; settings.BackgroundProbeIntervalHours = 12;
            settings.StartWithWindows = true; settings.ExplorerContextMenuEnabled = true;
        });
        var backup = File.ReadAllBytes(_store.FilePath);
        File.WriteAllBytes(_store.FilePath + ".bak", backup);
        File.WriteAllText(_store.FilePath, "{ajustes incompletos de prueba");
        return backup;
    }

    [Fact]
    public void ReviewingBackupDoesNotRepairOrRewriteEitherSettingsFile()
    {
        var backup = RecoveryFixture(); var primary = File.ReadAllBytes(_store.FilePath);
        var stamp = File.GetLastWriteTimeUtc(_store.FilePath);
        var review = _store.ReviewBackup();
        Assert.Equal(_store.FilePath, review.SettingsPath); Assert.Equal(Encoding.UTF8.GetString(backup), review.BackupJson);
        Assert.Contains("17 días", review.Summary); Assert.Contains("Inicio con Windows: activado", review.Summary);
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(review.BackupPath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(_store.FilePath)); Assert.False(_store.RecoveryRequiresRestart);
        Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestorePreservesExactBytesUnknownFieldsAndTheOriginalAndRequiresANewSession(bool bom)
    {
        var backup = RecoveryFixture();
        var node = System.Text.Json.Nodes.JsonNode.Parse(backup)!.AsObject(); node["futureOption"] = "conservar";
        backup = Encoding.UTF8.GetBytes(node.ToJsonString());
        if (bom) backup = [0xEF, 0xBB, 0xBF, .. backup];
        File.WriteAllBytes(_store.FilePath + ".bak", backup);
        var primary = File.ReadAllBytes(_store.FilePath);
        var result = _store.RestoreReviewedBackup(_store.ReviewBackup());
        Assert.NotNull(result.PreservedPrimaryPath); Assert.Equal(primary, File.ReadAllBytes(result.PreservedPrimaryPath));
        Assert.Equal(backup, File.ReadAllBytes(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
        Assert.True(_store.RecoveryRequiresRestart); Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
        Assert.Throws<InvalidDataException>(() => _store.Update(settings => settings.Theme = AppTheme.Light));
        Assert.Throws<InvalidDataException>(() => _store.Save(SettingsStore.CreateDefaults()));
        var reopened = new SettingsStore(_store.FilePath).LoadForAction();
        Assert.Equal(17, reopened.ProtectRecentDays); Assert.Empty(reopened.Rules); Assert.Equal(["*private*"], reopened.WhitelistPatterns);
        Assert.Equal(AppTheme.Dark, reopened.Theme); Assert.Empty(Directory.GetFiles(_root, "*.recovery-*.tmp"));
    }

    [Fact]
    public void MissingPrimaryIsRestoredWithoutCreatingAnUnnecessaryArchive()
    {
        var backup = RecoveryFixture(); File.Delete(_store.FilePath); // Only this fixture.
        var result = _store.RestoreReviewedBackup(_store.ReviewBackup());
        Assert.Null(result.PreservedPrimaryPath); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath));
        Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
        Assert.Empty(Directory.GetFiles(_root, "*.unreadable-*.json"));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"protectRecentDays\":3,\"rules\":[],\"whitelistPatterns\":null}")]
    [InlineData("{\"protectRecentDays\":366,\"rules\":[],\"whitelistPatterns\":[]}")]
    [InlineData("{\"protectRecentDays\":3,\"rules\":[null],\"whitelistPatterns\":[]}")]
    [InlineData("{\"protectRecentDays\":3,\"rules\":[{\"action\":999}],\"whitelistPatterns\":[]}")]
    [InlineData("{\"protectRecentDays\":3,\"rules\":[],\"whitelistPatterns\":[],\"theme\":999}")]
    [InlineData("{\"protectRecentDays\":3,\"rules\":[],\"whitelistPatterns\":[],\"backgroundProbeIntervalHours\":0}")]
    public void InvalidOrIncompleteBackupsCannotBecomeARecoveryReview(string invalid)
    {
        RecoveryFixture(); var primary = File.ReadAllBytes(_store.FilePath);
        File.WriteAllText(_store.FilePath + ".bak", invalid);
        Assert.True(Record.Exception(() => _store.ReviewBackup()) is JsonException or InvalidDataException);
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.Equal(invalid, File.ReadAllText(_store.FilePath + ".bak"));
        Assert.False(_store.RecoveryRequiresRestart);
    }

    [Theory]
    [InlineData("primary-edited")]
    [InlineData("primary-repaired")]
    [InlineData("primary-removed")]
    [InlineData("backup-edited")]
    [InlineData("backup-removed")]
    public void ReviewCannotRestoreAChangedOrDisappearedVersion(string change)
    {
        var backup = RecoveryFixture(); var review = _store.ReviewBackup();
        if (change == "primary-edited") File.WriteAllText(_store.FilePath, "{otro archivo incompleto");
        if (change == "primary-repaired") File.WriteAllBytes(_store.FilePath, backup);
        if (change == "primary-removed") File.Delete(_store.FilePath);
        if (change == "backup-edited") File.AppendAllText(_store.FilePath + ".bak", " ");
        if (change == "backup-removed") File.Delete(_store.FilePath + ".bak");
        var primaryAfterEdit = File.Exists(_store.FilePath) ? File.ReadAllBytes(_store.FilePath) : null;
        var backupAfterEdit = File.Exists(_store.FilePath + ".bak") ? File.ReadAllBytes(_store.FilePath + ".bak") : null;
        Assert.NotNull(Record.Exception(() => _store.RestoreReviewedBackup(review)));
        Assert.Equal(primaryAfterEdit, File.Exists(_store.FilePath) ? File.ReadAllBytes(_store.FilePath) : null);
        Assert.Equal(backupAfterEdit, File.Exists(_store.FilePath + ".bak") ? File.ReadAllBytes(_store.FilePath + ".bak") : null);
        Assert.False(_store.RecoveryRequiresRestart); Assert.Empty(Directory.GetFiles(_root, "*.unreadable-*.json"));
    }

    [Fact]
    public void ReviewIsBoundToItsStoreAndUsesTheOrdinaryWriterLock()
    {
        RecoveryFixture(); var review = _store.ReviewBackup();
        Assert.Throws<InvalidDataException>(() => new SettingsStore(Path.Combine(_root, "other.json")).RestoreReviewedBackup(review));
        using (var held = new FileStream(_store.FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => _store.ReviewBackup());
            Assert.Throws<IOException>(() => _store.RestoreReviewedBackup(review));
        }
        Assert.False(_store.RecoveryRequiresRestart); Assert.NotNull(_store.ReviewBackup());
    }

    [Fact]
    public void ReplacementFailurePreservesPrimaryAndBackupAndBlocksThisSessionConservatively()
    {
        var backup = RecoveryFixture(); var primary = File.ReadAllBytes(_store.FilePath); var review = _store.ReviewBackup();
        using (var held = new FileStream(_store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<IOException>(() => _store.RestoreReviewedBackup(review));
        Assert.True(_store.RecoveryRequiresRestart); Assert.Equal(primary, File.ReadAllBytes(_store.FilePath));
        Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
        Assert.Empty(Directory.GetFiles(_root, "*.recovery-*.tmp"));
        Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedRecoveryInputsRemainUntouched(bool backupOversized)
    {
        RecoveryFixture(); var path = _store.FilePath + (backupOversized ? ".bak" : "");
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Write)) file.SetLength(SettingsStore.MaxBytes + 1);
        Assert.Throws<InvalidDataException>(() => _store.ReviewBackup());
        Assert.Equal(SettingsStore.MaxBytes + 1, new FileInfo(path).Length); Assert.False(_store.RecoveryRequiresRestart);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HealthyPrimaryIncludingBomCannotBeRolledBackByRecovery(bool bom)
    {
        var backup = RecoveryFixture();
        File.WriteAllBytes(_store.FilePath, bom ? [0xEF, 0xBB, 0xBF, .. backup] : backup);
        Assert.Throws<InvalidDataException>(() => _store.ReviewBackup());
        Assert.Equal(17, _store.LoadForAction().ProtectRecentDays); Assert.False(_store.RecoveryRequiresRestart);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecoveryRejectsPhysicallyLinkedPrimaryOrBackup(bool linkBackup)
    {
        RecoveryFixture(); var source = _store.FilePath + (linkBackup ? ".bak" : "");
        Assert.True(CreateSettingsTestHardLink(Path.Combine(_root, "alias.json"), source, IntPtr.Zero));
        Assert.Throws<InvalidDataException>(() => _store.ReviewBackup());
        Assert.False(_store.RecoveryRequiresRestart);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateSettingsTestHardLink(string link, string target, IntPtr security);

    [Fact]
    public void SettingsRecoveryUiRequiresReviewAcknowledgmentAndIdleWorkspaceAndCanDiscard()
    {
        var backup = RecoveryFixture(); var primary = File.ReadAllBytes(_store.FilePath);
        var view = new SettingsViewModel(_store);
        Assert.False(view.RestoreSettingsBackupCommand.CanExecute(null));
        view.RestoreSettingsBackupCommand.Execute(null); Assert.False(view.RestartRequired);
        view.SetRecoveryWorkspaceBusy(true); view.ReviewSettingsBackupCommand.Execute(null); Assert.False(view.HasBackupReview);
        view.SetRecoveryWorkspaceBusy(false); view.ReviewSettingsBackupCommand.Execute(null); Assert.True(view.HasBackupReview);
        Assert.False(view.RestoreSettingsBackupCommand.CanExecute(null));
        view.BackupReviewAcknowledged = true; Assert.True(view.RestoreSettingsBackupCommand.CanExecute(null));
        view.SetRecoveryWorkspaceBusy(true); view.RestoreSettingsBackupCommand.Execute(null); Assert.False(view.RestartRequired);
        view.SetRecoveryWorkspaceBusy(false); view.DiscardSettingsBackupReviewCommand.Execute(null);
        Assert.False(view.HasBackupReview); Assert.False(view.BackupReviewAcknowledged);
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
    }

    [Fact]
    public void RecoveryUiDoesNotApplyRecoveredOptionsOrProbeOrCloseUntilExplicitlyRequested()
    {
        var backup = RecoveryFixture(); var closes = 0; var probes = 0; var listener = new object();
        var view = new SettingsViewModel(_store, () => closes++); var theme = view.Theme;
        var startup = view.StartWithWindows; var explorer = view.ExplorerContextMenuEnabled;
        WeakReferenceMessenger.Default.Register<ProbeRequestedMessage>(listener, (_, _) => probes++);
        try
        {
            view.ReviewSettingsBackupCommand.Execute(null); view.BackupReviewAcknowledged = true;
            view.RestoreSettingsBackupCommand.Execute(null);
            Assert.True(view.RestartRequired); Assert.False(view.CanEditSettings); Assert.False(view.HasBackupReview);
            Assert.False(view.ShowPersistenceNotice);
            Assert.Equal(theme, view.Theme); Assert.Equal(startup, view.StartWithWindows); Assert.Equal(explorer, view.ExplorerContextMenuEnabled);
            view.SaveProtectionsCommand.Execute(null); view.BackgroundProbeEnabled = !view.BackgroundProbeEnabled;
            Assert.Equal(0, probes); Assert.Equal(0, closes); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath));
            Assert.True(view.CloseForSettingsRestartCommand.CanExecute(null)); view.CloseForSettingsRestartCommand.Execute(null);
            Assert.Equal(1, closes);
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
    }

    [Fact]
    public void SettingsRecoveryBlocksMoveTrashUndoAndJournalRestoreUntilReopened()
    {
        var context = BatchContext(); var file = BatchFile("restart-protection.pdf");
        var entry = context.Actions.ApplySuggestion(file.Model);
        var plan = context.Actions.ReviewRecovery(entry.JournalId!.Value);
        var journalPath = Path.Combine(_root, "operation-journal", entry.JournalId.Value.ToString("N") + ".json");
        var journal = File.ReadAllBytes(journalPath);
        RecoveryFixture(); _store.RestoreReviewedBackup(_store.ReviewBackup());
        Assert.False(context.Actions.CanStartFileChanges); Assert.False(context.Actions.CanUndo);
        Assert.Throws<InvalidOperationException>(() => context.Actions.MoveFile(entry.ResultPath, _root));
        Assert.Throws<InvalidOperationException>(() => context.Actions.TrashFile(entry.ResultPath));
        Assert.Throws<InvalidOperationException>(() => context.Actions.UndoLast());
        Assert.Throws<InvalidOperationException>(() => context.Actions.RestoreReviewed(plan));
        Assert.Equal(journal, File.ReadAllBytes(journalPath)); Assert.True(File.Exists(entry.ResultPath)); Assert.False(File.Exists(file.FullPath));
        Assert.True(new FileActionService(new SettingsStore(_store.FilePath)).CanStartFileChanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecoveryRejectsDirectoriesInPlaceOfPrimaryOrBackup(bool backupDirectory)
    {
        RecoveryFixture(); var path = _store.FilePath + (backupDirectory ? ".bak" : "");
        File.Delete(path); Directory.CreateDirectory(path);
        Assert.Throws<InvalidDataException>(() => _store.ReviewBackup());
        Assert.True(Directory.Exists(path)); Assert.False(_store.RecoveryRequiresRestart);
    }

    [Fact]
    public void RecoveryWithoutABackupDoesNotCreateOrRepairSettings()
    {
        RecoveryFixture(); File.Delete(_store.FilePath + ".bak"); var primary = File.ReadAllBytes(_store.FilePath);
        Assert.Throws<FileNotFoundException>(() => _store.ReviewBackup());
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.False(_store.RecoveryRequiresRestart);
    }

    [Fact]
    public void APrimaryCreatedAfterAMissingPrimaryReviewIsNeverOverwritten()
    {
        var backup = RecoveryFixture(); File.Delete(_store.FilePath); var review = _store.ReviewBackup();
        File.WriteAllBytes(_store.FilePath, backup);
        Assert.Throws<InvalidDataException>(() => _store.RestoreReviewedBackup(review));
        Assert.Equal(backup, File.ReadAllBytes(_store.FilePath)); Assert.False(_store.RecoveryRequiresRestart);
    }

    [Fact]
    public void StaleRecoveryUiReportsNoSuccessAndRequiresANewReview()
    {
        RecoveryFixture(); var view = new SettingsViewModel(_store);
        view.ReviewSettingsBackupCommand.Execute(null); view.BackupReviewAcknowledged = true;
        File.AppendAllText(_store.FilePath + ".bak", " ");
        view.RestoreSettingsBackupCommand.Execute(null);
        Assert.False(view.RestartRequired); Assert.False(view.HasBackupReview); Assert.False(view.BackupReviewAcknowledged);
        Assert.Contains("No se restauró", view.RecoveryMessage); Assert.True(view.ReviewSettingsBackupCommand.CanExecute(null));
    }
}
