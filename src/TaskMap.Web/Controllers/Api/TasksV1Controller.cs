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
/// Version 1 REST API for managing tasks using a flat task DTO contract.
/// </summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/v1/tasks")]
[Produces("application/json")]
[ApiExplorerSettings(GroupName = "v1")]
public sealed class TasksV1Controller(
    AppDbContext db,
    TaskService taskService) : ControllerBase
{
    /// <summary>
    /// Returns tasks visible to the authenticated user (all tasks for Admin, own tasks for other roles).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TaskV1Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<TaskV1Dto>>> GetAll(
        [FromQuery] int? projectId,
        [FromQuery] TaskItemStatus? status,
        [FromQuery] TaskPriority? priority,
        [FromQuery] string? search,
        CancellationToken ct)
    {
        var (userId, isAdmin) = TaskApiMapper.GetCallerContext(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var tasks = await db.TaskItems
            .AsNoTracking()
            .WithFullIncludes()
            .ApplyScopeAndFilters(userId, isAdmin, projectId, status, priority, search)
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct);

        return Ok(tasks.Select(TaskApiMapper.ToV1Dto).ToArray());
    }

    /// <summary>
    /// Returns a single task by identifier if it exists and is accessible to the authenticated user.
    /// </summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(TaskV1Dto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskV1Dto>> GetById(int id, CancellationToken ct)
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

        return Ok(TaskApiMapper.ToV1Dto(task));
    }

    /// <summary>
    /// Creates a new task owned by the authenticated user and broadcasts a SignalR creation event.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(TaskV1Dto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<TaskV1Dto>> Create([FromBody] CreateTaskV1Request request, CancellationToken ct)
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
                StartDate: null,
                request.DueDate,
                AssigneeId: null,
                Position: null,
                request.LabelIds),
            userId,
            ct);

        if (!result.Succeeded)
        {
            return Problem(title: result.ErrorTitle, detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, TaskApiMapper.ToV1Dto(result.Value));
    }

    /// <summary>
    /// Updates an existing task if the caller is the task owner or an Admin, broadcasting SignalR updates.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(TaskV1Dto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskV1Dto>> Update(int id, [FromBody] UpdateTaskV1Request request, CancellationToken ct)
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
                StartDate: null,
                request.DueDate,
                AssigneeId: null,
                Position: null,
                request.LabelIds,
                UpdateSchedule: false,
                UpdateAssignee: false),
            User,
            useResourcePolicy: false,
            ct);

        if (!result.Succeeded)
        {
            return Problem(title: result.ErrorTitle, detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return Ok(TaskApiMapper.ToV1Dto(result.Value!));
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
