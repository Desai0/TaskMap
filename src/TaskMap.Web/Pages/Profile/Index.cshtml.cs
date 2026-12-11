using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Pages.Profile;

[Authorize]
public sealed class IndexModel(
    AppDbContext db,
    UserManager<AppUser> userManager) : PageModel
{
    [BindProperty]
    public ProfileInputModel Input { get; set; } = new();

    public string Email { get; private set; } = string.Empty;
    public IReadOnlyList<string> UserRoles { get; private set; } = [];
    public IReadOnlyList<TaskItem> MyCreatedTasks { get; private set; } = [];
    public IReadOnlyList<UserNotification> Notifications { get; private set; } = [];
    public int UnreadCount { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        Input = new ProfileInputModel
        {
            FullName = user.FullName,
            JobTitle = user.JobTitle,
            AvatarToken = TaskUiHelpers.SafeAvatarToken(user.AvatarToken)
        };

        await LoadUserActivityAsync(user, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        await LoadUserActivityAsync(user, ct);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        user.FullName = Input.FullName.Trim();
        user.JobTitle = string.IsNullOrWhiteSpace(Input.JobTitle) ? null : Input.JobTitle.Trim();
        user.AvatarToken = TaskUiHelpers.SafeAvatarToken(Input.AvatarToken);

        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return Page();
        }

        TempData["StatusMessage"] = "Профиль успешно обновлён.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostMarkNotificationReadAsync([FromBody] MarkReadRequest? request, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        if (request is null || request.NotificationId <= 0)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status400BadRequest, "Некорректный идентификатор уведомления.");
        }

        var notification = await db.UserNotifications
            .FirstOrDefaultAsync(n => n.Id == request.NotificationId && n.UserId == userId, ct);

        if (notification is null)
        {
            return TaskUiHelpers.ErrorJson(StatusCodes.Status404NotFound, "Уведомление не найдено.");
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            await db.SaveChangesAsync(ct);
        }

        var unreadCount = await db.UserNotifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
        return new JsonResult(new { notificationId = notification.Id, isRead = true, unreadCount });
    }

    public async Task<IActionResult> OnPostMarkAllReadAsync(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return TaskUiHelpers.UnauthorizedJson();
        }

        var markedCount = await db.UserNotifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);

        return new JsonResult(new { markedCount, unreadCount = 0 });
    }

    private async Task LoadUserActivityAsync(AppUser user, CancellationToken ct)
    {
        Email = user.Email ?? user.UserName ?? string.Empty;
        UserRoles = (await userManager.GetRolesAsync(user)).ToList();

        MyCreatedTasks = await db.TaskItems
            .AsNoTracking()
            .Where(t => t.CreatedById == user.Id)
            .Include(t => t.Project)
            .OrderByDescending(t => t.UpdatedAt)
            .Take(20)
            .ToListAsync(ct);

        Notifications = await db.UserNotifications
            .AsNoTracking()
            .Where(n => n.UserId == user.Id)
            .Include(n => n.Project)
            .OrderByDescending(n => n.CreatedAt)
            .Take(40)
            .ToListAsync(ct);

        UnreadCount = Notifications.Count(n => !n.IsRead);
    }

    public sealed record MarkReadRequest(int NotificationId);

    public sealed class ProfileInputModel
    {
        [Required(ErrorMessage = "Введите имя и фамилию.")]
        [StringLength(120, MinimumLength = 2, ErrorMessage = "Имя должно быть от 2 до 120 символов.")]
        [Display(Name = "Имя и фамилия")]
        public string FullName { get; set; } = string.Empty;

        [StringLength(80, ErrorMessage = "Должность не может превышать 80 символов.")]
        [Display(Name = "Должность")]
        public string? JobTitle { get; set; }

        [Required(ErrorMessage = "Выберите цвет аватара.")]
        [Display(Name = "Цвет аватара")]
        public string AvatarToken { get; set; } = "blue";
    }
}
