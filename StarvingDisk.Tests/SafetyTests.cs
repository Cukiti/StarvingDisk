using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests : IDisposable
{
    // No usar Temp: vive en AppData y debe estar protegido por la política real.
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "StarvingDisk-TestData", Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly ProtectionService _protection = new();

    public SafetyTests()
    {
        Directory.CreateDirectory(_root);
        _store = new SettingsStore(Path.Combine(_root, "settings.json"));
        _store.Save(new AppSettings { ProtectRecentDays = 0, Rules = [] });
    }

    private FileItem CreateFile(string name, string content = "contenido de prueba")
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-180));
        return Snapshot(path);
    }

    private static FileItem Snapshot(string path)
    {
        var info = new FileInfo(path);
        return new FileItem
        {
            FullPath = info.FullName, Name = info.Name, Extension = info.Extension.ToLowerInvariant(),
            SizeBytes = info.Length, CreatedUtc = info.CreationTimeUtc, ModifiedUtc = info.LastWriteTimeUtc
        };
    }

    [Theory]
    [InlineData("backup.bak")]
    [InlineData("tesis.old")]
    [InlineData("auditoria.log")]
    [InlineData("editor.exe")]
    public void AgeAndExtensionAloneDoNotJustifyDeletion(string name)
    {
        var file = CreateFile(name);
        new ClassificationService().Classify([file]);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.False(file.IsSafeSuggestion);
    }

    [Theory]
    [InlineData("setup.exe")]
    [InlineData("paquete.msi")]
    [InlineData("descarga.part")]
    [InlineData("trabajo.tmp")]
    public void HeuristicTrashSuggestionsAreNeverPreselected(string name)
    {
        var file = CreateFile(name);
        new ClassificationService().Classify([file], SettingsStore.CreateDefaultRules());
        Assert.Equal(SuggestedAction.Trash, file.SuggestedAction);
        Assert.False(file.IsSafeSuggestion);
        Assert.False(new FileItemViewModel(file).IsSelected);
        Assert.NotEqual(ReviewPriority.ConfirmedDisposable, file.ReviewPriority);
    }

    [Fact]
    public void LegacySafeDeletionRuleCannotPreselectDeletion()
    {
        var file = CreateFile("setup.exe");
        new ClassificationService().Classify([file], [new CustomRule
        {
            Name = "Regla antigua", Pattern = "*", Action = SuggestedAction.Trash, IsSafe = true
        }]);
        Assert.False(file.IsSafeSuggestion);
    }

    [Fact]
    public void UserRulePrecedesTemporaryExtensionHint()
    {
        var file = CreateFile("respaldo.tmp");
        new ClassificationService().Classify([file], [new CustomRule
        {
            Name = "Conservar respaldo", Pattern = "*", Action = SuggestedAction.Review
        }]);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.Equal("Conservar respaldo", file.MatchedRuleName);
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.Windows)]
    [InlineData(Environment.SpecialFolder.ProgramFiles)]
    [InlineData(Environment.SpecialFolder.CommonApplicationData)]
    [InlineData(Environment.SpecialFolder.LocalApplicationData)]
    public void SystemAndApplicationPathsAreBlocked(Environment.SpecialFolder folder)
    {
        var path = Path.Combine(Environment.GetFolderPath(folder), "test.tmp");
        Assert.NotNull(_protection.GetPathProtectionReason(path));
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).TrashFile(path));
    }

    [Theory]
    [InlineData("desktop.ini")]
    [InlineData("otro-usuario/AppData/perfil.db")]
    public void InternalFilesAreProtectedWithoutSystemAttribute(string name)
    {
        var file = CreateFile(name);
        _protection.Apply([file], _store.LoadForAction());
        new ClassificationService().Classify([file]);
        Assert.True(file.IsProtected);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.Equal(ReviewPriority.Keep, file.ReviewPriority);
    }

    [Theory]
    [InlineData("relative.txt")]
    [InlineData(@"\\server\share\documento.txt")]
    [InlineData(@"\\?\C:\Windows\archivo.tmp")]
    [InlineData(@"C:\Users\Public\documento.txt:stream")]
    public void UnsupportedPathFormsAreRejected(string path)
        => Assert.NotNull(_protection.GetPathProtectionReason(path));

    [Fact]
    public void FolderPrefixDoesNotProtectUnrelatedSibling()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.Null(_protection.GetPathProtectionReason(windows + "-personal\\foto.jpg"));
        Assert.NotNull(_protection.GetPathProtectionReason(Path.Combine(_root, "..", "..", "AppData", "file.tmp")));
    }

    [Fact]
    public async Task ProtectedDuplicateCannotBeReclassifiedOrSelected()
    {
        var first = CreateFile("contrato.pdf");
        first.IsProtected = true;
        first.Reason = "Conservar";
        var second = CreateFile("copia.pdf");
        await new DuplicateDetectionService().DetectAsync([first, second]);
        Assert.Null(first.DuplicateGroupId);
        Assert.False(new FileItemViewModel(first).CanSelect);
    }

    [Fact]
    public async Task DuplicateContentsRequireReviewOfBothLocations()
    {
        var files = new[] { CreateFile("original.pdf"), CreateFile("copia.pdf") };
        await new DuplicateDetectionService().DetectAsync(files);
        Assert.All(files, f => Assert.False(f.IsSafeSuggestion));
        Assert.Single(files, f => f.IsDuplicateKeeper);
        Assert.All(files, f => Assert.False(new FileItemViewModel(f).IsSelected));
    }

    [Fact]
    public async Task CrossFolderDuplicateIsNotSafeForAutomaticCleanup()
    {
        var file = CreateFile("original.pdf");
        var copy = CreateFile("externa/copia.pdf");
        await new CrossFolderDuplicateService().DetectAsync([file], [Path.GetDirectoryName(copy.FullPath)!]);
        Assert.Equal(FileCategory.Duplicates, file.Category);
        Assert.False(file.IsSafeSuggestion);
    }

    [Fact]
    public void ProtectedModelIsRejectedEvenWhenCallingActionServiceDirectly()
    {
        var file = CreateFile("tesis.pdf");
        file.IsProtected = true;
        file.SuggestedAction = SuggestedAction.Trash;
        var service = new FileActionService(_store);
        Assert.Throws<InvalidOperationException>(() => service.ApplySuggestion(file));
        Assert.Throws<InvalidOperationException>(() => service.MoveToFolder(file, Path.Combine(_root, "destino")));
        Assert.True(File.Exists(file.FullPath));
        Assert.Equal(0, service.UndoCount);
    }

    [Fact]
    public void WhitelistIsReloadedAtExecutionForEveryPublicAction()
    {
        var file = CreateFile("tesis.pdf");
        file.SuggestedAction = SuggestedAction.Trash;
        _store.Save(new AppSettings { ProtectRecentDays = 0, WhitelistPatterns = ["tesis.*"] });
        var service = new FileActionService(_store);
        Assert.Throws<InvalidOperationException>(() => service.ApplySuggestion(file));
        Assert.Throws<InvalidOperationException>(() => service.TrashFile(file.FullPath));
        Assert.Throws<InvalidOperationException>(() => service.MoveFile(file.FullPath, Path.Combine(_root, "destino")));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void RecentlyModifiedFileCannotBypassProtectionThroughRawMove()
    {
        var file = CreateFile("tesis.pdf");
        _store.Save(new AppSettings { ProtectRecentDays = 3 });
        File.SetLastWriteTimeUtc(file.FullPath, DateTime.UtcNow);
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store)
            .MoveFile(file.FullPath, Path.Combine(_root, "destino")));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ModifiedFileRequiresNewScanBeforeApplyingSnapshot()
    {
        var file = CreateFile("tesis.pdf");
        file.SuggestedAction = SuggestedAction.MoveToDocuments;
        File.AppendAllText(file.FullPath, " cambios");
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).ApplySuggestion(file));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void HashCatchesSameLengthContentChangeWithPreservedTimestamp()
    {
        var file = CreateFile("tesis.pdf", "AAAA");
        file.Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file.FullPath)));
        file.SuggestedAction = SuggestedAction.Trash;
        File.WriteAllText(file.FullPath, "BBBB");
        File.SetLastWriteTimeUtc(file.FullPath, file.ModifiedUtc);
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).ApplySuggestion(file));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void CorruptSettingsBlockOperationsInsteadOfDiscardingProtections()
    {
        var file = CreateFile("tesis.pdf");
        File.WriteAllText(_store.FilePath, "{invalid");
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).TrashFile(file.FullPath));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void MovingIntoProtectedDestinationDoesNotCreateFolders()
    {
        var file = CreateFile("tesis.pdf");
        var destination = Path.Combine(_root, "AppData", "no-crear");
        Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).MoveFile(file.FullPath, destination));
        Assert.False(Directory.Exists(destination));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ValidMoveHandlesDirectoryNameCollisionAndCanBeUndone()
    {
        var file = CreateFile("tesis.pdf");
        var destination = Path.Combine(_root, "destino");
        Directory.CreateDirectory(Path.Combine(destination, file.Name));
        var service = new FileActionService(_store);
        var entry = service.MoveToFolder(file, destination);
        Assert.EndsWith("tesis (1).pdf", entry.ResultPath);
        Assert.True(File.Exists(entry.ResultPath));
        service.UndoLast();
        Assert.Equal("contenido de prueba", File.ReadAllText(file.FullPath));
        Assert.Equal(0, service.UndoCount);
    }

    [Fact]
    public void SystemAttributeIsRecheckedAtExecution()
    {
        var file = CreateFile("protegido.tmp");
        File.SetAttributes(file.FullPath, FileAttributes.System);
        try
        {
            Assert.Throws<InvalidOperationException>(() => new FileActionService(_store).TrashFile(file.FullPath));
        }
        finally { File.SetAttributes(file.FullPath, FileAttributes.Normal); }
    }

    [Fact]
    public async Task BackgroundProbeUsesWhitelistAndConservativeClassification()
    {
        CreateFile("backup.bak");
        CreateFile("editor.exe");
        CreateFile("importante.tmp");
        var candidate = CreateFile("descarga.part");
        var settings = new AppSettings { ProtectRecentDays = 0, WhitelistPatterns = ["importante.*"], Rules = [] };
        var result = await new BackgroundProbeService().ProbeAsync(_root, settings);
        Assert.NotNull(result);
        Assert.Equal(1, result.LikelyJunkCount);
        Assert.Equal(candidate.SizeBytes, result.LiberableBytesEstimate);
    }

    [Fact]
    public async Task ExplicitReviewRuleIsRespectedByDuplicateAnalysis()
    {
        var file = CreateFile("respaldo.pdf");
        var other = CreateFile("otra-copia.pdf");
        new ClassificationService().Classify([file], [new CustomRule
        {
            Name = "Conservar respaldo", Pattern = "*", Action = SuggestedAction.Review
        }]);
        await new DuplicateDetectionService().DetectAsync([file, other]);
        await new CrossFolderDuplicateService().DetectAsync([file], [_root]);
        Assert.Equal(SuggestedAction.Review, file.SuggestedAction);
        Assert.Null(file.DuplicateGroupId);
    }

    [Fact]
    public void FolderCreationRespectsProtectedDestinations()
    {
        var destination = Path.Combine(_root, "AppData");
        Assert.Throws<InvalidOperationException>(() => new DocumentOrganizerService().CreateCustomFolder(destination, "carpeta"));
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void JunctionAncestorCannotBypassSourceOrDestinationProtection()
    {
        var file = CreateFile("real/tesis.pdf");
        var junction = Path.Combine(_root, "enlace");
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe", Arguments = $"/c mklink /J \"{junction}\" \"{Path.GetDirectoryName(file.FullPath)}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        var service = new FileActionService(_store);
        Assert.NotNull(_protection.GetPathProtectionReason(Path.Combine(junction, file.Name)));
        Assert.Throws<InvalidOperationException>(() => service.MoveFile(Path.Combine(junction, file.Name), Path.Combine(_root, "destino")));
        Assert.Throws<InvalidOperationException>(() => service.MoveFile(file.FullPath, Path.Combine(junction, "destino")));
        Assert.True(File.Exists(file.FullPath));
        Directory.Delete(junction);
    }

    public void Dispose()
    {
        var expected = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "StarvingDisk-TestData")) + Path.DirectorySeparatorChar;
        if (!_root.StartsWith(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Directorio de pruebas fuera de la ubicación esperada.");
        Directory.Delete(_root, recursive: true);
    }
}
