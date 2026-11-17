using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed partial class SafetyTests
{
    [Fact]
    public void SavedPlansCanBeListedAndReloadedByAnotherServiceInstance()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var other = new ProjectPlanService(context.Actions, context.Store, Path.Combine(_root, "planes"));
        var record = Assert.Single(other.ListSaved().Plans);
        Assert.Equal(plan.Id, record.Id);
        Assert.Equal("Pendiente", record.StateText);
        Assert.True(record.CanPrepare);
        var loaded = other.Load(record.Id);
        Assert.Equal(plan.Moves[0].File.FullPath, loaded.Moves[0].File.FullPath);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void RebuildingReadyPlanCreatesAnotherPreviewAndDoesNotModifyOriginalRecord()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var previous = context.Plans.Build(context.Project, [file]);
        var json = File.ReadAllText(previous.RecordPath!);
        var rebuilt = context.Plans.RebuildPending(previous.Id);
        Assert.NotEqual(previous.Id, rebuilt.Id);
        Assert.Equal(previous.Id, rebuilt.PreviousPlanId);
        Assert.Single(rebuilt.Moves);
        Assert.Equal(ProjectPlanState.Ready, rebuilt.State);
        Assert.Equal(json, File.ReadAllText(previous.RecordPath!));
        Assert.True(File.Exists(file.FullPath));
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
    }

    [Fact]
    public void PartialPlanContinuesOnlyUnmovedFilesAcrossServiceInstances()
    {
        var context = ProjectContext();
        var a = CreateFile("entrada/a.pdf", "primero");
        var b = CreateFile("entrada/b.pdf", "segundo");
        Tag(context.Store, context.Project, a, b);
        var plan = context.Plans.Build(context.Project, [a, b]);
        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => context.Plans.Execute(plan, cts.Token, new ProjectProgress(_ => cts.Cancel())));
        var actions = new FileActionService(_store, context.Preferences, context.Store);
        var other = new ProjectPlanService(actions, context.Store, Path.Combine(_root, "planes"));
        var rebuilt = other.RebuildPending(plan.Id);
        Assert.Equal(b.FullPath, Assert.Single(rebuilt.Moves).File.FullPath);
        Assert.Contains(rebuilt.Skipped, text => text.Contains("no se repite"));
        other.Execute(rebuilt);
        Assert.Equal(ProjectPlanState.Completed, rebuilt.State);
        Assert.Equal("primero", File.ReadAllText(Path.Combine(context.Project.DestinationRoot, "a.pdf")));
        Assert.Equal("segundo", File.ReadAllText(Path.Combine(context.Project.DestinationRoot, "b.pdf")));
        Assert.Equal(1, actions.UndoCount);
        Assert.Equal(ProjectPlanState.Partial, other.Load(plan.Id).State);
    }

    [Fact]
    public void RebuildSkipsChangedMissingProtectedAndUnassignedSources()
    {
        var context = ProjectContext();
        var files = new[] { CreateFile("entrada/cambiado.pdf"), CreateFile("entrada/ausente.pdf"),
            CreateFile("entrada/protegido.pdf"), CreateFile("entrada/sin-proyecto.pdf"), CreateFile("entrada/valido.pdf") };
        Tag(context.Store, context.Project, files);
        var plan = context.Plans.Build(context.Project, files);
        File.AppendAllText(files[0].FullPath, " cambio");
        File.Delete(files[1].FullPath);
        context.Preferences.Set(files[2].FullPath, FileDecision.Protect);
        context.Store.Assign([files[3].FullPath], null);
        var rebuilt = context.Plans.RebuildPending(plan.Id);
        Assert.Equal(files[4].FullPath, Assert.Single(rebuilt.Moves).File.FullPath);
        Assert.Equal(4, rebuilt.Skipped.Count);
        Assert.False(Directory.Exists(context.Project.DestinationRoot));
    }

    [Fact]
    public void AmbiguousInterruptedMoveIsReportedWithoutInferringSuccess()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        Directory.CreateDirectory(context.Project.DestinationRoot);
        File.Move(file.FullPath, plan.Moves[0].DestinationPath);
        var record = JsonNode.Parse(File.ReadAllText(plan.RecordPath!))!;
        record["State"] = (int)ProjectPlanState.Running;
        File.WriteAllText(plan.RecordPath!, record.ToJsonString());
        var rebuilt = context.Plans.RebuildPending(plan.Id);
        Assert.Empty(rebuilt.Moves);
        Assert.Contains(rebuilt.Skipped, text => text.Contains("No se infiere"));
        Assert.Equal(0, context.Plans.Load(plan.Id).MovedCount);
        Assert.True(File.Exists(plan.Moves[0].DestinationPath));
    }

    [Fact]
    public void RunningRecordWithIntactSourcesCanProduceFreshPreview()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var record = JsonNode.Parse(File.ReadAllText(plan.RecordPath!))!;
        record["State"] = (int)ProjectPlanState.Running;
        File.WriteAllText(plan.RecordPath!, record.ToJsonString());
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(context.Plans.Load(plan.Id)));
        var rebuilt = context.Plans.RebuildPending(plan.Id);
        Assert.Single(rebuilt.Moves);
        Assert.Equal(ProjectPlanState.Ready, rebuilt.State);
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void CompletedRecordCannotBePreparedAgainEvenAfterUndo()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var stale = context.Plans.Load(plan.Id);
        context.Plans.Execute(plan);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(stale));
        Assert.Equal(ProjectPlanState.Completed, context.Plans.Load(plan.Id).State);
        context.Actions.UndoLast();
        Assert.Throws<InvalidOperationException>(() => context.Plans.RebuildPending(plan.Id));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void ActiveLockBlocksExecutionAndRebuildWithoutChangingRecord()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var json = File.ReadAllText(plan.RecordPath!);
        using (var held = new FileStream(Path.Combine(_root, "planes", plan.Id.ToString("N") + ".lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan));
            Assert.Throws<InvalidOperationException>(() => context.Plans.RebuildPending(plan.Id));
            Assert.Equal(json, File.ReadAllText(plan.RecordPath!));
        }
        Assert.Single(context.Plans.RebuildPending(plan.Id).Moves);
    }

    [Fact]
    public void CancelledPendingReviewDoesNotCreateANewPlan()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => context.Plans.RebuildPending(plan.Id, cts.Token));
        Assert.Single(context.Plans.ListSaved().Plans);
        Assert.True(File.Exists(file.FullPath));
    }

    [Theory]
    [InlineData("invalid-json")]
    [InlineData("wrong-id")]
    [InlineData("outside-target")]
    [InlineData("invalid-state")]
    [InlineData("completed-with-pending")]
    public void CorruptRecordsAreReportedAndNeverOverwritten(string kind)
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var record = JsonNode.Parse(File.ReadAllText(plan.RecordPath!))!;
        if (kind == "wrong-id") record["Id"] = Guid.NewGuid();
        if (kind == "outside-target") record["Moves"]![0]!["DestinationPath"] = Path.Combine(_root, "fuera", "a.pdf");
        if (kind == "invalid-state") record["State"] = 999;
        if (kind == "completed-with-pending") record["State"] = (int)ProjectPlanState.Completed;
        var json = kind == "invalid-json" ? "{invalid" : record.ToJsonString();
        File.WriteAllText(plan.RecordPath!, json);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Load(plan.Id));
        var catalog = context.Plans.ListSaved();
        Assert.Empty(catalog.Plans);
        Assert.Single(catalog.Issues);
        Assert.True(catalog.IsPartial);
        Assert.Equal(json, File.ReadAllText(plan.RecordPath!));
        Assert.True(File.Exists(file.FullPath));
    }

    [Fact]
    public void RecordPathFromJsonIsIgnored()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var record = JsonNode.Parse(File.ReadAllText(plan.RecordPath!))!;
        record["RecordPath"] = Path.Combine(_root, "otra-ruta.json");
        File.WriteAllText(plan.RecordPath!, record.ToJsonString());
        Assert.Equal(plan.RecordPath, context.Plans.Load(plan.Id).RecordPath);
        Assert.False(File.Exists(Path.Combine(_root, "otra-ruta.json")));
    }

    [Fact]
    public void SavedPlansListFiltersByProjectAndReportsDisplayLimit()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        context.Plans.Build(context.Project, [file]);
        context.Plans.Build(context.Project, [file]);
        var another = context.Store.Create("Otro", ProjectKind.Personal, Path.Combine(_root, "otro"));
        var b = CreateFile("entrada/b.pdf");
        Tag(context.Store, another, b);
        context.Plans.Build(another, [b]);
        var result = context.Plans.ListSaved(1, context.Project.Id);
        Assert.Single(result.Plans);
        Assert.True(result.IsPartial);
        Assert.All(result.Plans, p => Assert.Equal(context.Project.Id, p.ProjectId));
        Assert.Equal(3, context.Plans.ListSaved().Plans.Count);
    }

    [Fact]
    public void ProjectMembershipIsRecheckedBetweenIndividualMoves()
    {
        var context = ProjectContext();
        var a = CreateFile("entrada/a.pdf");
        var b = CreateFile("entrada/b.pdf");
        Tag(context.Store, context.Project, a, b);
        var plan = context.Plans.Build(context.Project, [a, b]);
        Assert.Throws<InvalidOperationException>(() => context.Plans.Execute(plan,
            progress: new ProjectProgress(_ => context.Store.Assign([b.FullPath], null))));
        Assert.Equal(ProjectPlanState.Partial, plan.State);
        Assert.Equal(1, plan.MovedCount);
        Assert.True(File.Exists(b.FullPath));
    }

    [Fact]
    public async Task SavedPlansViewModelRefreshesStateWithoutMovingFiles()
    {
        var context = ProjectContext();
        var file = CreateFile("entrada/a.pdf");
        Tag(context.Store, context.Project, file);
        var plan = context.Plans.Build(context.Project, [file]);
        var vm = new ProjectsViewModel(context.Store, context.Actions,
            new HistoryStore(Path.Combine(_root, "history.json")), context.Plans);
        Assert.Equal(plan.Id, Assert.Single(vm.SavedPlans).Id);
        Assert.True(File.Exists(file.FullPath));
        context.Plans.Execute(plan);
        vm.RefreshSavedPlansCommand.Execute(null);
        Assert.False(Assert.Single(vm.SavedPlans).CanPrepare);
        await vm.PreparePendingPlanCommand.ExecuteAsync(null);
        Assert.Contains("no tiene movimientos pendientes", vm.Status);
    }
}
