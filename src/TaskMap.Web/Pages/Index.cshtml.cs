using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;

namespace TaskMap.Web.Pages;

public sealed class IndexModel(AppDbContext db) : PageModel
{
    public IReadOnlyList<ProjectSummaryVm> Projects { get; private set; } = [];
    public IReadOnlyList<RecentTaskVm> RecentTasks { get; private set; } = [];
    public int TotalTasksCount { get; private set; }
    public int InProgressCount { get; private set; }
    public int DoneCount { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Projects = await db.Projects
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new ProjectSummaryVm(
                p.Id,
                p.Key,
                p.Name,
                p.Description,
                p.Owner.FullName,
                TaskUiHelpers.SafeAvatarToken(p.Owner.AvatarToken),
                p.Tasks.Count,
                p.Tasks.Count(t => t.Status == TaskItemStatus.Backlog),
                p.Tasks.Count(t => t.Status == TaskItemStatus.Todo),
                p.Tasks.Count(t => t.Status == TaskItemStatus.InProgress),
                p.Tasks.Count(t => t.Status == TaskItemStatus.InReview),
                p.Tasks.Count(t => t.Status == TaskItemStatus.Done)))
            .ToListAsync(ct);

        TotalTasksCount = Projects.Sum(p => p.TotalTasks);
        InProgressCount = Projects.Sum(p => p.InProgressCount + p.InReviewCount);
        DoneCount = Projects.Sum(p => p.DoneCount);

        RecentTasks = await db.TaskItems
            .AsNoTracking()
            .OrderByDescending(t => t.UpdatedAt)
            .Take(8)
            .Select(t => new RecentTaskVm(
                t.Id,
                t.ProjectId,
                t.Project.Key,
                t.Title,
                t.Status,
                t.Priority,
                t.Assignee != null ? t.Assignee.FullName : null,
                t.Assignee != null ? TaskUiHelpers.SafeAvatarToken(t.Assignee.AvatarToken) : null,
                t.Votes.Count,
                t.Comments.Count,
                t.TaskLabels
                    .OrderBy(tl => tl.Label.Name)
                    .Select(tl => new LabelChipPayload(
                        tl.Label.Id,
                        tl.Label.Name,
                        TaskUiHelpers.SafeLabelColorToken(tl.Label.ColorToken),
                        tl.Label.ColorHex))
                    .ToList()))
            .ToListAsync(ct);
    }

    public sealed record ProjectSummaryVm(
        int Id,
        string Key,
        string Name,
        string Description,
        string OwnerName,
        string OwnerAvatarToken,
        int TotalTasks,
        int BacklogCount,
        int TodoCount,
        int InProgressCount,
        int InReviewCount,
        int DoneCount)
    {
        public int CompletionPercent => TotalTasks == 0 ? 0 : (int)Math.Round(DoneCount * 100.0 / TotalTasks);
    }

    public sealed record RecentTaskVm(
        int Id,
        int ProjectId,
        string ProjectKey,
        string Title,
        TaskItemStatus Status,
        TaskPriority Priority,
        string? AssigneeName,
        string? AssigneeAvatarToken,
        int VoteCount,
        int CommentCount,
        IReadOnlyList<LabelChipPayload> Labels);
}
