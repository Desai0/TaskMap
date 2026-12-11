using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Models.Api;
using TaskMap.Web.Services;

namespace TaskMap.Web.Controllers.Api;

/// <summary>
/// Version 2 REST API for managing tasks with enriched schedule, metrics, user summaries, label metadata, and pagination.
/// </summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/v2/tasks")]
[Produces("application/json")]
[ApiExplorerSettings(GroupName = "v2")]
public sealed class TasksV2Controller(
    AppDbContext db,
    TaskService taskService) : ControllerBase
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    /// <summary>
    /// Returns a paginated list of enriched tasks visible to the authenticated user (all tasks for Admin, own tasks for other roles).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResponse<TaskV2Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResponse<TaskV2Dto>>> GetAll(
        [FromQuery] int? projectId,
        [FromQuery] TaskItemStatus? status,
        [FromQuery] TaskPriority? priority,
        [FromQuery] int? labelId,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        var (userId, isAdmin) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var filteredQuery = db.TaskItems
            .AsNoTracking()
            .ApplyScopeAndFilters(userId, isAdmin, projectId, status, priority, search, labelId);

        var totalCount = await filteredQuery.CountAsync(ct);

        var tasks = await filteredQuery
            .WithFullIncludes()
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .ToListAsync(ct);

        var items = tasks.Select(TaskApiMapper.ToV2Dto).ToArray();
        return Ok(new PagedResponse<TaskV2Dto>(items, totalCount, normalizedPage, normalizedPageSize));
    }

    /// <summary>
    /// Returns a single enriched task by identifier if it exists and is accessible to the authenticated user.
    /// </summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(TaskV2Dto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskV2Dto>> GetById(int id, CancellationToken ct)
    {
        var (userId, isAdmin) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var task = await db.TaskItems
            .AsNoTracking()
            .WithFullIncludes()
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (task is null)
        {
            return Problem(title: "Task not found", detail: $"Task with ID {id} was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!TaskApiMapper.CanAccessTask(task, userId, isAdmin))
        {
            return Problem(title: "Forbidden", detail: "You do not have permission to access this task.", statusCode: StatusCodes.Status403Forbidden);
        }

        return Ok(TaskApiMapper.ToV2Dto(task));
    }

    /// <summary>
    /// Creates a new enriched task owned by the authenticated user and broadcasts a SignalR creation event.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TaskV2Dto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<TaskV2Dto>> Create([FromBody] CreateTaskV2Request request, CancellationToken ct)
    {
        var (userId, _) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var result = await taskService.CreateAsync(
            new CreateTaskCommand(
                request.ProjectId,
                request.Title,
                request.Description,
                request.Status,
                request.Priority,
                request.StartDate,
                request.DueDate,
                request.AssigneeId,
                request.Position,
                request.LabelIds),
            userId,
            ct);

        if (!result.Succeeded)
        {
            return Problem(title: result.ErrorTitle, detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, TaskApiMapper.ToV2Dto(result.Value));
    }

    /// <summary>
    /// Updates an existing task with v2 fields if the caller is the task owner or an Admin, broadcasting SignalR updates.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(TaskV2Dto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskV2Dto>> Update(int id, [FromBody] UpdateTaskV2Request request, CancellationToken ct)
    {
        var (userId, _) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var result = await taskService.UpdateAsync(
            id,
            new UpdateTaskCommand(
                request.Title,
                request.Description,
                request.Status,
                request.Priority,
                request.StartDate,
                request.DueDate,
                request.AssigneeId,
                request.Position,
                request.LabelIds,
                UpdateSchedule: true,
                UpdateAssignee: true),
            User,
            useResourcePolicy: false,
            ct);

        if (!result.Succeeded)
        {
            return Problem(title: result.ErrorTitle, detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return Ok(TaskApiMapper.ToV2Dto(result.Value!));
    }

    /// <summary>
    /// Permanently deletes a task if the caller is the task owner or an Admin and broadcasts a deletion event.
    /// </summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var (userId, _) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var result = await taskService.DeleteAsync(id, expectedProjectId: null, User, useResourcePolicy: false, ct);
        if (!result.Succeeded)
        {
            return Problem(title: result.ErrorTitle, detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return NoContent();
    }
}
