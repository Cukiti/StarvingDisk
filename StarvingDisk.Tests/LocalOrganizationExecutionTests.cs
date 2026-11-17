using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalOrganizationMovesOnlyTheConfirmedExactSubsetAndSupportsUndo(bool confirm)
    {
        var invoice = CreateFile("factura.txt", "contenido sintético");
        var remainder = CreateFile("foto.jpg");
        var scanned = (await Inventory()).Files;
        var candidates = LocalOrganizationPlanner.Prepare(scanned);
        var id = Assert.Single(candidates, item => item.SourcePath == invoice.FullPath).Id;
        var proposal = Assert.Single(LocalOrganizationPlanner.Validate(_root, candidates, $$"""
            {"propuestas":[{"id":{{id}},"carpetas":["Trabajo","Facturas"],"motivo":"Agrupar facturas"}]}
            """));
        var file = Assert.Single(scanned, item => item.FullPath == invoice.FullPath);
        var row = MarkForOrganization(file, proposal.DestinationPath);
        var context = BatchContext();
        var destination = proposal.DestinationPath;

        await context.View.ReviewLocalOrganizationAsync(_root, [(row, file)], new Dictionary<string, string>
            { [file.FullPath] = destination }, preview =>
        {
            var item = Assert.Single(preview.Items);
            Assert.Equal(0, preview.TrashCount);
            Assert.Equal(invoice.FullPath, item.SourcePath);
            Assert.Equal(destination, item.DestinationFolder);
            Assert.False(Directory.Exists(Path.Combine(_root, "Trabajo")));
            return confirm;
        });

        Assert.True(File.Exists(remainder.FullPath));
        Assert.Equal(confirm, File.Exists(destination));
        Assert.Equal(!confirm, File.Exists(invoice.FullPath));
        if (!confirm)
        {
            Assert.Null(context.View.LastReport);
            Assert.False(Directory.Exists(Path.Combine(_root, "Trabajo")));
            return;
        }
        Assert.Equal("Organización asistida", context.View.LastReport!.Operation);
        Assert.Equal(1, context.View.LastReport.Moved);
        Assert.Equal("contenido sintético", File.ReadAllText(destination));
        Assert.Equal(invoice.FullPath, context.Actions.UndoLast()?.OriginalPath);
        Assert.Equal("contenido sintético", File.ReadAllText(invoice.FullPath));
        Assert.False(File.Exists(destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalOrganizationRevalidatesFilesystemAndSavedDecisionsAfterConfirmation(bool occupied)
    {
        var source = CreateFile("factura.txt", "documento a conservar");
        var file = Assert.Single((await Inventory()).Files, item => item.FullPath == source.FullPath);
        var destination = Path.Combine(_root, "Facturas", source.Name);
        var row = MarkForOrganization(file, destination);
        var context = BatchContext();

        await context.View.ReviewLocalOrganizationAsync(_root, [(row, file)], new Dictionary<string, string>
            { [file.FullPath] = destination }, _ =>
        {
            if (occupied)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllText(destination, "no sobrescribir");
            }
            else PreferenceStore().Set(source.FullPath, FileDecision.Keep);
            return true;
        });

        Assert.Equal(1, context.View.LastReport!.Failed);
        Assert.Equal(0, context.View.LastReport.Completed);
        Assert.Equal("documento a conservar", File.ReadAllText(source.FullPath));
        if (occupied) Assert.Equal("no sobrescribir", File.ReadAllText(destination));
        else Assert.False(Directory.Exists(Path.GetDirectoryName(destination)!));
    }

    private static FileItemViewModel MarkForOrganization(FileItem file, string destination)
    {
        file.SuggestedAction = SuggestedAction.MoveToCustom;
        file.CustomDestination = Path.GetDirectoryName(destination);
        return new(file);
    }
}
