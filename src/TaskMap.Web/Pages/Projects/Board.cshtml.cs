using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;
using TaskMap.Web.Security;
using TaskMap.Web.Services;

namespace TaskMap.Web.Pages.Projects;

public sealed class BoardModel(
    AppDbContext db,
    IAuthorizationService authorizationService,
    IOnlinePresenceTracker presenceTracker,
    TaskService taskService) : PageModel
{
    public Project Project { get; private set; } = null!;
    public IReadOnlyList<TaskCardVm> Tasks { get; private set; } = [];
    public IReadOnlyDictionary<TaskItemStatus, IReadOnlyList<TaskCardVm>> TasksByStatus { get; private set; }
        = new Dictionary<TaskItemStatus, IReadOnlyList<TaskCardVm>>();
    public IReadOnlyList<Label> AllLabels { get; private set; } = [];
    public IReadOnlyList<OnlineUserDto> InitialOnlineUsers { get; private set; } = [];
    public RoadmapVm Roadmap { get; private set; } = null!;

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Priority { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? LabelId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? View { get; set; }

    public bool IsRoadmapDefault => string.Equals(View, "roadmap", StringComparison.OrdinalIgnoreCase);

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        var project = await db.Projects
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (project is null)
        {
            return NotFound();
        }

        Project = project;
        InitialOnlineUsers = presenceTracker.GetOnlineUsersForProject(id);

        AllLabels = await db.Labels
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .ToListAsync(ct);

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAuthenticated = User.Identity?.IsAuthenticated == true;

        var rawTasks = await db.TaskItems
            .AsNoTracking()
            .Where(t => t.ProjectId == id)
            .OrderBy(t => t.Position)
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.Id)
            .Select(t => new
            {
                t.Id,
                t.ProjectId,
                t.Title,
                t.Status,
                t.Priority,
                t.Position,
                t.StartDate,
                t.DueDate,
                t.CreatedById,
                CreatedByName = t.CreatedBy.FullName,
                t.AssigneeId,
                AssigneeName = t.Assignee != null ? t.Assignee.FullName : null,
                AssigneeAvatarToken = t.Assignee != null ? t.Assignee.AvatarToken : null,
                CommentCount = t.Comments.Count,
                VoteCount = t.Votes.Count,
                HasVoted = !string.IsNullOrEmpty(currentUserId) && t.Votes.Any(v => v.UserId == currentUserId),
                Labels = t.TaskLabels
                    .OrderBy(tl => tl.Label.Name)
                    .Select(tl => new LabelChipPayload(
                        tl.Label.Id,
                        tl.Label.Name,
                        tl.Label.ColorToken,
                        tl.Label.ColorHex))
                    .ToList()
            })
            .ToListAsync(ct);

        var cards = new List<TaskCardVm>(rawTasks.Count);
        foreach (var t in rawTasks)
        {
            var resource = new TaskItem
            {
                Id = t.Id,
                ProjectId = t.ProjectId,
                CreatedById = t.CreatedById,
                AssigneeId = t.AssigneeId
            };

            var canEdit = isAuthenticated
                && (await authorizationService.AuthorizeAsync(User, resource, TaskPolicies.CanEditTask)).Succeeded;
            var canDelete = isAuthenticated
                && (await authorizationService.AuthorizeAsync(User, resource, TaskPolicies.CanDeleteTask)).Succeeded;
            var canChangeStatus = isAuthenticated
                && (await authorizationService.AuthorizeAsync(User, resource, TaskPolicies.CanChangeTaskStatus)).Succeeded;

            var safeLabels = t.Labels
                .Select(l => l with { ColorToken = TaskUiHelpers.SafeLabelColorToken(l.ColorToken) })
                .ToList();

            cards.Add(new TaskCardVm(
                Id: t.Id,
                ProjectId: t.ProjectId,
                Title: t.Title,
                Status: t.Status,
                Priority: t.Priority,
                Position: t.Position,
                StartDate: t.StartDate,
                DueDate: t.DueDate,
                CreatedByName: t.CreatedByName,
                AssigneeName: t.AssigneeName,
                AssigneeAvatarToken: t.AssigneeAvatarToken is null ? null : TaskUiHelpers.SafeAvatarToken(t.AssigneeAvatarToken),
                CommentCount: t.CommentCount,
                VoteCount: t.VoteCount,
                HasVoted: t.HasVoted,
                Labels: safeLabels,
                CanEdit: canEdit,
                CanDelete: canDelete,
                CanChangeStatus: canChangeStatus));
        }

        Tasks = cards;
        TasksByStatus = TaskUiHelpers.OrderedStatuses
            .ToDictionary(s => s, s => (IReadOnlyList<TaskCardVm>)cards.Where(c => c.Status == s).ToList());

        Roadmap = BuildRoadmap(cards);
        return Page();
    }

    public async Task<IActionResult> OnPostMoveTaskAsync(int id, [FromBody] MoveTaskRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null
            || request.TaskId <= 0
            || !Enum.TryParse<TaskItemStatus>(request.Status, ignoreCase: true, out var targetStatus)
            || !Enum.IsDefined(targetStatus))
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректные параметры перемещения задачи.");
        }

        var result = await taskService.ChangeStatusAsync(request.TaskId, id, targetStatus, request.Position, User, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        var value = result.Value!;
        return new JsonResult(new
        {
            taskId = request.TaskId,
            oldStatus = value.OldStatus.ToString(),
            newStatus = value.NewStatus.ToString(),
            statusLabel = TaskUiHelpers.StatusName(value.NewStatus),
            statusModifier = TaskUiHelpers.StatusCssModifier(value.NewStatus),
            position = value.Position
        });
    }

    public async Task<IActionResult> OnPostToggleVoteAsync(int id, [FromBody] TaskActionRequest? request, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(userId))
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.TaskId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный идентификатор задачи.");
        }

        var result = await taskService.ToggleVoteAsync(request.TaskId, id, userId, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        return new JsonResult(new
        {
            taskId = request.TaskId,
            voted = result.Value!.Voted,
            voteCount = result.Value.VoteCount
        });
    }

    public async Task<IActionResult> OnPostToggleLabelAsync(int id, [FromBody] ToggleLabelRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.TaskId <= 0 || request.LabelId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректные параметры пометки.");
        }

        var result = await taskService.ToggleLabelAsync(request.TaskId, id, request.LabelId, User, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        var safeLabels = result.Value!.Labels
            .Select(l => l with { ColorToken = TaskUiHelpers.SafeLabelColorToken(l.ColorToken) })
            .ToList();

        return new JsonResult(new
        {
            taskId = request.TaskId,
            labelId = request.LabelId,
            attached = result.Value.Attached,
            labels = safeLabels
        });
    }

    public async Task<IActionResult> OnPostDeleteTaskAsync(int id, [FromBody] TaskActionRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.TaskId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный идентификатор задачи.");
        }

        var result = await taskService.DeleteAsync(request.TaskId, id, User, useResourcePolicy: true, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        return new JsonResult(new { taskId = request.TaskId, deleted = true });
    }

    private static RoadmapVm BuildRoadmap(IReadOnlyList<TaskCardVm> tasks)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var minDate = today.AddDays(-14);
        var maxDate = today.AddDays(21);

        foreach (var task in tasks)
        {
            if (task.StartDate.HasValue && task.StartDate.Value.AddDays(-3) < minDate)
            {
                minDate = task.StartDate.Value.AddDays(-3);
            }

            if (task.DueDate.HasValue && task.DueDate.Value.AddDays(3) > maxDate)
            {
                maxDate = task.DueDate.Value.AddDays(3);
            }
        }

        var totalDays = Math.Max(14, maxDate.DayNumber - minDate.DayNumber);
        var ticks = new List<RoadmapTickVm>();
        const int tickCount = 6;
        for (var i = 0; i <= tickCount; i++)
        {
            var offsetDays = (int)Math.Round(totalDays * (i / (double)tickCount));
            var tickDate = minDate.AddDays(offsetDays);
            var pct = Math.Clamp(offsetDays * 100.0 / totalDays, 0, 100);
            ticks.Add(new RoadmapTickVm(
                tickDate.ToString("dd.MM", CultureInfo.InvariantCulture),
                pct.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        var todayPct = Math.Clamp((today.DayNumber - minDate.DayNumber) * 100.0 / totalDays, 0, 100);
        var bars = tasks
            .OrderByDescending(t => t.Priority)
            .ThenBy(t => t.StartDate ?? t.DueDate ?? today)
            .Select(task =>
            {
                var start = task.StartDate ?? task.DueDate?.AddDays(-4) ?? today;
                var end = task.DueDate ?? start.AddDays(5);
                if (end < start)
                {
                    end = start;
                }

                var startPct = Math.Clamp((start.DayNumber - minDate.DayNumber) * 100.0 / totalDays, 0, 96);
                var spanDays = Math.Max(1, end.DayNumber - start.DayNumber + 1);
                var widthPct = Math.Clamp(spanDays * 100.0 / totalDays, 4, 100 - startPct);
                var isOverdue = task.DueDate.HasValue && task.DueDate.Value < today && task.Status != TaskItemStatus.Done;

                return new RoadmapBarVm(
                    Task: task,
                    StartPct: startPct.ToString("0.##", CultureInfo.InvariantCulture),
                    WidthPct: widthPct.ToString("0.##", CultureInfo.InvariantCulture),
                    IsOverdue: isOverdue);
            })
            .ToList();

        return new RoadmapVm(
            RangeStartIso: minDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RangeEndIso: maxDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TodayPct: todayPct.ToString("0.##", CultureInfo.InvariantCulture),
            Ticks: ticks,
            Bars: bars);
    }

    public sealed record MoveTaskRequest(int TaskId, string Status, int? Position);
    public sealed record TaskActionRequest(int TaskId);
    public sealed record ToggleLabelRequest(int TaskId, int LabelId);

    public sealed record TaskCardVm(
        int Id,
        int ProjectId,
        string Title,
        TaskItemStatus Status,
        TaskPriority Priority,
        int Position,
        DateOnly? StartDate,
        DateOnly? DueDate,
        string CreatedByName,
        string? AssigneeName,
        string? AssigneeAvatarToken,
        int CommentCount,
        int VoteCount,
        bool HasVoted,
        IReadOnlyList<LabelChipPayload> Labels,
        bool CanEdit,
        bool CanDelete,
        bool CanChangeStatus);

    public sealed record RoadmapTickVm(string Label, string LeftPct);
    public sealed record RoadmapBarVm(TaskCardVm Task, string StartPct, string WidthPct, bool IsOverdue);
    public sealed record RoadmapVm(
        string RangeStartIso,
        string RangeEndIso,
        string TodayPct,
        IReadOnlyList<RoadmapTickVm> Ticks,
        IReadOnlyList<RoadmapBarVm> Bars);
}
