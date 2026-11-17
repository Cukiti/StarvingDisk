using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using StarvingDisk.Models;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class LocalOrganizationPlannerTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"starving-ai-test-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public void PreparesOnlyEligibleMarkedFilesAndKeepsStableIds()
    {
        FileItem Item(string name, bool protect = false, FileDecision decision = FileDecision.None) => new()
        {
            Name = name, FullPath = Path.Combine(_root, name), Extension = ".txt",
            IsProtected = protect, UserDecision = decision, StorageInfo = new(null, null, 1, null)
        };
        var selected = Item("factura.txt");
        var candidate = Assert.Single(LocalOrganizationPlanner.Prepare([
            Item("protegido.txt", protect: true), selected, selected,
            Item("conservar.txt", decision: FileDecision.Keep)
        ]));
        Assert.Equal(1, candidate.Id);
        Assert.Equal(selected.FullPath, candidate.SourcePath);
    }

    [Fact]
    public void PlanKeepsNameAndBytesAndDoesNotCreateFolders()
    {
        var source = Path.Combine(_root, "factura.txt");
        File.WriteAllText(source, "datos sintéticos");
        var result = Assert.Single(LocalOrganizationPlanner.Validate(_root, Candidates, """
            {"propuestas":[{"id":1,"carpetas":["Trabajo","Facturas"],"motivo":"Organizar facturas"}]}
            """));
        Assert.Equal(source, result.SourcePath);
        Assert.Equal(Path.Combine(_root, "Trabajo", "Facturas", "factura.txt"), result.DestinationPath);
        Assert.Equal("datos sintéticos", File.ReadAllText(source));
        Assert.False(Directory.Exists(Path.Combine(_root, "Trabajo")));
    }

    [Theory]
    [InlineData("""{"propuestas":[{"id":99,"carpetas":["Facturas"],"motivo":"x"}]}""")]
    [InlineData("""{"propuestas":[{"id":1,"carpetas":[".."],"motivo":"x"}]}""")]
    [InlineData("""{"propuestas":[{"id":1,"carpetas":["C:\\Facturas"],"motivo":"x"}]}""")]
    [InlineData("""{"propuestas":[{"id":1,"carpetas":["NUL"],"motivo":"x"}]}""")]
    [InlineData("""{"propuestas":[{"id":1,"carpetas":["Facturas"],"motivo":"x","borrar":true}]}""")]
    [InlineData("""{"propuestas":[{"id":1,"carpetas":["Facturas"],"motivo":"x"},{"id":1,"carpetas":["Otros"],"motivo":"x"}]}""")]
    public void RejectsUnknownFilesAndUnsafeOutput(string json)
    {
        Assert.Throws<InvalidDataException>(() => LocalOrganizationPlanner.Validate(_root, Candidates, json));
    }

    [Fact]
    public void RejectsExistingDestinationWithoutOverwritingIt()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "Facturas"));
        var occupied = Path.Combine(directory.FullName, "factura.txt");
        File.WriteAllText(occupied, "conservar");
        Assert.Throws<InvalidDataException>(() => LocalOrganizationPlanner.Validate(_root, Candidates, """
            {"propuestas":[{"id":1,"carpetas":["Facturas"],"motivo":"x"}]}
            """));
        Assert.Equal("conservar", File.ReadAllText(occupied));
    }

    [LocalModelFact]
    public async Task ProposesFromRealLocalModel()
    {
        var engine = Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_SERVER");
        var model = Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_MODEL");
        using var server = engine is not null && model is not null
            ? await LocalModelServer.StartAsync(engine, model, CancellationToken.None) : null;
        var port = server?.Port ?? int.Parse(Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_PORT")!);
        using var ownedProcess = server is null ? null : Process.GetProcessById(server.ProcessId);
        server?.EnsureListening();
        if (server is not null)
        {
            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });
            using var rejected = await client.PostAsJsonAsync($"http://127.0.0.1:{port}/tokenize", new { content = "QA" });
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }
        var inventory = Candidates;
        foreach (var candidate in inventory) File.WriteAllText(candidate.SourcePath, candidate.Name);
        var plan = await LocalOrganizationPlanner.ProposeAsync(_root, inventory, port, CancellationToken.None, server?.ApiKey);
        Assert.NotEmpty(plan);
        Assert.All(plan, proposal => Assert.False(File.Exists(proposal.DestinationPath)));

        var settings = new SettingsStore(Path.Combine(_root, "settings.json"));
        settings.Save(new AppSettings { ProtectRecentDays = 0 });
        var actions = new FileActionService(settings, new FilePreferenceStore(Path.Combine(_root, "preferences.json")),
            new ProjectStore(Path.Combine(_root, "projects.json")));
        var view = new StarvingDisk.ViewModels.ActionViewModel(actions, new ImpactPreviewService(), new DocumentOrganizerService(),
            new HistoryStore(Path.Combine(_root, "history.json")));
        var scan = await new FileScanService().ScanAsync(_root);
        var requests = plan.Select(proposal =>
        {
            var file = scan.Files.Single(item => item.FullPath == proposal.SourcePath);
            file.SuggestedAction = SuggestedAction.MoveToCustom;
            file.CustomDestination = Path.GetDirectoryName(proposal.DestinationPath);
            return (View: new StarvingDisk.ViewModels.FileItemViewModel(file), File: file);
        }).ToArray();
        var destinations = plan.ToDictionary(proposal => proposal.SourcePath, proposal => proposal.DestinationPath, StringComparer.OrdinalIgnoreCase);
        await view.ReviewLocalOrganizationAsync(_root, requests, destinations, preview =>
        {
            Assert.Equal(plan.Count, preview.MoveCount);
            Assert.Equal(0, preview.TrashCount);
            Assert.All(plan, proposal => Assert.False(File.Exists(proposal.DestinationPath)));
            return true;
        });
        Assert.Equal(plan.Count, view.LastReport?.Moved);
        Assert.All(plan, proposal =>
            Assert.Equal(Path.GetFileName(proposal.SourcePath), File.ReadAllText(proposal.DestinationPath)));
        Assert.Equal(plan.Count, actions.UndoAll(out var errors));
        Assert.Empty(errors);
        Assert.All(inventory, candidate => Assert.Equal(candidate.Name, File.ReadAllText(candidate.SourcePath)));
        if (server is not null)
        {
            server.Dispose();
            await ownedProcess!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(ownedProcess.HasExited);
        }
    }

    [Fact]
    public void ManagedEngineChecksItsLocalInputsBeforeLaunchingAnything()
    {
        var engine = Path.Combine(_root, "llama-server.exe");
        var wrongModel = Path.Combine(_root, "incompleto.gguf");
        File.WriteAllText(engine, "ejecutable ficticio de prueba");
        File.WriteAllText(wrongModel, "texto sin cabecera");
        Assert.Contains("cabecera GGUF", Assert.Throws<IOException>(() => LocalModelServer.ValidateInputs(engine, wrongModel)).Message);
        Assert.Contains("instalación local", Assert.Throws<IOException>(() => LocalModelServer.ValidateInputs(@"\\host\bin\llama-server.exe", wrongModel)).Message);
        File.WriteAllText(wrongModel, "GGUF");
        LocalModelServer.ValidateInputs(engine, wrongModel);
    }

    private sealed class LocalModelFactAttribute : FactAttribute
    {
        public LocalModelFactAttribute()
        {
            if (File.Exists(Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_SERVER")) &&
                File.Exists(Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_MODEL"))) return;
            if (!int.TryParse(Environment.GetEnvironmentVariable("STARVINGDISK_TEST_LLAMA_PORT"), out var port) ||
                port is < 1 or > 65535)
                Skip = "Configura el ejecutable y modelo de QA o STARVINGDISK_TEST_LLAMA_PORT para probar con un modelo real.";
        }
    }

    private OrganizationCandidate[] Candidates =>
    [
        new(1, "factura.txt", Path.Combine(_root, "factura.txt"), "Documentos"),
        new(2, "foto de vacaciones.jpg", Path.Combine(_root, "foto de vacaciones.jpg"), "Imágenes")
    ];

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.Delete(file);
        foreach (var directory in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length))
            Directory.Delete(directory);
        Directory.Delete(_root);
    }
}
