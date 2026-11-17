namespace StarvingDisk.Models;

public sealed record ActionFailure(string Name, string FullPath, string Reason);

public sealed record ActionBatchReport(int Requested, int Moved, int Trashed, int Failed, bool Cancelled,
    long BytesMoved, long BytesTrashed, IReadOnlyList<ActionFailure> Failures, string Warning, string Operation = "Aplicar cambios")
{
    public IReadOnlyList<VolumeSpaceObservation> SpaceObservations { get; init; } = [];
    public long BytesSelectedForTrash { get; init; }
    public int DeletedPermanently { get; init; }
    public long BytesDeletedPermanently { get; init; }
    public int Completed => Moved + Trashed + DeletedPermanently;
    public int Pending => Math.Max(0, Requested - Completed - Failed);
    public string Summary => $"{Completed} {(Completed == 1 ? "completado" : "completados")} · {Failed} {(Failed == 1 ? "error" : "errores")} · {Pending} {(Pending == 1 ? "pendiente" : "pendientes")}";
}
