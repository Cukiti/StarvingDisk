using StarvingDisk.Models;

namespace StarvingDisk.ViewModels;

public sealed record ReviewFilterOption(string Label, ReviewPriority? Priority, FileDecision? Decision = null);
