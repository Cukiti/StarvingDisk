using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Messages;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class SpaceObservationTests
{
    internal static VolumeSpaceReading Reading(long free = 400, long available = 300, string id = "volume-a", int second = 0) =>
        new("C:\\", id, 1000, free, available, new DateTime(2026, 11, 1, 12, 0, second, DateTimeKind.Utc), null);

    internal sealed class Probe(Func<string, int, VolumeSpaceReading> read) : IVolumeSpaceProbe
    {
        public int Reads { get; private set; }
        public string GetVolumeRoot(string path) => path.StartsWith("D:", StringComparison.OrdinalIgnoreCase) ? "D:\\" : "C:\\";
        public VolumeSpaceReading Read(string root) => read(root, Reads++);
    }

    [Theory]
    [InlineData(600, 200)]
    [InlineData(200, -200)]
    [InlineData(400, 0)]
    public void ObservesPositiveNegativeAndUnchangedFreeSpaceWithoutAttribution(long after, long delta)
    {
        var observation = new VolumeSpaceObservation(Reading(), Reading(after, Math.Min(after, 300), second: 1));
        Assert.Equal(delta, observation.FreeSpaceDelta);
        Assert.Contains("otras aplicaciones", VolumeSpaceText.AttributionNote);
        Assert.DoesNotContain("recuperados", VolumeSpaceText.Describe(observation));
    }

    [Fact]
    public void AvailableQuotaIsNotUsedAsPhysicalFreeSpaceDelta()
    {
        var observation = new VolumeSpaceObservation(Reading(), Reading(400, 100, second: 1));
        Assert.Equal(0, observation.FreeSpaceDelta);
    }

    [Fact]
    public void ReplacementVolumeOrChangedCapacityNeverProducesARecoveryNumber()
    {
        Assert.Null(new VolumeSpaceObservation(Reading(), Reading(700, id: "replacement", second: 1)).FreeSpaceDelta);
        Assert.Null(new VolumeSpaceObservation(Reading(), Reading(700, second: 1) with { TotalBytes = 2000 }).FreeSpaceDelta);
    }

    [Fact]
    public void UnavailableAndInvalidMeasurementsNeverMasqueradeAsZero()
    {
        var invalid = Reading() with { FreeBytes = -1 };
        Assert.Null(new VolumeSpaceObservation(Reading(), invalid).FreeSpaceDelta);
        var unknown = Reading() with { Error = "Unidad desconectada", FreeBytes = null };
        var observation = new VolumeSpaceObservation(Reading(), unknown);
        Assert.Null(observation.FreeSpaceDelta);
        Assert.Contains("no disponible", VolumeSpaceText.Describe(observation));
    }

    [Fact]
    public void CaptureReadsEachVolumeOnceAndIncludesDestinations()
    {
        var probe = new Probe((root, _) => Reading() with { RootPath = root });
        var readings = new VolumeSpaceService(probe).Capture(["C:\\a", "C:\\b", "D:\\destino"]);
        Assert.Equal(2, probe.Reads);
        Assert.Equal(2, readings.Count);
    }

    [Fact]
    public void RecycleGuardRejectsPermanentOrUnconfirmedDeletes()
    {
        var guard = new RecycleOperationGuard();
        Assert.True(guard.BeforeDelete(0) < 0);
        Assert.True(guard.AfterDelete(0, true) < 0);
        Assert.False(guard.RecyclingConfirmed);
        Assert.Equal(0, guard.BeforeDelete(0x80));
        Assert.True(guard.AfterDelete(0, false) < 0);
        Assert.True(guard.AfterDelete(unchecked((int)0x80004005), true) < 0);
        Assert.Equal(0, guard.AfterDelete(0, true));
        Assert.True(guard.RecyclingConfirmed);
    }

    [Theory]
    [InlineData("informe", @"C:\Datos", @"C:\$Recycle.Bin\usuario\$R123.txt", true)]
    [InlineData("informe.txt", @"C:\Datos", @"C:\$Recycle.Bin\usuario\$R999.txt", false)]
    [InlineData("informe", null, @"C:\$Recycle.Bin\usuario\$R123.txt", false)]
    public void ReceiptMatchingSupportsHiddenExtensionsButRequiresExactItemAndOriginalLocation(
        string name, string? location, string path, bool expected)
        => Assert.Equal(expected, RecycleBinIdentity.MatchesReceipt(@"C:\Datos\informe.txt", name, location,
            path, @"C:\$Recycle.Bin\usuario\$R123.txt"));

    [Theory]
    [InlineData(@"\\servidor\carpeta\archivo.txt")]
    [InlineData("relativa.txt")]
    public void UnvalidatedRecycleLocationsAreRejectedBeforeAnyOperation(string path)
        => Assert.False(new RecycleCapabilityService().Check(path).CanAttempt);
}

