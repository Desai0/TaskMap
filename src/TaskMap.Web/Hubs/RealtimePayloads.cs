using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Hubs;

public sealed record OnlineUserDto(string UserId, string FullName);

public sealed record LabelChipPayload(int Id, string Name, string ColorToken, string ColorHex);

public sealed record TaskRealtimePayload(
    int Id,
    int ProjectId,
    string Title,
    TaskItemStatus Status,
    TaskPriority Priority,
    int Position,
    DateOnly? StartDate,
    DateOnly? DueDate,
    string CreatedById,
    string CreatedByName,
    string? AssigneeId,
    string? AssigneeName,
    string? AssigneeAvatarToken,
    int CommentCount,
    int VoteCount,
    IReadOnlyList<LabelChipPayload> Labels,
    DateTime UpdatedAt);

public sealed record CommentRealtimePayload(
    int Id,
    int ProjectId,
    int TaskItemId,
    string AuthorId,
    string AuthorName,
    string AuthorAvatarToken,
    string Body,
    DateTime CreatedAt);

public sealed record PersonalNotificationPayload(
    int Id,
    int? ProjectId,
    int? TaskItemId,
    string EventType,
    string Message,
    bool IsRead,
    DateTime CreatedAt);
