using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Security;

namespace TaskMap.Web.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var db = services.GetRequiredService<AppDbContext>();

        await SeedRolesAsync(roleManager);

        var users = new Dictionary<string, AppUser>(StringComparer.OrdinalIgnoreCase)
        {
            ["admin"] = await EnsureUserAsync(userManager, "admin@taskmap.local", "Admin123!", "Анна Администратор", "Platform Admin", "violet", Roles.Admin),
            ["maintainer"] = await EnsureUserAsync(userManager, "maintainer@taskmap.local", "Maint123!", "Максим Координатор", "Tech Lead", "emerald", Roles.Maintainer),
            ["alice"] = await EnsureUserAsync(userManager, "alice@taskmap.local", "User123!", "Алиса Разработчик", "Backend Engineer", "blue", Roles.User),
            ["bob"] = await EnsureUserAsync(userManager, "bob@taskmap.local", "User123!", "Борис Инженер", "Frontend Engineer", "amber", Roles.User)
        };

        var projects = await SeedProjectsAsync(db, users["admin"], users["maintainer"]);
        var labels = await SeedLabelsAsync(db);

        if (await db.TaskItems.AnyAsync())
        {
            return;
        }

        var tasks = await SeedTasksAsync(db, projects, users);
        await SeedRelationsAsync(db, projects, tasks, labels, users);
    }

    private static async Task SeedRolesAsync(RoleManager<IdentityRole> roleManager)
    {
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Failed to create role '{role}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
                }
            }
        }
    }

    private static async Task<AppUser> EnsureUserAsync(
        UserManager<AppUser> userManager,
        string email,
        string password,
        string fullName,
        string jobTitle,
        string avatarToken,
        string role)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName,
                JobTitle = jobTitle,
                AvatarToken = avatarToken,
                CreatedAt = DateTime.UtcNow.AddDays(-30)
            };

            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException($"Failed to create seed user '{email}': {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException($"Failed to assign role '{role}' to '{email}': {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
            }
        }

        return user;
    }

    private static async Task<Dictionary<string, Project>> SeedProjectsAsync(AppDbContext db, AppUser admin, AppUser maintainer)
    {
        var now = DateTime.UtcNow;
        var definitions = new (string Key, string Name, string Desc, string OwnerId, int AgeDays)[]
        {
            ("CORE", "Platform Core", "Ядро платформы TaskMap: аутентификация, права доступа, EF Core и REST API.", admin.Id, -28),
            ("WEB", "Web Experience", "Интерактивная Kanban-доска, Roadmap-таймлайн, фильтры и real-time UX.", maintainer.Id, -24),
            ("OPS", "Cloud & Reliability", "Наблюдаемость, безопасность HTTP-заголовков, резервное копирование и CI/CD.", admin.Id, -20)
        };

        var existingKeys = await db.Projects.Select(p => p.Key).ToHashSetAsync(StringComparer.OrdinalIgnoreCase);
        var toAdd = definitions
            .Where(d => !existingKeys.Contains(d.Key))
            .Select(d => new Project { Key = d.Key, Name = d.Name, Description = d.Desc, OwnerId = d.OwnerId, CreatedAt = now.AddDays(d.AgeDays) })
            .ToList();

        if (toAdd.Count > 0)
        {
            db.Projects.AddRange(toAdd);
            await db.SaveChangesAsync();
        }

        return await db.Projects.ToDictionaryAsync(p => p.Key, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<Dictionary<string, Label>> SeedLabelsAsync(AppDbContext db)
    {
        var definitions = new (string Name, string Token, string Hex, string Desc)[]
        {
            ("bug", "red", "#dc2626", "Дефект или регрессия в работе системы"),
            ("feature", "blue", "#2563eb", "Новая функциональность продукта"),
            ("security", "purple", "#7c3aed", "Безопасность, авторизация и защита данных"),
            ("ux", "teal", "#0d9488", "Улучшение интерфейса и пользовательского опыта"),
            ("backend", "slate", "#475569", "Серверная логика, БД и API"),
            ("urgent", "amber", "#d97706", "Требует приоритетного выполнения")
        };

        var existingNames = await db.Labels.Select(l => l.Name).ToHashSetAsync(StringComparer.OrdinalIgnoreCase);
        var toAdd = definitions
            .Where(d => !existingNames.Contains(d.Name))
            .Select(d => new Label { Name = d.Name, ColorToken = d.Token, ColorHex = d.Hex, Description = d.Desc })
            .ToList();

        if (toAdd.Count > 0)
        {
            db.Labels.AddRange(toAdd);
            await db.SaveChangesAsync();
        }

        return await db.Labels.ToDictionaryAsync(l => l.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<List<TaskItem>> SeedTasksAsync(
        AppDbContext db,
        Dictionary<string, Project> projects,
        Dictionary<string, AppUser> users)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;

        var specs = new (string Proj, string Title, string Desc, TaskItemStatus Status, TaskPriority Prio, int StartOff, int DueOff, string Owner, string? Assignee, int CreatedHrsOff, int UpdatedHrsOff)[]
        {
            ("CORE", "Реализовать выдачу и ротацию JWT-токенов для API v1/v2", "Обеспечить выпуск подписанных HMAC-SHA256 токенов со сроком действия до 60 минут и корректными ролевыми claims.", TaskItemStatus.Done, TaskPriority.Critical, -18, -8, "admin", "alice", -456, -168),
            ("CORE", "Настроить ресурсную авторизацию редактирования задач и комментариев", "Проверить политики CanEditTask, CanDeleteTask, CanChangeTaskStatus и CanDeleteComment для всех ролей.", TaskItemStatus.InReview, TaskPriority.High, -7, 2, "alice", "alice", -240, -24),
            ("CORE", "Оптимизировать индексы SQLite для фильтрации Kanban-доски", "Добавить составные индексы по (ProjectId, Status) и (Priority, DueDate) и проверить планы выполнения запросов.", TaskItemStatus.InProgress, TaskPriority.Medium, -3, 6, "alice", "maintainer", -144, -10),
            ("CORE", "Исправить гонку при одновременном голосовании за задачу", "Обрабатывать конфликт составного первичного ключа (TaskItemId, UserId) идемпотентно без 500-й ошибки.", TaskItemStatus.Todo, TaskPriority.High, 1, 9, "bob", "alice", -96, -48),
            ("WEB", "Сверстать адаптивную Kanban-доску с drag-and-drop", "Поддержать перетаскивание карточек между 5 колонками с немедленной синхронизацией через AJAX и SignalR.", TaskItemStatus.InProgress, TaskPriority.High, -5, 5, "bob", "bob", -192, -5),
            ("WEB", "Построить интерактивный Roadmap-таймлайн по срокам задач", "Отображать временные полосы задач на шкале недель с подсветкой просроченных и критических элементов.", TaskItemStatus.Todo, TaskPriority.Medium, 2, 14, "maintainer", "bob", -120, -24),
            ("WEB", "Убрать inline-стили и перейти на CSS-токены меток и аватаров", "Обеспечить полную совместимость со строгим CSP (style-src 'self'; script-src 'self') без единого inline-атрибута.", TaskItemStatus.Done, TaskPriority.Critical, -14, -4, "bob", "bob", -360, -96),
            ("WEB", "Добавить живую панель уведомлений и список онлайн-участников", "Отображать индикатор присутствия в проекте и непрочитанные персональные уведомления без перезагрузки страницы.", TaskItemStatus.Backlog, TaskPriority.Low, 8, 20, "alice", null, -72, -72),
            ("OPS", "Внедрить строгие HTTP-заголовки безопасности и HSTS", "Настроить SecurityHeadersMiddleware с X-Content-Type-Options, X-Frame-Options, Referrer-Policy, Permissions-Policy и CSP.", TaskItemStatus.Done, TaskPriority.High, -20, -10, "admin", "admin", -504, -240),
            ("OPS", "Настроить персистентное хранилище ключей Data Protection", "Сохранять ключи шифрования cookie и antiforgery-токенов в App_Data/keys для стабильной работы между перезапусками.", TaskItemStatus.InReview, TaskPriority.Medium, -6, 3, "maintainer", "alice", -168, -14),
            ("OPS", "Устранить утечку WebSocket-соединений при разрыве сети", "Добавить корректную очистку групп присутствия в OnlinePresenceTracker при аварийном разрыве SignalR.", TaskItemStatus.InProgress, TaskPriority.Critical, -2, 4, "alice", "maintainer", -96, -3),
            ("OPS", "Подготовить автоматический аудит логов блокировки учётных записей", "Собирать сводку по срабатываниям Lockout (5 неудачных попыток входа) и оповещать администраторов.", TaskItemStatus.Backlog, TaskPriority.Low, 10, 21, "bob", null, -48, -48)
        };

        var tasks = specs.Select(s => new TaskItem
        {
            ProjectId = projects[s.Proj].Id,
            Title = s.Title,
            Description = s.Desc,
            Status = s.Status,
            Priority = s.Prio,
            Position = 0,
            StartDate = today.AddDays(s.StartOff),
            DueDate = today.AddDays(s.DueOff),
            CreatedById = users[s.Owner].Id,
            AssigneeId = s.Assignee is null ? null : users[s.Assignee].Id,
            CreatedAt = now.AddHours(s.CreatedHrsOff),
            UpdatedAt = now.AddHours(s.UpdatedHrsOff)
        }).ToList();

        db.TaskItems.AddRange(tasks);
        await db.SaveChangesAsync();
        return tasks;
    }

    private static async Task SeedRelationsAsync(
        AppDbContext db,
        Dictionary<string, Project> projects,
        List<TaskItem> tasks,
        Dictionary<string, Label> labels,
        Dictionary<string, AppUser> users)
    {
        var now = DateTime.UtcNow;

        var labelPairs = new (int TaskIdx, string Label)[]
        {
            (0, "security"), (0, "backend"), (1, "security"), (1, "backend"),
            (2, "backend"), (2, "feature"), (3, "bug"), (3, "backend"), (3, "urgent"),
            (4, "feature"), (4, "ux"), (5, "feature"), (5, "ux"),
            (6, "security"), (6, "ux"), (7, "feature"), (7, "ux"),
            (8, "security"), (9, "security"), (9, "backend"), (10, "bug"), (10, "urgent"), (11, "security")
        };

        db.TaskLabels.AddRange(labelPairs.Select(p => new TaskLabel
        {
            TaskItemId = tasks[p.TaskIdx].Id,
            LabelId = labels[p.Label].Id,
            AssignedAt = now.AddDays(-2)
        }));

        var comments = new (int TaskIdx, string Author, string Body, int HrsOff)[]
        {
            (0, "alice", "Добавила проверку срока жизни токена и claim ClaimTypes.Role для всех ролей.", -216),
            (0, "admin", "Проверила выпуск токенов через Swagger — всё валидируется корректно.", -192),
            (1, "maintainer", "Убедитесь, что Maintainer может менять статус любой задачи, но не удалять чужие задачи.", -72),
            (1, "alice", "Подтверждаю: CanEditTask и CanDeleteTask доступны только Admin и автору задачи.", -48),
            (2, "alice", "Составной индекс (ProjectId, Status) ускорил загрузку колонок почти в 3 раза.", -24),
            (3, "bob", "Воспроизводится при быстром двойном клике по кнопке голосования.", -48),
            (4, "bob", "Базовый drag-and-drop готов, осталось добавить оптимистичный откат при ошибке 403.", -18),
            (4, "maintainer", "Отлично, заодно проверь фокус с клавиатуры для доступности.", -12),
            (5, "bob", "Предлагаю показывать диапазон ±3 недели от текущей даты по умолчанию.", -24),
            (6, "admin", "Консоль браузера чистая, ни одного нарушения Content-Security-Policy.", -96),
            (10, "alice", "Нашла место, где при переподключении не очищался старый ConnectionId.", -6),
            (10, "maintainer", "Жду фикс в PR, это приоритетная задача на текущий релиз.", -4)
        };

        db.TaskComments.AddRange(comments.Select(c => new TaskComment
        {
            TaskItemId = tasks[c.TaskIdx].Id,
            AuthorId = users[c.Author].Id,
            Body = c.Body,
            CreatedAt = now.AddHours(c.HrsOff)
        }));

        var votes = new (int TaskIdx, string User, int HrsOff)[]
        {
            (1, "admin", -96), (1, "maintainer", -72), (1, "bob", -48),
            (4, "alice", -48), (4, "maintainer", -24), (5, "admin", -48),
            (5, "alice", -24), (7, "bob", -24), (10, "admin", -8),
            (10, "bob", -5), (3, "alice", -24)
        };

        db.TaskVotes.AddRange(votes.Select(v => new TaskVote
        {
            TaskItemId = tasks[v.TaskIdx].Id,
            UserId = users[v.User].Id,
            CreatedAt = now.AddHours(v.HrsOff)
        }));

        var notifications = new (string User, string Proj, int TaskIdx, string Type, string Msg, bool Read, int HrsOff)[]
        {
            ("alice", "CORE", 1, "CommentAdded", "Максим Координатор оставил(а) комментарий к задаче «Настроить ресурсную авторизацию редактирования задач и комментариев».", false, -20),
            ("alice", "OPS", 10, "CommentAdded", "Максим Координатор оставил(а) комментарий к задаче «Устранить утечку WebSocket-соединений при разрыве сети».", false, -4),
            ("bob", "WEB", 4, "CommentAdded", "Максим Координатор оставил(а) комментарий к задаче «Сверстать адаптивную Kanban-доску с drag-and-drop».", false, -12),
            ("bob", "WEB", 6, "TaskStatusChanged", "Анна Администратор подтвердила завершение задачи «Убрать inline-стили и перейти на CSS-токены меток и аватаров».", true, -96),
            ("maintainer", "CORE", 2, "TaskStatusChanged", "Алиса Разработчик перевела задачу «Оптимизировать индексы SQLite для фильтрации Kanban-доски» в статус InProgress.", false, -10),
            ("maintainer", "WEB", 5, "CommentAdded", "Борис Инженер предложил масштаб таймлайна в задаче «Построить интерактивный Roadmap-таймлайн по срокам задач».", true, -24),
            ("admin", "CORE", 0, "TaskStatusChanged", "Алиса Разработчик завершила задачу «Реализовать выдачу и ротацию JWT-токенов для API v1/v2».", true, -168),
            ("admin", "OPS", 9, "TaskStatusChanged", "Максим Координатор перевёл задачу «Настроить персистентное хранилище ключей Data Protection» в статус InReview.", false, -14)
        };

        db.UserNotifications.AddRange(notifications.Select(n => new UserNotification
        {
            UserId = users[n.User].Id,
            ProjectId = projects[n.Proj].Id,
            TaskItemId = tasks[n.TaskIdx].Id,
            EventType = n.Type,
            Message = n.Msg,
            IsRead = n.Read,
            CreatedAt = now.AddHours(n.HrsOff)
        }));

        await db.SaveChangesAsync();
    }
}