public sealed partial class SafetyTests
{
    [Fact]
    public void ProductionSpaceProbeMeasuresActualVolumeWithoutModifyingFiles()
    {
        var file = CreateFile("medicion.txt", "sin cambios");
        var service = new VolumeSpaceService();
        var before = service.Capture([file.FullPath, Path.Combine(_root, "destino-no-creado", "subcarpeta")]);
        Assert.Single(before);
        Assert.True(before[0].IsValid);
        Assert.NotNull(before[0].VolumeId);
        var observation = Assert.Single(service.Complete(before));
        Assert.True(observation.IsComparable);
        Assert.Equal("sin cambios", File.ReadAllText(file.FullPath));
        Assert.False(Directory.Exists(Path.Combine(_root, "destino-no-creado")));
    }

    [Fact]
    public async Task BatchPersistsObservedSpaceSeparatelyFromMovedAndTrashedBytes()
    {
        var context = BatchContext();
        var probe = new SpaceObservationTests.Probe((_, index) => SpaceObservationTests.Reading(index == 0 ? 400 : 600, second: index));
        var view = new ActionViewModel(context.Actions, new ImpactPreviewService(), new DocumentOrganizerService(),
            context.History, new VolumeSpaceService(probe));
        var file = BatchFile("mover.txt");
        await view.RunCustomActionAsync([file], "organized");
        Assert.Equal(1, view.LastReport!.Moved);
        Assert.Equal(file.SizeBytes, view.LastReport.BytesMoved);
        Assert.Equal(0, view.LastReport.BytesTrashed);
        Assert.Equal(200, Assert.Single(view.LastReport.SpaceObservations).FreeSpaceDelta);
        Assert.Equal(200, Assert.Single(Assert.Single(context.History.Load()).SpaceObservations).FreeSpaceDelta);
        Assert.Contains("otras aplicaciones", view.SpaceObservationText);
        Assert.Contains("No es espacio liberado", view.OperationBytesText);
    }

    [Fact]
    public async Task PostMeasurementFailurePreservesCompletedChangesAndUndo()
    {
        var context = BatchContext();
        var probe = new SpaceObservationTests.Probe((_, index) => index == 0 ? SpaceObservationTests.Reading()
            : throw new IOException("Disco desconectado"));
        var view = new ActionViewModel(context.Actions, new ImpactPreviewService(), new DocumentOrganizerService(),
            context.History, new VolumeSpaceService(probe));
        await view.RunCustomActionAsync([BatchFile("mover.txt")], "organized");
        Assert.Equal(1, view.LastReport!.Completed);
        Assert.Null(Assert.Single(view.LastReport.SpaceObservations).FreeSpaceDelta);
        Assert.Equal(1, context.Actions.UndoCount);
        Assert.False(view.IsExecuting);
    }

