using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Security;

namespace TaskMap.Web.Models.Api;

/// <summary>
/// Shared query composition, authorization, and DTO mapping helpers for Task API v1 and v2.
/// </summary>
public static class TaskApiMapper
{
    /// <summary>
    /// Includes all navigation properties required for API v1/v2 DTO projection and SignalR payloads.
    /// </summary>
    public static IQueryable<TaskItem> WithFullIncludes(this IQueryable<TaskItem> query)
    {
        return query
            .Include(t => t.Project)
            .Include(t => t.CreatedBy)
            .Include(t => t.Assignee)
            .Include(t => t.TaskLabels)
                .ThenInclude(tl => tl.Label)
            .Include(t => t.Comments)
            .Include(t => t.Votes)
            .AsSplitQuery();
    }

    /// <summary>
    /// Applies user ownership scoping (unless the caller is an Admin) and optional query filters.
    /// </summary>
    public static IQueryable<TaskItem> ApplyScopeAndFilters(
        this IQueryable<TaskItem> query,
        string userId,
        bool isAdmin,
        int? projectId,
        TaskItemStatus? status,
        TaskPriority? priority,
        string? search,
        int? labelId = null)
    {
        if (!isAdmin)
        {
            query = query.Where(t => t.CreatedById == userId);
        }

        if (projectId.HasValue)
        {
            query = query.Where(t => t.ProjectId == projectId.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(t => t.Status == status.Value);
        }

        if (priority.HasValue)
        {
            query = query.Where(t => t.Priority == priority.Value);
        }

        if (labelId.HasValue)
        {
            query = query.Where(t => t.TaskLabels.Any(tl => tl.LabelId == labelId.Value));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t =>
                t.Title.ToLower().Contains(term) ||
                t.Description.ToLower().Contains(term));
        }

        return query;
    }

    /// <summary>
    /// Extracts caller identity metadata strictly from JWT claims.
    /// </summary>
    public static (string? UserId, bool IsAdmin) GetCallerContext(ClaimsPrincipal user) =>
        (user.FindFirstValue(ClaimTypes.NameIdentifier), user.IsInRole(Roles.Admin));

    /// <summary>
    /// Checks whether the caller is allowed to read or mutate the target task.
    /// </summary>
    public static bool CanAccessTask(TaskItem task, string userId, bool isAdmin) =>
        isAdmin || string.Equals(task.CreatedById, userId, StringComparison.Ordinal);

    /// <summary>
    /// Maps a fully loaded <see cref="TaskItem"/> entity to the flat API v1 DTO.
    /// </summary>
    public static TaskV1Dto ToV1Dto(TaskItem task)
    {
        var labelNames = task.TaskLabels
            .Where(tl => tl.Label is not null)
            .OrderBy(tl => tl.Label.Name, StringComparer.OrdinalIgnoreCase)
            .Select(tl => tl.Label.Name)
            .ToArray();

        return new TaskV1Dto(
            task.Id,
            task.ProjectId,
            task.Project.Key,
            task.Title,
            task.Description,
            task.Status.ToString(),
            task.Priority.ToString(),
            task.DueDate,
            task.CreatedById,
            task.CreatedBy.FullName,
            labelNames,
            task.CreatedAt,
            task.UpdatedAt);
    }

    /// <summary>
    /// Maps a fully loaded <see cref="TaskItem"/> entity to the enriched API v2 DTO.
    /// </summary>
    public static TaskV2Dto ToV2Dto(TaskItem task)
    {
        var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        var isOverdue = task.DueDate.HasValue
            && task.Status != TaskItemStatus.Done
            && task.DueDate.Value < todayUtc;

        var schedule = new TaskScheduleDto(task.StartDate, task.DueDate, isOverdue);
        var metrics = new TaskMetricsDto(task.Comments.Count, task.Votes.Count);
        var createdBy = new UserSummaryDto(
            task.CreatedBy.Id,
            task.CreatedBy.FullName,
            task.CreatedBy.AvatarToken);

        UserSummaryDto? assignee = task.Assignee is null
            ? null
            : new UserSummaryDto(
                task.Assignee.Id,
                task.Assignee.FullName,
                task.Assignee.AvatarToken);

        var labels = task.TaskLabels
            .Where(tl => tl.Label is not null)
            .OrderBy(tl => tl.Label.Name, StringComparer.OrdinalIgnoreCase)
            .Select(tl => new LabelSummaryDto(
                tl.Label.Id,
                tl.Label.Name,
                tl.Label.ColorToken,
                tl.Label.ColorHex))
            .ToArray();

        return new TaskV2Dto(
            task.Id,
            task.ProjectId,
            task.Project.Key,
            task.Project.Name,
            task.Title,
            task.Description,
            task.Status.ToString(),
            task.Priority.ToString(),
            task.Position,
            schedule,
            metrics,
            createdBy,
            assignee,
            labels,
            task.CreatedAt,
            task.UpdatedAt);
    }
}
