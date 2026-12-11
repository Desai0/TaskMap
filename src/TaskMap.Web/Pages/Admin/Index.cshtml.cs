using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Security;

namespace TaskMap.Web.Pages.Admin;

[Authorize(Roles = Roles.Admin)]
public sealed class IndexModel(
    AppDbContext db,
    UserManager<AppUser> userManager) : PageModel
{
    public IReadOnlyList<AdminUserVm> Users { get; private set; } = [];
    public IReadOnlyList<ProjectRowVm> Projects { get; private set; } = [];
    public IReadOnlyList<Label> Labels { get; private set; } = [];
    public string CurrentAdminId { get; private set; } = string.Empty;

    [BindProperty]
    public CreateProjectInput NewProject { get; set; } = new();

    [BindProperty]
    public CreateLabelInput NewLabel { get; set; } = new();

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadDataAsync(ct);
    }

    public async Task<IActionResult> OnPostUpdateRoleAsync(string userId, string role, CancellationToken ct)
    {
        var isAjax = string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(userId) || !Roles.All.Contains(role))
        {
            return isAjax
                ? new JsonResult(new { error = "Указана недопустимая роль или пользователь." }) { StatusCode = StatusCodes.Status400BadRequest }
                : RedirectToPage();
        }

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser is null)
        {
            return isAjax
                ? new JsonResult(new { error = "Пользователь не найден." }) { StatusCode = StatusCodes.Status404NotFound }
                : RedirectToPage();
        }

        var currentRoles = await userManager.GetRolesAsync(targetUser);
        var currentAdminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isRemovingOwnAdmin = string.Equals(targetUser.Id, currentAdminId, StringComparison.Ordinal)
            && currentRoles.Contains(Roles.Admin)
            && !string.Equals(role, Roles.Admin, StringComparison.Ordinal);

        if (isRemovingOwnAdmin)
        {
            var admins = await userManager.GetUsersInRoleAsync(Roles.Admin);
            if (admins.Count <= 1)
            {
                const string msg = "Нельзя снять роль Admin у единственного администратора системы.";
                if (isAjax)
                {
                    return new JsonResult(new { error = msg }) { StatusCode = StatusCodes.Status400BadRequest };
                }

                TempData["StatusMessage"] = msg;
                return RedirectToPage();
            }
        }

        var rolesToRemove = currentRoles.Where(r => !string.Equals(r, role, StringComparison.Ordinal)).ToList();
        if (rolesToRemove.Count > 0)
        {
            await userManager.RemoveFromRolesAsync(targetUser, rolesToRemove);
        }

        if (!currentRoles.Contains(role))
        {
            await userManager.AddToRoleAsync(targetUser, role);
        }

        if (isAjax)
        {
            return new JsonResult(new
            {
                userId = targetUser.Id,
                fullName = targetUser.FullName,
                role,
                roleDisplay = TaskUiHelpers.RoleDisplayName(role)
            });
        }

        TempData["StatusMessage"] = $"Роль пользователя {targetUser.FullName} изменена на {role}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCreateProjectAsync(CancellationToken ct)
    {
        ModelState.Clear();
        if (!TryValidateModel(NewProject, nameof(NewProject)))
        {
            await LoadDataAsync(ct);
            return Page();
        }

        var key = NewProject.Key.Trim().ToUpperInvariant();
        var exists = await db.Projects.AnyAsync(p => p.Key == key, ct);
        if (exists)
        {
            ModelState.AddModelError("NewProject.Key", $"Проект с ключом «{key}» уже существует.");
            await LoadDataAsync(ct);
            return Page();
        }

        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(ownerId))
        {
            return Challenge();
        }

        db.Projects.Add(new Project
        {
            Key = key,
            Name = NewProject.Name.Trim(),
            Description = (NewProject.Description ?? string.Empty).Trim(),
            OwnerId = ownerId,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"Проект «{key} — {NewProject.Name.Trim()}» создан.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteProjectAsync(int projectId, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is not null)
        {
            db.Projects.Remove(project);
            await db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"Проект «{project.Key}» удалён.";
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCreateLabelAsync(CancellationToken ct)
    {
        ModelState.Clear();
        if (!TryValidateModel(NewLabel, nameof(NewLabel)))
        {
            await LoadDataAsync(ct);
            return Page();
        }

        var name = NewLabel.Name.Trim().ToLowerInvariant();
        var exists = await db.Labels.AnyAsync(l => l.Name.ToLower() == name, ct);
        if (exists)
        {
            ModelState.AddModelError("NewLabel.Name", $"Пометка «{name}» уже существует.");
            await LoadDataAsync(ct);
            return Page();
        }

        var colorToken = TaskUiHelpers.SafeLabelColorToken(NewLabel.ColorToken);
        db.Labels.Add(new Label
        {
            Name = name,
            ColorToken = colorToken,
            ColorHex = TaskUiHelpers.LabelColorHex(colorToken),
            Description = (NewLabel.Description ?? string.Empty).Trim()
        });

        await db.SaveChangesAsync(ct);
        TempData["StatusMessage"] = $"Пометка «{name}» создана.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteLabelAsync(int labelId, CancellationToken ct)
    {
        var label = await db.Labels.FirstOrDefaultAsync(l => l.Id == labelId, ct);
        if (label is not null)
        {
            db.Labels.Remove(label);
            await db.SaveChangesAsync(ct);
            TempData["StatusMessage"] = $"Пометка «{label.Name}» удалена.";
        }

        return RedirectToPage();
    }

    private async Task LoadDataAsync(CancellationToken ct)
    {
        CurrentAdminId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        var users = await db.Users
            .AsNoTracking()
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, Email = u.Email ?? u.UserName ?? string.Empty, u.JobTitle, u.AvatarToken })
            .ToListAsync(ct);

        var roleLookup = (await (from ur in db.UserRoles.AsNoTracking()
                                 join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                                 select new { ur.UserId, RoleName = r.Name ?? Roles.User })
                                .ToListAsync(ct))
            .GroupBy(x => x.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RoleName).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        Users = users.Select(u =>
        {
            var roles = roleLookup.GetValueOrDefault(u.Id);
            var primaryRole = roles?.Contains(Roles.Admin) == true
                ? Roles.Admin
                : roles?.Contains(Roles.Maintainer) == true
                    ? Roles.Maintainer
                    : Roles.User;

            return new AdminUserVm(
                u.Id,
                u.FullName,
                u.Email,
                u.JobTitle,
                TaskUiHelpers.SafeAvatarToken(u.AvatarToken),
                primaryRole);
        }).ToList();

        Projects = await db.Projects
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new ProjectRowVm(p.Id, p.Key, p.Name, p.Owner.FullName, p.Tasks.Count))
            .ToListAsync(ct);

        Labels = await db.Labels
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .ToListAsync(ct);
    }

    public sealed record AdminUserVm(
        string Id,
        string FullName,
        string Email,
        string? JobTitle,
        string AvatarToken,
        string Role);

    public sealed record ProjectRowVm(int Id, string Key, string Name, string OwnerName, int TaskCount);

    public sealed class CreateProjectInput
    {
        [Required(ErrorMessage = "Введите ключ проекта (например, MOBILE).")]
        [StringLength(16, MinimumLength = 2, ErrorMessage = "Ключ должен содержать от 2 до 16 символов.")]
        [RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Ключ может содержать только латинские буквы, цифры, «-» и «_».")]
        [Display(Name = "Ключ проекта")]
        public string Key { get; set; } = string.Empty;

        [Required(ErrorMessage = "Введите название проекта.")]
        [StringLength(120, MinimumLength = 2, ErrorMessage = "Название должно быть от 2 до 120 символов.")]
        [Display(Name = "Название проекта")]
        public string Name { get; set; } = string.Empty;

        [StringLength(1000, ErrorMessage = "Описание не может превышать 1000 символов.")]
        [Display(Name = "Описание")]
        public string? Description { get; set; }
    }

    public sealed class CreateLabelInput
    {
        [Required(ErrorMessage = "Введите название пометки.")]
        [StringLength(40, MinimumLength = 2, ErrorMessage = "Название пометки должно быть от 2 до 40 символов.")]
        [Display(Name = "Название пометки")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Выберите цвет.")]
        [Display(Name = "Цвет")]
        public string ColorToken { get; set; } = "blue";

        [StringLength(200, ErrorMessage = "Описание не может превышать 200 символов.")]
        [Display(Name = "Описание")]
        public string? Description { get; set; }
    }
}
