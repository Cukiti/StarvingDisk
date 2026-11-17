namespace StarvingDisk.ViewModels;

public sealed record ProjectFilterOption(string Label, Guid? ProjectId = null, bool OnlyUnassigned = false);
