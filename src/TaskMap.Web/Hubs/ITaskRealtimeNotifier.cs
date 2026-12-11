using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Hubs;

public interface ITaskRealtimeNotifier
{
    Task NotifyTaskCreatedAsync(
        TaskRealtimePayload payload,
        string actorUserId,
        CancellationToken ct = default);

    Task NotifyTaskStatusChangedAsync(
        int projectId,
        int taskId,
        string taskTitle,
        TaskItemStatus oldStatus,
        TaskItemStatus newStatus,
        string actorUserId,
        string actorName,
        string? notifyUserId,
        CancellationToken ct = default);

    Task NotifyTaskLabelsUpdatedAsync(
        int projectId,
        int taskId,
        IReadOnlyList<LabelChipPayload> labels,
        string actorName,
        CancellationToken ct = default);

    Task NotifyTaskUpdatedAsync(
        TaskRealtimePayload payload,
        string actorName,
        CancellationToken ct = default);

    Task NotifyTaskDeletedAsync(
        int projectId,
        int taskId,
        string actorName,
        CancellationToken ct = default);

    Task NotifyCommentAddedAsync(
        CommentRealtimePayload payload,
        string actorUserId,
        string? notifyUserId,
        CancellationToken ct = default);

    Task NotifyCommentDeletedAsync(
        int projectId,
        int taskId,
        int commentId,
        CancellationToken ct = default);
}
