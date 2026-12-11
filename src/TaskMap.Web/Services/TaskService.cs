using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;
using TaskMap.Web.Security;

namespace TaskMap.Web.Services;

public sealed class TaskService(
    AppDbContext db,
    IAuthorizationService authorizationService,
    ITaskRealtimeNotifier realtimeNotifier)
{
    public async Task<TaskOpResult<TaskItem>> CreateAsync(
        CreateTaskCommand cmd,
        string actorUserId,
        CancellationToken ct = default)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == cmd.ProjectId, ct))
        {
            return TaskOpResult<TaskItem>.BadRequest(
                "Invalid project",
                $"Project with ID {cmd.ProjectId} does not exist.");
        }

        var assigneeId = string.IsNullOrWhiteSpace(cmd.AssigneeId) ? null : cmd.AssigneeId.Trim();
        if (assigneeId is not null && !await db.Users.AnyAsync(u => u.Id == assigneeId, ct))
        {
            return TaskOpResult<TaskItem>.BadRequest(
                "Invalid assignee",
                $"User with ID '{assigneeId}' does not exist.");
        }

        var (distinctLabelIds, missingLabelIds) = await ValidateLabelIdsAsync(cmd.LabelIds, ct);
        if (missingLabelIds.Count > 0)
        {
            return TaskOpResult<TaskItem>.BadRequest(
                "Invalid labels",
                $"Unknown label ID(s): {string.Join(", ", missingLabelIds)}.");
        }

        var now = DateTime.UtcNow;
        var position = cmd.Position ?? await GetNextPositionAsync(cmd.ProjectId, cmd.Status, ct);

        var task = new TaskItem
        {
            ProjectId = cmd.ProjectId,
            Title = cmd.Title.Trim(),
            Description = cmd.Description?.Trim() ?? string.Empty,
            Status = cmd.Status,
            Priority = cmd.Priority,
            Position = position,
            StartDate = cmd.StartDate,
            DueDate = cmd.DueDate,
            CreatedById = actorUserId,
            AssigneeId = assigneeId,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var labelId in distinctLabelIds)
        {
            task.TaskLabels.Add(new TaskLabel
            {
                LabelId = labelId,
                AssignedAt = now
            });
        }

        db.TaskItems.Add(task);
        await db.SaveChangesAsync(ct);

        var created = await LoadTaskWithDetailsAsync(task.Id, ct);
        await realtimeNotifier.NotifyTaskCreatedAsync(ToRealtimePayload(created), actorUserId, ct);
        return TaskOpResult<TaskItem>.Ok(created);
    }

    public async Task<TaskOpResult<TaskItem>> UpdateAsync(
        int taskId,
        UpdateTaskCommand cmd,
        ClaimsPrincipal user,
        bool useResourcePolicy,
        CancellationToken ct = default)
    {
        var task = await db.TaskItems
            .Include(t => t.TaskLabels)
            .FirstOrDefaultAsync(t => t.Id == taskId, ct);

        if (task is null)
        {
            return TaskOpResult<TaskItem>.NotFound(
                "Task not found",
                $"Task with ID {taskId} was not found.");
        }

        var (userId, actorName) = await ResolveActorAsync(user, ct);
        if (string.IsNullOrEmpty(userId))
        {
            return TaskOpResult<TaskItem>.Forbidden("Forbidden", "Authentication required.");
        }

        if (!await CanPerformTaskOperationAsync(task, user, userId, TaskPolicies.CanEditTask, useResourcePolicy))
        {
            return TaskOpResult<TaskItem>.Forbidden(
                "Forbidden",
                "You do not have permission to update this task.");
        }

        var assigneeId = cmd.UpdateAssignee
            ? (string.IsNullOrWhiteSpace(cmd.AssigneeId) ? null : cmd.AssigneeId.Trim())
            : task.AssigneeId;

        if (cmd.UpdateAssignee && assigneeId is not null && !await db.Users.AnyAsync(u => u.Id == assigneeId, ct))
        {
            return TaskOpResult<TaskItem>.BadRequest(
                "Invalid assignee",
                $"User with ID '{assigneeId}' does not exist.");
        }

        List<int>? distinctLabelIds = null;
        if (cmd.LabelIds is not null)
        {
            var (validatedIds, missingLabelIds) = await ValidateLabelIdsAsync(cmd.LabelIds, ct);
            if (missingLabelIds.Count > 0)
            {
                return TaskOpResult<TaskItem>.BadRequest(
                    "Invalid labels",
                    $"Unknown label ID(s): {string.Join(", ", missingLabelIds)}.");
            }

            distinctLabelIds = validatedIds;
        }

        var now = DateTime.UtcNow;
        var oldStatus = task.Status;

        task.Title = cmd.Title.Trim();
        task.Description = cmd.Description?.Trim() ?? string.Empty;
        task.Status = cmd.Status;
        task.Priority = cmd.Priority;
        if (cmd.Position.HasValue)
        {
            task.Position = cmd.Position.Value;
        }

        if (cmd.UpdateSchedule)
        {
            task.StartDate = cmd.StartDate;
        }

        task.DueDate = cmd.DueDate;
        task.AssigneeId = assigneeId;
        task.UpdatedAt = now;

        if (distinctLabelIds is not null)
        {
            SyncTaskLabels(task, distinctLabelIds, now);
        }

        await db.SaveChangesAsync(ct);

        var updated = await LoadTaskWithDetailsAsync(taskId, ct);

        if (oldStatus != updated.Status)
        {
            var notifyUserId = ResolveStatusNotificationRecipient(updated, userId);
            await realtimeNotifier.NotifyTaskStatusChangedAsync(
                updated.ProjectId,
                updated.Id,
                updated.Title,
                oldStatus,
                updated.Status,
                userId,
                actorName,
                notifyUserId,
                ct);
        }

        await realtimeNotifier.NotifyTaskUpdatedAsync(ToRealtimePayload(updated), actorName, ct);
        return TaskOpResult<TaskItem>.Ok(updated);
    }

    public async Task<TaskOpResult<int>> DeleteAsync(
        int taskId,
        int? expectedProjectId,
        ClaimsPrincipal user,
        bool useResourcePolicy,
        CancellationToken ct = default)
    {
        var task = await db.TaskItems.FirstOrDefaultAsync(
            t => t.Id == taskId && (!expectedProjectId.HasValue || t.ProjectId == expectedProjectId.Value),
            ct);

        if (task is null)
        {
            return TaskOpResult<int>.NotFound(
                "Task not found",
                $"Task with ID {taskId} was not found.");
        }

        var (userId, actorName) = await ResolveActorAsync(user, ct);
        if (string.IsNullOrEmpty(userId)
            || !await CanPerformTaskOperationAsync(task, user, userId, TaskPolicies.CanDeleteTask, useResourcePolicy))
        {
            return TaskOpResult<int>.Forbidden(
                "Forbidden",
                "У вас нет прав на удаление этой задачи.");
        }

        var projectId = task.ProjectId;
        db.TaskItems.Remove(task);
        await db.SaveChangesAsync(ct);

        await realtimeNotifier.NotifyTaskDeletedAsync(projectId, taskId, actorName, ct);
        return TaskOpResult<int>.Ok(projectId);
    }

    public async Task<TaskOpResult<ChangeStatusResult>> ChangeStatusAsync(
        int taskId,
        int? expectedProjectId,
        TaskItemStatus targetStatus,
        int? position,
        ClaimsPrincipal user,
        CancellationToken ct = default)
    {
        var task = await db.TaskItems.FirstOrDefaultAsync(
            t => t.Id == taskId && (!expectedProjectId.HasValue || t.ProjectId == expectedProjectId.Value),
            ct);

        if (task is null)
        {
            return TaskOpResult<ChangeStatusResult>.NotFound(
                "Task not found",
                "Задача не найдена.");
        }

        var auth = await authorizationService.AuthorizeAsync(user, task, TaskPolicies.CanChangeTaskStatus);
        if (!auth.Succeeded)
        {
            return TaskOpResult<ChangeStatusResult>.Forbidden(
                "Forbidden",
                "У вас нет прав на изменение статуса этой задачи.");
        }

        var oldStatus = task.Status;
        task.Status = targetStatus;
        if (position.HasValue && position.Value >= 0)
        {
            task.Position = position.Value;
        }

        task.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (oldStatus != targetStatus)
        {
            var (actorId, actorName) = await ResolveActorAsync(user, ct);
            await realtimeNotifier.NotifyTaskStatusChangedAsync(
                task.ProjectId,
                task.Id,
                task.Title,
                oldStatus,
                targetStatus,
                actorId,
                actorName,
                ResolveStatusNotificationRecipient(task, actorId),
                ct);
        }

        return TaskOpResult<ChangeStatusResult>.Ok(new ChangeStatusResult(oldStatus, targetStatus, task.Position));
    }

    public async Task<TaskOpResult<ToggleVoteResult>> ToggleVoteAsync(
        int taskId,
        int? expectedProjectId,
        string userId,
        CancellationToken ct = default)
    {
        var taskExists = await db.TaskItems.AnyAsync(
            t => t.Id == taskId && (!expectedProjectId.HasValue || t.ProjectId == expectedProjectId.Value),
            ct);

        if (!taskExists)
        {
            return TaskOpResult<ToggleVoteResult>.NotFound("Task not found", "Задача не найдена.");
        }

        var existing = await db.TaskVotes
            .FirstOrDefaultAsync(v => v.TaskItemId == taskId && v.UserId == userId, ct);

        bool voted;
        if (existing is not null)
        {
            db.TaskVotes.Remove(existing);
            voted = false;
        }
        else
        {
            db.TaskVotes.Add(new TaskVote
            {
                TaskItemId = taskId,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            });
            voted = true;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            voted = await db.TaskVotes.AnyAsync(v => v.TaskItemId == taskId && v.UserId == userId, ct);
        }

        var voteCount = await db.TaskVotes.CountAsync(v => v.TaskItemId == taskId, ct);
        return TaskOpResult<ToggleVoteResult>.Ok(new ToggleVoteResult(voted, voteCount));
    }

    public async Task<TaskOpResult<ToggleLabelResult>> ToggleLabelAsync(
        int taskId,
        int? expectedProjectId,
        int labelId,
        ClaimsPrincipal user,
        CancellationToken ct = default)
    {
        var task = await db.TaskItems
            .Include(t => t.TaskLabels)
            .FirstOrDefaultAsync(
                t => t.Id == taskId && (!expectedProjectId.HasValue || t.ProjectId == expectedProjectId.Value),
                ct);

        if (task is null)
        {
            return TaskOpResult<ToggleLabelResult>.NotFound("Task not found", "Задача не найдена.");
        }

        var auth = await authorizationService.AuthorizeAsync(user, task, TaskPolicies.CanChangeTaskStatus);
        if (!auth.Succeeded)
        {
            return TaskOpResult<ToggleLabelResult>.Forbidden(
                "Forbidden",
                "У вас нет прав на изменение пометок этой задачи.");
        }

        var labelExists = await db.Labels.AsNoTracking().AnyAsync(l => l.Id == labelId, ct);
        if (!labelExists)
        {
            return TaskOpResult<ToggleLabelResult>.NotFound("Label not found", "Пометка не найдена.");
        }

        var existing = task.TaskLabels.FirstOrDefault(tl => tl.LabelId == labelId);
        bool attached;
        if (existing is not null)
        {
            db.TaskLabels.Remove(existing);
            attached = false;
        }
        else
        {
            db.TaskLabels.Add(new TaskLabel
            {
                TaskItemId = task.Id,
                LabelId = labelId,
                AssignedAt = DateTime.UtcNow
            });
            attached = true;
        }

        task.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var updatedLabels = await db.TaskLabels
            .AsNoTracking()
            .Where(tl => tl.TaskItemId == task.Id)
            .OrderBy(tl => tl.Label.Name)
            .Select(tl => new LabelChipPayload(
                tl.Label.Id,
                tl.Label.Name,
                tl.Label.ColorToken,
                tl.Label.ColorHex))
            .ToListAsync(ct);

        var (_, actorName) = await ResolveActorAsync(user, ct);
        await realtimeNotifier.NotifyTaskLabelsUpdatedAsync(task.ProjectId, task.Id, updatedLabels, actorName, ct);
        return TaskOpResult<ToggleLabelResult>.Ok(new ToggleLabelResult(attached, updatedLabels));
    }

    public async Task<TaskFormLookups> LoadFormLookupsAsync(bool includeProjects, CancellationToken ct = default)
    {
        IReadOnlyList<SelectListItem> projects = includeProjects
            ? await db.Projects
                .AsNoTracking()
                .OrderBy(p => p.Key)
                .Select(p => new SelectListItem($"{p.Key} — {p.Name}", p.Id.ToString()))
                .ToListAsync(ct)
            : [];

        var users = await db.Users
            .AsNoTracking()
            .OrderBy(u => u.FullName)
            .Select(u => new SelectListItem(
                string.IsNullOrWhiteSpace(u.JobTitle) ? u.FullName : $"{u.FullName} ({u.JobTitle})",
                u.Id))
            .ToListAsync(ct);

        IReadOnlyList<SelectListItem> assignees = [new SelectListItem("— Без исполнителя —", string.Empty), .. users];

        var labels = await db.Labels
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .ToListAsync(ct);

        return new TaskFormLookups(projects, assignees, labels);
    }

    public async Task<(string UserId, string FullName)> ResolveActorAsync(
        ClaimsPrincipal user,
        CancellationToken ct = default)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? string.Empty;

        var fullName = user.FindFirstValue(ClaimTypes.Name);
        if ((string.IsNullOrWhiteSpace(fullName) || fullName.Contains('@', StringComparison.Ordinal))
            && !string.IsNullOrEmpty(userId))
        {
            fullName = await db.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(ct);
        }

        return (userId, string.IsNullOrWhiteSpace(fullName) ? "Участник" : fullName);
    }

    public static TaskRealtimePayload ToRealtimePayload(TaskItem task)
    {
        var labels = task.TaskLabels
            .Where(tl => tl.Label is not null)
            .OrderBy(tl => tl.Label.Name, StringComparer.OrdinalIgnoreCase)
            .Select(tl => new LabelChipPayload(
                tl.Label.Id,
                tl.Label.Name,
                tl.Label.ColorToken,
                tl.Label.ColorHex))
            .ToArray();

        return new TaskRealtimePayload(
            task.Id,
            task.ProjectId,
            task.Title,
            task.Status,
            task.Priority,
            task.Position,
            task.StartDate,
            task.DueDate,
            task.CreatedById,
            task.CreatedBy?.FullName ?? "Участник",
            task.AssigneeId,
            task.Assignee?.FullName,
            task.Assignee?.AvatarToken,
            task.Comments.Count,
            task.Votes.Count,
            labels,
            task.UpdatedAt);
    }

    private async Task<TaskItem> LoadTaskWithDetailsAsync(int taskId, CancellationToken ct)
    {
        return await db.TaskItems
            .AsNoTracking()
            .Include(t => t.Project)
            .Include(t => t.CreatedBy)
            .Include(t => t.Assignee)
            .Include(t => t.TaskLabels)
                .ThenInclude(tl => tl.Label)
            .Include(t => t.Comments)
            .Include(t => t.Votes)
            .AsSplitQuery()
            .FirstAsync(t => t.Id == taskId, ct);
    }

    private async Task<bool> CanPerformTaskOperationAsync(
        TaskItem task,
        ClaimsPrincipal user,
        string userId,
        string policyName,
        bool useResourcePolicy)
    {
        if (useResourcePolicy)
        {
            return (await authorizationService.AuthorizeAsync(user, task, policyName)).Succeeded;
        }

        return user.IsInRole(Roles.Admin)
            || string.Equals(task.CreatedById, userId, StringComparison.Ordinal);
    }

    private async Task<(List<int> DistinctIds, List<int> MissingIds)> ValidateLabelIdsAsync(
        IEnumerable<int>? labelIds,
        CancellationToken ct)
    {
        if (labelIds is null)
        {
            return ([], []);
        }

        var distinctIds = labelIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return (distinctIds, []);
        }

        var existingIds = await db.Labels
            .Where(l => distinctIds.Contains(l.Id))
            .Select(l => l.Id)
            .ToListAsync(ct);

        var existingSet = existingIds.ToHashSet();
        var missingIds = distinctIds.Where(id => !existingSet.Contains(id)).ToList();
        return (distinctIds, missingIds);
    }

    private async Task<int> GetNextPositionAsync(int projectId, TaskItemStatus status, CancellationToken ct)
    {
        var maxPosition = await db.TaskItems
            .Where(t => t.ProjectId == projectId && t.Status == status)
            .Select(t => (int?)t.Position)
            .MaxAsync(ct);

        return (maxPosition ?? -1) + 1;
    }

    private void SyncTaskLabels(TaskItem task, IReadOnlyCollection<int> distinctLabelIds, DateTime assignedAtUtc)
    {
        var desiredSet = distinctLabelIds.ToHashSet();
        var toRemove = task.TaskLabels.Where(tl => !desiredSet.Contains(tl.LabelId)).ToList();
        if (toRemove.Count > 0)
        {
            db.TaskLabels.RemoveRange(toRemove);
        }

        var existingSet = task.TaskLabels.Select(tl => tl.LabelId).ToHashSet();
        foreach (var labelId in distinctLabelIds)
        {
            if (!existingSet.Contains(labelId))
            {
                task.TaskLabels.Add(new TaskLabel
                {
                    TaskItemId = task.Id,
                    LabelId = labelId,
                    AssignedAt = assignedAtUtc
                });
            }
        }
    }

    private static string? ResolveStatusNotificationRecipient(TaskItem task, string actorUserId)
    {
        if (!string.IsNullOrWhiteSpace(task.AssigneeId)
            && !string.Equals(task.AssigneeId, actorUserId, StringComparison.Ordinal))
        {
            return task.AssigneeId;
        }

        return task.CreatedById;
    }
}

