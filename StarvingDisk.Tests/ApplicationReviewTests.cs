using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class ApplicationReviewTests
{
    [Fact]
    public async Task ReviewUsesTheSelectedRegistrationAndOnlyOpensWindowsSettings()
    {
        var desktop = new ApplicationReviewItem("machine:editor", "Editor de vídeo", "3.2", "Estudio", null, true);
        var packaged = new ApplicationReviewItem("Package_a1", "Notas", "1.2.0.0", "Oficina", "Package_a1", false);
        var open = new List<string>();
        var copies = new List<string>();
        var inventory = new ApplicationReviewInventory([desktop, packaged], true);
        var view = new ApplicationsViewModel(() => inventory, open.Add, copies.Add);

        await view.RefreshCommand.ExecuteAsync(null);
        Assert.False(view.ReviewInWindowsCommand.CanExecute(null));
        Assert.Empty(open);
        Assert.Contains("inventario parcial", view.InventoryStatus);

        view.Search = "VIDEO";
        view.Selected = Assert.Single(view.Items);
        Assert.True(view.Selected.ObservedRunning);
        Assert.False(view.OpenPackageDetailsCommand.CanExecute(null));
        view.CopyNameCommand.Execute(null);
        view.ReviewInWindowsCommand.Execute(null);
        Assert.Equal("Editor de vídeo", Assert.Single(copies));
        Assert.Equal("ms-settings:appsfeatures", Assert.Single(open));

        view.Search = "Oficina";
        Assert.Null(view.Selected);
        view.Selected = Assert.Single(view.Items);
        Assert.Equal("Uso sin verificar", view.Selected.Observation);
        view.OpenPackageDetailsCommand.Execute(null);
        Assert.Equal("ms-settings:appsfeatures-app?Package_a1", open.Last());

        inventory = new ApplicationReviewInventory([desktop], false);
        await view.RefreshCommand.ExecuteAsync(null);
        Assert.Null(view.Selected);
        Assert.False(view.ReviewInWindowsCommand.CanExecute(null));
        Assert.False(view.OpenPackageDetailsCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(@"""C:\Apps\Prueba\app.exe"",-1", @"C:\Apps\Prueba\app.exe")]
    [InlineData(@"C:\Apps\Coma, Estudio\app.exe,3", @"C:\Apps\Coma, Estudio\app.exe")]
    [InlineData(@"C:\Apps\icono.dll,0", null)]
    [InlineData(@"C:\Apps\app.exe -argumento", null)]
    [InlineData(@"\\servidor\apps\app.exe", null)]
    [InlineData(@"C:app.exe", null)]
    public void ProcessObservationRequiresAnExactLocalExecutableRegistration(string registration, string? expected) =>
        Assert.Equal(expected, ApplicationReviewService.RegisteredExecutable(registration));
}
