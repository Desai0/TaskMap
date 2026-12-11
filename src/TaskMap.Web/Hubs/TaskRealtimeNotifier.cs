using Microsoft.AspNetCore.SignalR;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Hubs;

public sealed class TaskRealtimeNotifier(
    IHubContext<ProjectBoardHub> hubContext,
    AppDbContext db) : ITaskRealtimeNotifier
{
    public Task NotifyTaskCreatedAsync(
        TaskRealtimePayload payload,
        string actorUserId,
        CancellationToken ct = default)
    {
        return hubContext.Clients
            .Group(ProjectBoardHub.ProjectGroup(payload.ProjectId))
            .SendAsync("TaskCreated", payload, ct);
    }

    public async Task NotifyTaskStatusChangedAsync(
        int projectId,
        int taskId,
        string taskTitle,
        TaskItemStatus oldStatus,
        TaskItemStatus newStatus,
        string actorUserId,
        string actorName,
        string? notifyUserId,
        CancellationToken ct = default)
    {
        var eventPayload = new
        {
            projectId,
            taskId,
            taskTitle,
            oldStatus,
            newStatus,
            actorUserId,
            actorName,
            changedAt = DateTime.UtcNow
        };

        await hubContext.Clients
            .Groups([ProjectBoardHub.ProjectGroup(projectId), ProjectBoardHub.TaskGroup(taskId)])
            .SendAsync("TaskStatusChanged", eventPayload, ct);

        if (!string.IsNullOrWhiteSpace(notifyUserId)
            && !string.Equals(notifyUserId, actorUserId, StringComparison.Ordinal))
        {
            var message = $"{actorName} переместил(а) задачу «{taskTitle}» из {oldStatus} в {newStatus}.";
            await PersistAndSendPersonalNotificationAsync(
                notifyUserId,
                projectId,
                taskId,
                "TaskStatusChanged",
                message,
                ct);
        }
    }

    public Task NotifyTaskLabelsUpdatedAsync(
        int projectId,
        int taskId,
        IReadOnlyList<LabelChipPayload> labels,
        string actorName,
        CancellationToken ct = default)
    {
        var eventPayload = new
        {
            projectId,
            taskId,
            labels,
            actorName
        };

        return hubContext.Clients
            .Groups([ProjectBoardHub.ProjectGroup(projectId), ProjectBoardHub.TaskGroup(taskId)])
            .SendAsync("TaskLabelsUpdated", eventPayload, ct);
    }

    public Task NotifyTaskUpdatedAsync(
        TaskRealtimePayload payload,
        string actorName,
        CancellationToken ct = default)
    {
        var eventPayload = new
        {
            task = payload,
            actorName
        };

        return hubContext.Clients
            .Groups([ProjectBoardHub.ProjectGroup(payload.ProjectId), ProjectBoardHub.TaskGroup(payload.Id)])
            .SendAsync("TaskUpdated", eventPayload, ct);
    }

    public Task NotifyTaskDeletedAsync(
        int projectId,
        int taskId,
        string actorName,
        CancellationToken ct = default)
    {
        var eventPayload = new
        {
            projectId,
            taskId,
            actorName
        };

        return hubContext.Clients
            .Groups([ProjectBoardHub.ProjectGroup(projectId), ProjectBoardHub.TaskGroup(taskId)])
            .SendAsync("TaskDeleted", eventPayload, ct);
    }

    public async Task NotifyCommentAddedAsync(
        CommentRealtimePayload payload,
        string actorUserId,
        string? notifyUserId,
        CancellationToken ct = default)
    {
        await hubContext.Clients
            .Groups([ProjectBoardHub.TaskGroup(payload.TaskItemId), ProjectBoardHub.ProjectGroup(payload.ProjectId)])
            .SendAsync("CommentAdded", payload, ct);

        if (!string.IsNullOrWhiteSpace(notifyUserId)
            && !string.Equals(notifyUserId, actorUserId, StringComparison.Ordinal))
        {
            var message = $"{payload.AuthorName} оставил(а) комментарий к задаче #{payload.TaskItemId}.";
            await PersistAndSendPersonalNotificationAsync(
                notifyUserId,
                payload.ProjectId,
                payload.TaskItemId,
                "CommentAdded",
                message,
                ct);
        }
    }

    public Task NotifyCommentDeletedAsync(
        int projectId,
        int taskId,
        int commentId,
        CancellationToken ct = default)
    {
        var eventPayload = new
        {
            projectId,
            taskId,
            commentId
        };

        return hubContext.Clients
            .Groups([ProjectBoardHub.TaskGroup(taskId), ProjectBoardHub.ProjectGroup(projectId)])
            .SendAsync("CommentDeleted", eventPayload, ct);
    }

    private async Task PersistAndSendPersonalNotificationAsync(
        string recipientUserId,
        int? projectId,
        int? taskItemId,
        string eventType,
        string message,
        CancellationToken ct)
    {
        var notification = new UserNotification
        {
            UserId = recipientUserId,
            ProjectId = projectId,
            TaskItemId = taskItemId,
            EventType = eventType,
            Message = message.Length > 500 ? message[..500] : message,
            IsRead = false,
            CreatedAt = DateTime.UtcNow
        };

        db.UserNotifications.Add(notification);
        await db.SaveChangesAsync(ct);

        var payload = new PersonalNotificationPayload(
            notification.Id,
            notification.ProjectId,
            notification.TaskItemId,
            notification.EventType,
            notification.Message,
            notification.IsRead,
            notification.CreatedAt);

        await hubContext.Clients
            .Group(ProjectBoardHub.UserGroup(recipientUserId))
            .SendAsync("PersonalNotification", payload, ct);
    }
}
