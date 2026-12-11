using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;
using TaskMap.Web.Security;
using TaskMap.Web.Services;

namespace TaskMap.Web.Pages.Tasks;

public sealed class DetailsModel(
    AppDbContext db,
    IAuthorizationService authorizationService,
    UserManager<AppUser> userManager,
    ITaskRealtimeNotifier realtimeNotifier,
    TaskService taskService) : PageModel
{
    public TaskItem TaskItem { get; private set; } = null!;
    public IReadOnlyList<Label> AllLabels { get; private set; } = [];
    public HashSet<int> AttachedLabelIds { get; private set; } = [];
    public IReadOnlyList<CommentVm> Comments { get; private set; } = [];
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }
    public bool CanChangeStatus { get; private set; }
    public bool HasVoted { get; private set; }
    public int VoteCount { get; private set; }
    public string? CurrentUserId { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        var task = await db.TaskItems
            .AsNoTracking()
            .Include(t => t.Project)
            .Include(t => t.CreatedBy)
            .Include(t => t.Assignee)
            .Include(t => t.TaskLabels)
                .ThenInclude(tl => tl.Label)
            .Include(t => t.Comments)
                .ThenInclude(c => c.Author)
            .Include(t => t.Votes)
            .AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (task is null)
        {
            return NotFound();
        }

        TaskItem = task;
        CurrentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        VoteCount = task.Votes.Count;
        HasVoted = !string.IsNullOrEmpty(CurrentUserId) && task.Votes.Any(v => v.UserId == CurrentUserId);
        AttachedLabelIds = task.TaskLabels.Select(tl => tl.LabelId).ToHashSet();

        AllLabels = await db.Labels
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .ToListAsync(ct);

        if (User.Identity?.IsAuthenticated == true)
        {
            CanEdit = (await authorizationService.AuthorizeAsync(User, task, TaskPolicies.CanEditTask)).Succeeded;
            CanDelete = (await authorizationService.AuthorizeAsync(User, task, TaskPolicies.CanDeleteTask)).Succeeded;
            CanChangeStatus = (await authorizationService.AuthorizeAsync(User, task, TaskPolicies.CanChangeTaskStatus)).Succeeded;
        }

        var commentVms = new List<CommentVm>();
        foreach (var comment in task.Comments.OrderBy(c => c.CreatedAt))
        {
            var canDeleteComment = User.Identity?.IsAuthenticated == true
                && (await authorizationService.AuthorizeAsync(User, comment, TaskPolicies.CanDeleteComment)).Succeeded;

            commentVms.Add(new CommentVm(
                Id: comment.Id,
                AuthorId: comment.AuthorId,
                AuthorName: comment.Author.FullName,
                AuthorAvatarToken: TaskUiHelpers.SafeAvatarToken(comment.Author.AvatarToken),
                Body: comment.Body,
                CreatedAt: comment.CreatedAt,
                CanDelete: canDeleteComment));
        }

        Comments = commentVms;
        return Page();
    }

    public async Task<IActionResult> OnPostChangeStatusAsync(int id, [FromBody] ChangeStatusRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || !Enum.TryParse<TaskItemStatus>(request.Status, ignoreCase: true, out var newStatus) || !Enum.IsDefined(newStatus))
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный статус задачи.");
        }

        var result = await taskService.ChangeStatusAsync(id, expectedProjectId: null, newStatus, position: null, User, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        return new JsonResult(new
        {
            taskId = id,
            status = newStatus.ToString(),
            statusLabel = TaskUiHelpers.StatusName(newStatus),
            statusModifier = TaskUiHelpers.StatusCssModifier(newStatus)
        });
    }

    public async Task<IActionResult> OnPostToggleVoteAsync(int id, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(userId))
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        var result = await taskService.ToggleVoteAsync(id, expectedProjectId: null, userId, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        return new JsonResult(new { taskId = id, voted = result.Value!.Voted, voteCount = result.Value.VoteCount });
    }

    public async Task<IActionResult> OnPostToggleLabelAsync(int id, [FromBody] ToggleLabelRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.LabelId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный идентификатор пометки.");
        }

        var result = await taskService.ToggleLabelAsync(id, expectedProjectId: null, request.LabelId, User, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        var safeLabels = result.Value!.Labels
            .Select(l => l with { ColorToken = TaskUiHelpers.SafeLabelColorToken(l.ColorToken) })
            .ToList();

        return new JsonResult(new { taskId = id, labelId = request.LabelId, attached = result.Value.Attached, labels = safeLabels });
    }

    public async Task<IActionResult> OnPostAddCommentAsync(int id, [FromBody] AddCommentRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        var body = (request?.Body ?? string.Empty).Trim();
        if (body.Length is < 1 or > 2000)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Комментарий должен содержать от 1 до 2000 символов.");
        }

        var task = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (task is null)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status404NotFound, "Задача не найдена.");
        }

        var author = await userManager.GetUserAsync(User);
        if (author is null)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        var comment = new TaskComment
        {
            TaskItemId = task.Id,
            AuthorId = author.Id,
            Body = body,
            CreatedAt = DateTime.UtcNow
        };

        db.TaskComments.Add(comment);
        task.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var payload = new CommentRealtimePayload(
            Id: comment.Id,
            ProjectId: task.ProjectId,
            TaskItemId: task.Id,
            AuthorId: author.Id,
            AuthorName: author.FullName,
            AuthorAvatarToken: TaskUiHelpers.SafeAvatarToken(author.AvatarToken),
            Body: comment.Body,
            CreatedAt: comment.CreatedAt);

        await realtimeNotifier.NotifyCommentAddedAsync(payload, author.Id, task.CreatedById, ct);

        return new JsonResult(new
        {
            comment = new
            {
                id = payload.Id,
                authorId = payload.AuthorId,
                authorName = payload.AuthorName,
                authorInitials = TaskUiHelpers.GetInitials(payload.AuthorName),
                authorAvatarToken = payload.AuthorAvatarToken,
                body = payload.Body,
                createdAt = payload.CreatedAt,
                createdAtText = TaskUiHelpers.FormatUtcDateTime(payload.CreatedAt),
                canDelete = true
            }
        });
    }

    public async Task<IActionResult> OnPostDeleteCommentAsync(int id, [FromBody] DeleteCommentRequest? request, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.CommentId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный идентификатор комментария.");
        }

        var comment = await db.TaskComments
            .Include(c => c.TaskItem)
            .FirstOrDefaultAsync(c => c.Id == request.CommentId && c.TaskItemId == id, ct);

        if (comment is null)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status404NotFound, "Комментарий не найден.");
        }

        var auth = await authorizationService.AuthorizeAsync(User, comment, TaskPolicies.CanDeleteComment);
        if (!auth.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status403Forbidden, "У вас нет прав на удаление этого комментария.");
        }

        var projectId = comment.TaskItem.ProjectId;
        db.TaskComments.Remove(comment);
        await db.SaveChangesAsync(ct);

        await realtimeNotifier.NotifyCommentDeletedAsync(projectId, id, request.CommentId, ct);
        return new JsonResult(new { commentId = request.CommentId, deleted = true });
    }

    public async Task<IActionResult> OnPostDeleteTaskAsync(int id, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        var result = await taskService.DeleteAsync(id, expectedProjectId: null, User, useResourcePolicy: true, ct);
        if (!result.Succeeded)
        {
            return TaskUiHelpers.ErrorJson(result.StatusCode, result.ErrorMessage);
        }

        return new JsonResult(new
        {
            taskId = id,
            deleted = true,
            redirectUrl = Url.Page("/Projects/Board", new { id = result.Value }) ?? "/"
        });
    }

    public sealed record ChangeStatusRequest(string Status);
    public sealed record ToggleLabelRequest(int LabelId);
    public sealed record AddCommentRequest(string Body);
    public sealed record DeleteCommentRequest(int CommentId);

    public sealed record CommentVm(
        int Id,
        string AuthorId,
        string AuthorName,
        string AuthorAvatarToken,
        string Body,
        DateTime CreatedAt,
        bool CanDelete);
}
