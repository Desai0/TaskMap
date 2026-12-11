using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Pages;

public static class TaskUiHelpers
{
    public static readonly IReadOnlyList<TaskItemStatus> OrderedStatuses =
    [
        TaskItemStatus.Backlog,
        TaskItemStatus.Todo,
        TaskItemStatus.InProgress,
        TaskItemStatus.InReview,
        TaskItemStatus.Done
    ];

    public static readonly IReadOnlyList<TaskPriority> OrderedPriorities =
    [
        TaskPriority.Low,
        TaskPriority.Medium,
        TaskPriority.High,
        TaskPriority.Critical
    ];

    public static readonly IReadOnlyDictionary<string, string> LabelColorPalette = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["red"] = "#dc2626",
        ["blue"] = "#2563eb",
        ["green"] = "#16a34a",
        ["amber"] = "#d97706",
        ["purple"] = "#7c3aed",
        ["teal"] = "#0d9488",
        ["slate"] = "#475569"
    };

    public static readonly IReadOnlyList<(string Token, string Label)> AvatarPalette =
    [
        ("blue", "Синий"),
        ("emerald", "Изумрудный"),
        ("violet", "Фиолетовый"),
        ("amber", "Янтарный"),
        ("rose", "Розовый"),
        ("slate", "Графитовый")
    ];

    public static readonly IReadOnlyList<(string Token, string Label)> LabelPaletteOptions =
    [
        ("red", "Красный"),
        ("blue", "Синий"),
        ("green", "Зелёный"),
        ("amber", "Янтарный"),
        ("purple", "Фиолетовый"),
        ("teal", "Бирюзовый"),
        ("slate", "Графитовый")
    ];

    public static string StatusName(TaskItemStatus status) => status switch
    {
        TaskItemStatus.Backlog => "Бэклог",
        TaskItemStatus.Todo => "К выполнению",
        TaskItemStatus.InProgress => "В работе",
        TaskItemStatus.InReview => "На ревью",
        TaskItemStatus.Done => "Готово",
        _ => status.ToString()
    };

    public static string StatusCssModifier(TaskItemStatus status) => status switch
    {
        TaskItemStatus.Backlog => "backlog",
        TaskItemStatus.Todo => "todo",
        TaskItemStatus.InProgress => "inprogress",
        TaskItemStatus.InReview => "inreview",
        TaskItemStatus.Done => "done",
        _ => "backlog"
    };

    public static string PriorityName(TaskPriority priority) => priority switch
    {
        TaskPriority.Low => "Низкий",
        TaskPriority.Medium => "Средний",
        TaskPriority.High => "Высокий",
        TaskPriority.Critical => "Критический",
        _ => priority.ToString()
    };

    public static string PriorityCssModifier(TaskPriority priority) => priority switch
    {
        TaskPriority.Low => "low",
        TaskPriority.Medium => "medium",
        TaskPriority.High => "high",
        TaskPriority.Critical => "critical",
        _ => "medium"
    };

    public static string SafeLabelColorToken(string? token) =>
        !string.IsNullOrWhiteSpace(token) && LabelColorPalette.ContainsKey(token)
            ? token.ToLowerInvariant()
            : "slate";

    public static string LabelColorHex(string? token) =>
        LabelColorPalette.TryGetValue(SafeLabelColorToken(token), out var hex) ? hex : "#475569";

    public static string SafeAvatarToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return "blue";
        }

        foreach (var (allowed, _) in AvatarPalette)
        {
            if (string.Equals(allowed, token, StringComparison.OrdinalIgnoreCase))
            {
                return allowed;
            }
        }

        return "blue";
    }

    public static string GetInitials(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "??";
        }

        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1)
        {
            return parts[0].Length >= 2
                ? parts[0][..2].ToUpper(CultureInfo.CurrentCulture)
                : parts[0].ToUpper(CultureInfo.CurrentCulture);
        }

        return $"{char.ToUpper(parts[0][0], CultureInfo.CurrentCulture)}{char.ToUpper(parts[1][0], CultureInfo.CurrentCulture)}";
    }

    public static string RoleDisplayName(string? role) => role switch
    {
        "Admin" => "Администратор",
        "Maintainer" => "Координатор",
        "User" => "Участник",
        _ => "Участник"
    };

    public static string NotificationTypeName(string? eventType) => eventType switch
    {
        "CommentAdded" => "Комментарий",
        "TaskStatusChanged" => "Смена статуса",
        _ => "Событие"
    };

    public static string FormatUtcDateTime(DateTime dt) =>
        dt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDate(DateOnly? date) =>
        date.HasValue ? date.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "—";

    public static JsonResult ErrorJson(int statusCode, string message) =>
        new(new { error = message }) { StatusCode = statusCode };

    public static JsonResult UnauthorizedJson() =>
        ErrorJson(StatusCodes.Status401Unauthorized, "Для выполнения этого действия необходимо войти в систему.");
}
