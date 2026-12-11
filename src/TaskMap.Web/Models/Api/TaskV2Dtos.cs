using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Models.Api;

/// <summary>
/// Label metadata attached to a task in API v2 responses.
/// </summary>
/// <param name="Id">Unique label identifier.</param>
/// <param name="Name">Label display name.</param>
/// <param name="ColorToken">CSS semantic color token.</param>
/// <param name="ColorHex">Hex color representation.</param>
public sealed record LabelSummaryDto(
    int Id,
    string Name,
    string ColorToken,
    string ColorHex);

/// <summary>
/// Schedule window and overdue indicator for a task in API v2.
/// </summary>
/// <param name="StartDate">Optional planned start date.</param>
/// <param name="DueDate">Optional planned due date.</param>
/// <param name="IsOverdue">True when the task has a due date in the past and is not completed.</param>
public sealed record TaskScheduleDto(
    DateOnly? StartDate,
    DateOnly? DueDate,
    bool IsOverdue);

/// <summary>
/// Engagement counts for a task in API v2.
/// </summary>
/// <param name="CommentsCount">Total number of comments on the task.</param>
/// <param name="VotesCount">Total number of upvotes on the task.</param>
public sealed record TaskMetricsDto(
    int CommentsCount,
    int VotesCount);

/// <summary>
/// Lightweight user representation embedded in API v2 responses.
/// </summary>
/// <param name="Id">Unique user identifier.</param>
/// <param name="FullName">Display name of the user.</param>
/// <param name="AvatarToken">CSS color token used for user avatar styling.</param>
public sealed record UserSummaryDto(
    string Id,
    string FullName,
    string AvatarToken);

/// <summary>
/// Enriched hierarchical representation of a task returned by API v2 endpoints.
/// </summary>
/// <param name="Id">Unique task identifier.</param>
/// <param name="ProjectId">Identifier of the parent project.</param>
/// <param name="ProjectKey">Short project key.</param>
/// <param name="ProjectName">Human-readable project name.</param>
/// <param name="Title">Short task title.</param>
/// <param name="Description">Detailed task description.</param>
/// <param name="Status">Current workflow status name.</param>
/// <param name="Priority">Current priority level name.</param>
/// <param name="Position">Zero-based ordering index within its Kanban status column.</param>
/// <param name="Schedule">Structured timeline dates and overdue state.</param>
/// <param name="Metrics">Comment and vote counts.</param>
/// <param name="CreatedBy">User who created the task.</param>
/// <param name="Assignee">Optional user currently assigned to the task.</param>
/// <param name="Labels">Rich label metadata attached to the task.</param>
/// <param name="CreatedAt">UTC timestamp when the task was created.</param>
/// <param name="UpdatedAt">UTC timestamp when the task was last updated.</param>
public sealed record TaskV2Dto(
    int Id,
    int ProjectId,
    string ProjectKey,
    string ProjectName,
    string Title,
    string Description,
    string Status,
    string Priority,
    int Position,
    TaskScheduleDto Schedule,
    TaskMetricsDto Metrics,
    UserSummaryDto CreatedBy,
    UserSummaryDto? Assignee,
    IReadOnlyList<LabelSummaryDto> Labels,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// Generic paginated envelope returned by API v2 collection endpoints.
/// </summary>
/// <typeparam name="T">Item DTO type.</typeparam>
/// <param name="Items">Items belonging to the requested page.</param>
/// <param name="TotalCount">Total number of matching items across all pages.</param>
/// <param name="Page">Current 1-based page number.</param>
/// <param name="PageSize">Maximum number of items returned per page.</param>
public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

/// <summary>
/// Payload for creating an enriched task through API v2, including schedule dates, assignee, and board position.
/// </summary>
public sealed class CreateTaskV2Request : IValidatableObject
{
    /// <summary>
    /// Identifier of the target project.
    /// </summary>
    [Required]
    [Range(1, int.MaxValue)]
    public int ProjectId { get; init; }

    /// <summary>
    /// Task title (3 to 200 characters).
    /// </summary>
    [Required]
    [StringLength(200, MinimumLength = 3)]
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Optional task description (up to 4000 characters).
    /// </summary>
    [StringLength(4000)]
    public string? Description { get; init; }

    /// <summary>
    /// Initial workflow status. Defaults to <see cref="TaskItemStatus.Todo"/>.
    /// </summary>
    [EnumDataType(typeof(TaskItemStatus))]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TaskItemStatus Status { get; init; } = TaskItemStatus.Todo;

    /// <summary>
    /// Priority level. Defaults to <see cref="TaskPriority.Medium"/>.
    /// </summary>
    [EnumDataType(typeof(TaskPriority))]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TaskPriority Priority { get; init; } = TaskPriority.Medium;

    /// <summary>
    /// Optional zero-based position within the Kanban column. Auto-assigned to the end when omitted.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int? Position { get; init; }

    /// <summary>
    /// Optional planned start date.
    /// </summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>
    /// Optional planned due date. Must be greater than or equal to <see cref="StartDate"/> when both are supplied.
    /// </summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>
    /// Optional identifier of the user assigned to the task.
    /// </summary>
    [StringLength(450)]
    public string? AssigneeId { get; init; }

    /// <summary>
    /// Optional list of existing label identifiers to attach to the task.
    /// </summary>
    public List<int>? LabelIds { get; init; }

    /// <summary>
    /// Validates cross-field schedule invariants.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate.HasValue && DueDate.HasValue && DueDate.Value < StartDate.Value)
        {
            yield return new ValidationResult(
                "DueDate must be greater than or equal to StartDate.",
                [nameof(DueDate), nameof(StartDate)]);
        }
    }
}

/// <summary>
/// Payload for updating an existing task through API v2, including schedule dates, assignee, and board position.
/// </summary>
public sealed class UpdateTaskV2Request : IValidatableObject
{
    /// <summary>
    /// Updated task title (3 to 200 characters).
    /// </summary>
    [Required]
    [StringLength(200, MinimumLength = 3)]
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Updated task description (up to 4000 characters).
    /// </summary>
    [StringLength(4000)]
    public string? Description { get; init; }

    /// <summary>
    /// Updated workflow status.
    /// </summary>
    [EnumDataType(typeof(TaskItemStatus))]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TaskItemStatus Status { get; init; }

    /// <summary>
    /// Updated priority level.
    /// </summary>
    [EnumDataType(typeof(TaskPriority))]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TaskPriority Priority { get; init; }

    /// <summary>
    /// Optional updated zero-based position within the Kanban column.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int? Position { get; init; }

    /// <summary>
    /// Updated optional planned start date.
    /// </summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>
    /// Updated optional planned due date. Must be greater than or equal to <see cref="StartDate"/> when both are supplied.
    /// </summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>
    /// Updated optional identifier of the user assigned to the task.
    /// </summary>
    [StringLength(450)]
    public string? AssigneeId { get; init; }

    /// <summary>
    /// Optional replacement set of label identifiers. When omitted (null), existing labels are preserved.
    /// </summary>
    public List<int>? LabelIds { get; init; }

    /// <summary>
    /// Validates cross-field schedule invariants.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate.HasValue && DueDate.HasValue && DueDate.Value < StartDate.Value)
        {
            yield return new ValidationResult(
                "DueDate must be greater than or equal to StartDate.",
                [nameof(DueDate), nameof(StartDate)]);
        }
    }
}
