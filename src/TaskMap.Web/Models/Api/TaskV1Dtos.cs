using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Models.Api;

/// <summary>
/// Flat representation of a task returned by API v1 endpoints.
/// </summary>
/// <param name="Id">Unique task identifier.</param>
/// <param name="ProjectId">Identifier of the parent project.</param>
/// <param name="ProjectKey">Short project key (for example, CORE).</param>
/// <param name="Title">Short task title.</param>
/// <param name="Description">Detailed task description.</param>
/// <param name="Status">Current workflow status name.</param>
/// <param name="Priority">Current priority level name.</param>
/// <param name="DueDate">Optional target due date.</param>
/// <param name="CreatedById">Identifier of the user who created the task.</param>
/// <param name="CreatedByName">Display name of the task creator.</param>
/// <param name="LabelNames">Alphabetically sorted list of attached label names.</param>
/// <param name="CreatedAt">UTC timestamp when the task was created.</param>
/// <param name="UpdatedAt">UTC timestamp when the task was last updated.</param>
public sealed record TaskV1Dto(
    int Id,
    int ProjectId,
    string ProjectKey,
    string Title,
    string Description,
    string Status,
    string Priority,
    DateOnly? DueDate,
    string CreatedById,
    string CreatedByName,
    IReadOnlyList<string> LabelNames,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// Payload for creating a task through API v1.
/// </summary>
public sealed class CreateTaskV1Request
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
    /// Optional due date.
    /// </summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>
    /// Optional list of existing label identifiers to attach to the task.
    /// </summary>
    public List<int>? LabelIds { get; init; }
}

/// <summary>
/// Payload for updating an existing task through API v1.
/// </summary>
public sealed class UpdateTaskV1Request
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
    /// Updated optional due date.
    /// </summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>
    /// Optional replacement set of label identifiers. When omitted (null), existing labels are preserved.
    /// </summary>
    public List<int>? LabelIds { get; init; }
}
