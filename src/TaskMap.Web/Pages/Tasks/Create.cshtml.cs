using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Services;

namespace TaskMap.Web.Pages.Tasks;

[Authorize]
public sealed class CreateModel(TaskService taskService) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public IReadOnlyList<SelectListItem> ProjectOptions { get; private set; } = [];
    public IReadOnlyList<SelectListItem> AssigneeOptions { get; private set; } = [];
    public IReadOnlyList<Label> AvailableLabels { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int? projectId, CancellationToken ct)
    {
        await ApplyLookupsAsync(ct);

        if (projectId.HasValue && ProjectOptions.Any(p => p.Value == projectId.Value.ToString()))
        {
            Input.ProjectId = projectId.Value;
        }
        else if (ProjectOptions.Count > 0 && int.TryParse(ProjectOptions[0].Value, out var firstId))
        {
            Input.ProjectId = firstId;
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Input.StartDate = today;
        Input.DueDate = today.AddDays(7);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await ApplyLookupsAsync(ct);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return Challenge();
        }

        var result = await taskService.CreateAsync(
            new CreateTaskCommand(
                Input.ProjectId,
                Input.Title,
                Input.Description,
                Input.Status,
                Input.Priority,
                Input.StartDate,
                Input.DueDate,
                Input.AssigneeId,
                Position: null,
                Input.SelectedLabelIds),
            userId,
            ct);

        if (!result.Succeeded)
        {
            var key = result.ErrorTitle.Contains("assignee", StringComparison.OrdinalIgnoreCase)
                ? "Input.AssigneeId"
                : result.ErrorTitle.Contains("project", StringComparison.OrdinalIgnoreCase)
                    ? "Input.ProjectId"
                    : string.Empty;
            ModelState.AddModelError(key, result.ErrorMessage);
            return Page();
        }

        TempData["StatusMessage"] = $"Задача «{result.Value!.Title}» успешно создана.";
        return RedirectToPage("/Projects/Board", new { id = result.Value.ProjectId });
    }

    private async Task ApplyLookupsAsync(CancellationToken ct)
    {
        var lookups = await taskService.LoadFormLookupsAsync(includeProjects: true, ct);
        ProjectOptions = lookups.ProjectOptions;
        AssigneeOptions = lookups.AssigneeOptions;
        AvailableLabels = lookups.AvailableLabels;
    }

    public sealed class InputModel : IValidatableObject
    {
        [Required(ErrorMessage = "Выберите проект.")]
        [Display(Name = "Проект")]
        public int ProjectId { get; set; }

        [Required(ErrorMessage = "Введите название задачи.")]
        [StringLength(200, MinimumLength = 3, ErrorMessage = "Название задачи должно содержать от 3 до 200 символов.")]
        [Display(Name = "Название задачи")]
        public string Title { get; set; } = string.Empty;

        [StringLength(4000, ErrorMessage = "Описание не может превышать 4000 символов.")]
        [Display(Name = "Описание")]
        public string? Description { get; set; }

        [Display(Name = "Статус")]
        public TaskItemStatus Status { get; set; } = TaskItemStatus.Todo;

        [Display(Name = "Приоритет")]
        public TaskPriority Priority { get; set; } = TaskPriority.Medium;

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
