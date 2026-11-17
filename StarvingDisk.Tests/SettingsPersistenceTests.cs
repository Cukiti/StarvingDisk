using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void EmptyRulesRemainEmptyAndReadingNeverRewritesTheFile()
    {
        var bytes = File.ReadAllBytes(_store.FilePath);
        var stamp = File.GetLastWriteTimeUtc(_store.FilePath);
        Assert.Empty(_store.Load().Rules); Assert.Empty(_store.LoadForAction().Rules);
        Assert.Equal(bytes, File.ReadAllBytes(_store.FilePath)); Assert.Equal(stamp, File.GetLastWriteTimeUtc(_store.FilePath));
        Assert.False(File.Exists(_store.FilePath + ".bak"));
        var firstRun = new SettingsStore(Path.Combine(_root, "first-run", "settings.json"));
        Assert.NotEmpty(firstRun.Load().Rules); Assert.Null(firstRun.ReadError); Assert.False(File.Exists(firstRun.FilePath));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("{\"rules\":null}")]
    [InlineData("{\"whitelistPatterns\":null}")]
    [InlineData("{\"rules\":[null]}")]
    [InlineData("{\"whitelistPatterns\":[null]}")]
    [InlineData("{\"protectRecentDays\":-1}")]
    public void DamagedSettingsRemainIntactAndCannotBeReplacedOrUsedForActions(string damaged)
    {
        _store.Update(settings => settings.ProtectRecentDays = 21);
        var backup = File.ReadAllBytes(_store.FilePath + ".bak");
        File.WriteAllText(_store.FilePath, damaged);
        Assert.NotNull(_store.Load()); Assert.NotNull(_store.ReadError);
        Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
        Assert.True(Record.Exception(() => _store.Save(SettingsStore.CreateDefaults())) is JsonException or InvalidDataException);
        Assert.True(Record.Exception(() => _store.Update(settings => settings.Theme = AppTheme.Dark)) is JsonException or InvalidDataException);
        Assert.Equal(damaged, File.ReadAllText(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
    }

    [Fact]
    public void MissingPrimaryWithBackupDoesNotSilentlyResetProtections()
    {
        _store.Update(settings => settings.WhitelistPatterns = ["*private*"]);
        File.Delete(_store.FilePath); // Only this fixture's primary; recovery must remain explicit.
        var backup = File.ReadAllBytes(_store.FilePath + ".bak");
        _store.Load(); Assert.NotNull(_store.ReadError);
        Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
        Assert.Throws<InvalidDataException>(() => _store.Save(SettingsStore.CreateDefaults()));
        Assert.False(File.Exists(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
    }

    [Fact]
    public void ReplacementFailurePreservesBothVersionsAndCleansOnlyItsTemporaryFile()
    {
        _store.Update(settings => settings.ProtectRecentDays = 21);
        var primary = File.ReadAllBytes(_store.FilePath); var backup = File.ReadAllBytes(_store.FilePath + ".bak");
        using (var held = new FileStream(_store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<IOException>(() => _store.Update(settings => settings.Theme = AppTheme.Dark));
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.Equal(backup, File.ReadAllBytes(_store.FilePath + ".bak"));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
        _store.Update(settings => settings.Theme = AppTheme.Dark);
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath + ".bak"));
        Assert.Equal(AppTheme.Dark, _store.LoadForAction().Theme);
    }

    [Fact]
    public void OversizedInputAndOutputAreBoundedWithoutReplacingPreviousVersions()
    {
        var primary = File.ReadAllBytes(_store.FilePath);
        Assert.Throws<InvalidDataException>(() => _store.Update(settings => settings.WhitelistPatterns = [new string('a', (int)SettingsStore.MaxBytes)]));
        Assert.Equal(primary, File.ReadAllBytes(_store.FilePath)); Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
        using (var oversized = new FileStream(_store.FilePath, FileMode.Open, FileAccess.Write)) oversized.SetLength(SettingsStore.MaxBytes + 1);
        _store.Load(); Assert.NotNull(_store.ReadError);
        Assert.Throws<InvalidOperationException>(() => _store.LoadForAction());
        Assert.Throws<InvalidDataException>(() => _store.Update(settings => settings.Theme = AppTheme.Light));
        Assert.Equal(SettingsStore.MaxBytes + 1, new FileInfo(_store.FilePath).Length);
    }

    [Fact]
    public void IndependentEditorsPreserveEachOthersFieldsIncludingRulesAndReminders()
    {
        var settings = new SettingsViewModel(_store);
        var rules = new RulesViewModel(_store, _store.Load());
        var stale = _store.Load();
        new SettingsStore(_store.FilePath).Update(current => { current.ProtectRecentDays = 29; current.WhitelistPatterns = ["*special*"]; });
        settings.Theme = AppTheme.Dark;
        rules.Rules.Add(new CustomRule { Name = "My rule", Pattern = "*.txt" }); rules.SaveCommand.Execute(null);
        new ReminderService(_store).MarkReminded(stale);
        settings.AnimationsEnabled = false;
        var current = _store.LoadForAction();
        Assert.Equal(29, current.ProtectRecentDays); Assert.Equal(["*special*"], current.WhitelistPatterns);
        Assert.Equal("My rule", Assert.Single(current.Rules).Name); Assert.Equal(AppTheme.Dark, current.Theme);
        Assert.False(current.AnimationsEnabled); Assert.NotNull(current.LastReminderUtc);
    }

    [Fact]
    public void LockContentionRejectsSecondEditorWithoutLostUpdatesAndAllowsRetry()
    {
        var second = new SettingsStore(_store.FilePath);
        _store.Update(settings =>
        {
            Assert.Throws<IOException>(() => second.Update(other => other.ProtectRecentDays = 99));
            settings.Theme = AppTheme.Dark;
        });
        second.Update(settings => settings.ProtectRecentDays = 31);
        Assert.Equal(31, _store.LoadForAction().ProtectRecentDays); Assert.Equal(AppTheme.Dark, _store.LoadForAction().Theme);
    }

    [Fact]
    public void SettingsUiReportsFailedSaveWithoutSuccessOrProbeAndCanRetryAfterRepair()
    {
        var settings = new SettingsViewModel(_store); var listener = new object();
        var statuses = new List<string>(); var probes = 0;
        WeakReferenceMessenger.Default.Register<StatusMessage>(listener, (_, message) => statuses.Add(message.Text));
        WeakReferenceMessenger.Default.Register<ProbeRequestedMessage>(listener, (_, _) => probes++);
        try
        {
            var original = File.ReadAllBytes(_store.FilePath); File.WriteAllText(_store.FilePath, "{broken");
            settings.SaveProtectionsCommand.Execute(null);
            Assert.True(settings.HasPersistenceIssue); Assert.Equal(0, probes);
            Assert.DoesNotContain(statuses, status => status.Contains("Ajustes guardados"));
            Assert.Equal("{broken", File.ReadAllText(_store.FilePath));
            File.WriteAllBytes(_store.FilePath, original);
            settings.SaveProtectionsCommand.Execute(null);
            Assert.False(settings.HasPersistenceIssue); Assert.Contains(statuses, status => status.Contains("Ajustes guardados"));
        }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
    }
}
