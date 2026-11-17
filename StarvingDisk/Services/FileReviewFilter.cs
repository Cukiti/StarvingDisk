using StarvingDisk.Models;

namespace StarvingDisk.Services;

public static class FileReviewFilter
{
    public static bool Matches(FileItem file, FileCategory category, ReviewPriority? priority, string? search,
        Guid? projectId = null, bool onlyUnassigned = false, FileDecision? decision = null, FileSearchQuery? query = null)
    {
        if (category != FileCategory.All && category != file.Category) return false;
        if (priority is not null && priority != file.ReviewPriority) return false;
        if (decision is not null && decision != file.UserDecision) return false;
        if (projectId is not null && file.ProjectId != projectId) return false;
        if (onlyUnassigned && file.ProjectId is not null) return false;
        return (query ?? FileSearchQuery.Parse(search)).Matches(file);
    }
}
