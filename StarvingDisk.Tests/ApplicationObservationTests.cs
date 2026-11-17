using System.IO;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public async Task ApplicationObservationsAreOptInAndSurviveRestartUntilCleared()
    {
        var path = Path.Combine(_root, "observaciones.json");
        var app = new ApplicationReviewItem("programa:editor", "Editor de prueba", "1.2", "Editor", null, true);
        var missing = new ApplicationReviewItem("programa:otros", "Otra app", "2.1", "Editor", null, false);
        var inventory = new ApplicationReviewInventory([missing, app], false);
        using (var view = new ApplicationsViewModel(() => inventory, _ => { }, _ => { }, new(path)))
        {
            await view.RefreshCommand.ExecuteAsync(null);
            Assert.True(Assert.Single(view.Items, item => item.Name == app.Name).ObservedRunning);
            Assert.False(File.Exists(path));

            view.ObserveActivity = true;
            await view.RefreshCommand.ExecutionTask!;
            Assert.NotNull(Assert.Single(view.Items, item => item.Name == app.Name).LastObserved);
            Assert.Null(Assert.Single(view.Items, item => item.Name == missing.Name).LastObserved);
        }

        using var restarted = new ApplicationsViewModel(() => new([missing, app with { ObservedRunning = false }], false),
            _ => { }, _ => { }, new(path));
        await restarted.RefreshCommand.ExecuteAsync(null);
        Assert.False(restarted.ObserveActivity);
        restarted.ShowOldestDetectionsFirst = true;
        Assert.Contains("Última detección local", restarted.Items[0].Observation);
        Assert.Equal("Uso sin verificar", restarted.Items[1].Observation);
        Assert.DoesNotContain(app.Name, File.ReadAllText(path));
        await restarted.ClearObservationHistoryCommand.ExecuteAsync(null);
        Assert.False(File.Exists(path));
        Assert.All(restarted.Items, item => Assert.Null(item.LastObserved));
    }

    [Fact]
    public async Task StoppingObservationWhileWindowsIsBeingReadPreventsAHistoryWrite()
    {
        var path = Path.Combine(_root, "observaciones.json");
        var app = new ApplicationReviewItem("programa:editor", "Editor de prueba", "1.2", "Editor", null, true);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var view = new ApplicationsViewModel(() =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("El sondeo de prueba no se liberó.");
            return new([app], false);
        }, _ => { }, _ => { }, new(path));

        view.ObserveActivity = true;
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try { view.ObserveActivity = false; }
        finally { release.Set(); }
        await view.RefreshCommand.ExecutionTask!;
        Assert.False(File.Exists(path));
        Assert.True(Assert.Single(view.Items).ObservedRunning);
        Assert.Null(Assert.Single(view.Items).LastObserved);
    }

    [Fact]
    public void ObservationHistoryOnlyRetainsDatedEvidenceForTheExactRegistration()
    {
        var path = Path.Combine(_root, "observaciones.json");
        var store = new ApplicationObservationStore(path);
        var now = DateTimeOffset.UtcNow;
        var app = new ApplicationReviewItem("programa:editor", "Editor de prueba", "1.2", "Editor", null, true);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => store.Observe([app], now, cancelled.Token));
        Assert.False(File.Exists(path));

        store.Observe([app], now, CancellationToken.None);
        var saved = store.Read(now.AddDays(180));
        Assert.Equal(now, saved[ApplicationObservationStore.Key(app)]);
        Assert.DoesNotContain(ApplicationObservationStore.Key(app with { Version = "2.0" }), saved.Keys);
        Assert.Empty(store.Read(now.AddDays(181)));
    }
}