    [Fact]
    public async Task FailedTrashRequestKeepsSelectedBytesSeparateFromSentBytes()
    {
        var context = BatchContext();
        var file = CreateFile("seleccionado.txt");
        file.SuggestedAction = SuggestedAction.Trash;
        File.AppendAllText(file.FullPath, "cambió antes de aplicar");
        var listener = new object();
        ActionCompletedMessage? completed = null;
        WeakReferenceMessenger.Default.Register<ActionCompletedMessage>(listener, (_, message) => completed = message);
        try { await context.View.RunCustomActionAsync([new(file)], "papelera"); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        Assert.Equal(1, context.View.LastReport!.Failed);
        Assert.Equal(file.SizeBytes, context.View.LastReport.BytesSelectedForTrash);
        Assert.Equal(0, context.View.LastReport.BytesTrashed);
        Assert.Equal(file.SizeBytes, Assert.Single(context.History.Load()).BytesSelectedForTrash);
        Assert.Contains("sin enviar", context.View.OperationBytesText);
        Assert.Contains("No hay cambios confirmados", completed!.StatusText);
        Assert.DoesNotContain("No se aplicaron cambios", completed.StatusText);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public async Task ImmediateCancellationDoesNotMeasureOrModifyFiles()
    {
        var context = BatchContext();
        var probe = new SpaceObservationTests.Probe((_, _) => SpaceObservationTests.Reading());
        var view = new ActionViewModel(context.Actions, new ImpactPreviewService(), new DocumentOrganizerService(),
            context.History, new VolumeSpaceService(probe));
        var listener = new object();
        WeakReferenceMessenger.Default.Register<ActionStartedMessage>(listener, (_, _) => view.CancelActions());
        try { await view.RunCustomActionAsync([BatchFile("mover.txt")], "organized"); }
        finally { WeakReferenceMessenger.Default.UnregisterAll(listener); }
        Assert.Equal(0, probe.Reads);
        Assert.True(view.LastReport!.Cancelled);
        Assert.Empty(view.LastReport.SpaceObservations);
    }

    [Fact]
    public void LegacyHistoryLoadsWithoutInventedSpaceMeasurements()
    {
        var path = Path.Combine(_root, "history-legacy.json");
        File.WriteAllText(path, "[{\"summary\":\"Anterior\",\"bytesTrashed\":100}]");
        var session = Assert.Single(new HistoryStore(path).Load());
        Assert.Equal(100, session.BytesTrashed);
        Assert.Empty(session.SpaceObservations);
    }

    [Fact]
    public void NativeRecycleAndRestoreUsesOnlyOneIsolatedDisposableFile()
    {
        var file = CreateFile("papelera-ñ-" + Guid.NewGuid().ToString("N") + ".txt", "Prueba aislada y recuperable de StarvingDisk.");
        var actions = new FileActionService(_store, PreferenceStore(), new ProjectStore(Path.Combine(_root, "recycle-projects.json")));
        var entry = actions.TrashFile(file.FullPath);
        Assert.Equal(ActionType.Trash, entry.Type);
        Assert.False(File.Exists(file.FullPath));
        Assert.NotEqual(FileActionService.WindowsRecycleBinMarker, entry.ResultPath);
        Assert.True(File.Exists(entry.ResultPath));
        Assert.NotNull(entry.ResultIdentity);
        try
        {
            Assert.Throws<IOException>(() => WindowsRecycleBinService.Restore(file.FullPath, entry.ResultPath,
                entry.ResultSizeBytes, entry.ResultModifiedUtc, new FileIdentity(0, 0, 0)));
            Assert.True(File.Exists(entry.ResultPath));
            File.WriteAllText(file.FullPath, "Destino ocupado en prueba aislada");
            Assert.Throws<IOException>(() => actions.UndoLast());
            Assert.Equal("Destino ocupado en prueba aislada", File.ReadAllText(file.FullPath));
            Assert.Equal(1, actions.UndoCount);
            File.Delete(file.FullPath); // Only the disposable conflicting file created above, inside this fixture.
            actions.UndoLast();
            Assert.Equal("Prueba aislada y recuperable de StarvingDisk.", File.ReadAllText(file.FullPath));
            Assert.Equal(0, actions.UndoCount);
            Assert.Empty(actions.Journal.Read(entry.JournalId!.Value).Error);
        }
        finally
        {
            if (!File.Exists(file.FullPath) && File.Exists(entry.ResultPath))
                WindowsRecycleBinService.Restore(file.FullPath, entry.ResultPath, entry.ResultSizeBytes, entry.ResultModifiedUtc, entry.ResultIdentity);
        }
    }
}