public sealed record CreateTaskCommand(
    int ProjectId,
    string Title,
    string? Description,
    TaskItemStatus Status,
    TaskPriority Priority,
    DateOnly? StartDate,
    DateOnly? DueDate,
    string? AssigneeId,
    int? Position,
    IEnumerable<int>? LabelIds);

public sealed record UpdateTaskCommand(
    string Title,
    string? Description,
    TaskItemStatus Status,
    TaskPriority Priority,
    DateOnly? StartDate,
    DateOnly? DueDate,
    string? AssigneeId,
    int? Position,
    IEnumerable<int>? LabelIds,
    bool UpdateSchedule,
    bool UpdateAssignee);

public sealed record ChangeStatusResult(TaskItemStatus OldStatus, TaskItemStatus NewStatus, int Position);
public sealed record ToggleVoteResult(bool Voted, int VoteCount);
public sealed record ToggleLabelResult(bool Attached, IReadOnlyList<LabelChipPayload> Labels);
public sealed record TaskFormLookups(
    IReadOnlyList<SelectListItem> ProjectOptions,
    IReadOnlyList<SelectListItem> AssigneeOptions,
    IReadOnlyList<Label> AvailableLabels);

public sealed record TaskOpResult<T>(
    bool Succeeded,
    int StatusCode,
    string ErrorTitle,
    string ErrorMessage,
    T? Value)
{
    public static TaskOpResult<T> Ok(T value) =>
        new(true, StatusCodes.Status200OK, string.Empty, string.Empty, value);

    public static TaskOpResult<T> BadRequest(string title, string message) =>
        new(false, StatusCodes.Status400BadRequest, title, message, default);

    public static TaskOpResult<T> NotFound(string title, string message) =>
        new(false, StatusCodes.Status404NotFound, title, message, default);

    public static TaskOpResult<T> Forbidden(string title, string message) =>
        new(false, StatusCodes.Status403Forbidden, title, message, default);
}
