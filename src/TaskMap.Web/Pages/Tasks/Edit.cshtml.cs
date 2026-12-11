using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Security;
using TaskMap.Web.Services;

namespace TaskMap.Web.Pages.Tasks;

[Authorize]
public sealed class EditModel(
    AppDbContext db,
    IAuthorizationService authorizationService,
    TaskService taskService) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public int TaskId { get; private set; }
    public int ProjectId { get; private set; }
    public string ProjectName { get; private set; } = string.Empty;
    public IReadOnlyList<SelectListItem> AssigneeOptions { get; private set; } = [];
    public IReadOnlyList<Label> AvailableLabels { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken ct)
    {
        var task = await db.TaskItems
            .AsNoTracking()
            .Include(t => t.Project)
            .Include(t => t.TaskLabels)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (task is null)
        {
            return NotFound();
        }

        if (!(await authorizationService.AuthorizeAsync(User, task, TaskPolicies.CanEditTask)).Succeeded)
        {
            return Forbid();
        }

        TaskId = task.Id;
        ProjectId = task.ProjectId;
        ProjectName = $"{task.Project.Key} — {task.Project.Name}";

        Input = new InputModel
        {
            Title = task.Title,
            Description = task.Description,
            Status = task.Status,
            Priority = task.Priority,
            StartDate = task.StartDate,
            DueDate = task.DueDate,
            AssigneeId = task.AssigneeId,
            SelectedLabelIds = task.TaskLabels.Select(tl => tl.LabelId).ToList()
        };

        await ApplyLookupsAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, CancellationToken ct)
    {
        var taskMeta = await db.TaskItems
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new { t.Id, t.ProjectId, ProjectKey = t.Project.Key, ProjectName = t.Project.Name, t.CreatedById, t.AssigneeId })
            .FirstOrDefaultAsync(ct);

        if (taskMeta is null)
        {
            return NotFound();
        }

        var authCheck = new TaskItem
        {
            Id = taskMeta.Id,
            ProjectId = taskMeta.ProjectId,
            CreatedById = taskMeta.CreatedById,
            AssigneeId = taskMeta.AssigneeId
        };

        if (!(await authorizationService.AuthorizeAsync(User, authCheck, TaskPolicies.CanEditTask)).Succeeded)
        {
            return Forbid();
        }

        TaskId = taskMeta.Id;
        ProjectId = taskMeta.ProjectId;
        ProjectName = $"{taskMeta.ProjectKey} — {taskMeta.ProjectName}";
        await ApplyLookupsAsync(ct);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await taskService.UpdateAsync(
            id,
            new UpdateTaskCommand(
                Input.Title,
                Input.Description,
                Input.Status,
                Input.Priority,
                Input.StartDate,
                Input.DueDate,
                Input.AssigneeId,
                Position: null,
                Input.SelectedLabelIds,
                UpdateSchedule: true,
                UpdateAssignee: true),
            User,
            useResourcePolicy: true,
            ct);

        if (!result.Succeeded)
        {
            if (result.StatusCode == StatusCodes.Status403Forbidden)
            {
                return Forbid();
            }

            if (result.StatusCode == StatusCodes.Status404NotFound)
            {
                return NotFound();
            }

            var key = result.ErrorTitle.Contains("assignee", StringComparison.OrdinalIgnoreCase)
                ? "Input.AssigneeId"
                : string.Empty;
            ModelState.AddModelError(key, result.ErrorMessage);
            return Page();
        }

        TempData["StatusMessage"] = "Изменения задачи сохранены.";
        return RedirectToPage("/Tasks/Details", new { id });
    }

    private async Task ApplyLookupsAsync(CancellationToken ct)
    {
        var lookups = await taskService.LoadFormLookupsAsync(includeProjects: false, ct);
        AssigneeOptions = lookups.AssigneeOptions;
        AvailableLabels = lookups.AvailableLabels;
    }

    public sealed class InputModel : IValidatableObject
    {
        [Required(ErrorMessage = "Введите название задачи.")]
        [StringLength(200, MinimumLength = 3, ErrorMessage = "Название задачи должно содержать от 3 до 200 символов.")]
        [Display(Name = "Название задачи")]
        public string Title { get; set; } = string.Empty;

        [StringLength(4000, ErrorMessage = "Описание не может превышать 4000 символов.")]
        [Display(Name = "Описание")]
        public string? Description { get; set; }

        [Display(Name = "Статус")]
        public TaskItemStatus Status { get; set; }

        [Display(Name = "Приоритет")]
        public TaskPriority Priority { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Дата начала")]
        public DateOnly? StartDate { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Срок выполнения")]
        public DateOnly? DueDate { get; set; }

        [Display(Name = "Исполнитель")]
        public string? AssigneeId { get; set; }

        public List<int> SelectedLabelIds { get; set; } = [];

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (StartDate.HasValue && DueDate.HasValue && DueDate.Value < StartDate.Value)
            {
                yield return new ValidationResult(
                    "Срок выполнения не может быть раньше даты начала.",
                    [nameof(DueDate)]);
            }
        }
    }
}
