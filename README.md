# TaskMap — интерактивная карта задач (Kanban & Roadmap)

**TaskMap** — полнофункциональное веб-приложение на **ASP.NET Core 9**, выполненное в стиле **GitHub Projects**. Приложение объединяет **Канбан-доску** (5 колонок с drag-and-drop и быстрыми действиями) и интерактивный **Roadmap-таймлайн**, систему цветных пометок (`Labels`), обсуждения задач, голосования, персональные уведомления в реальном времени, версионированный **REST API (v1/v2)** с JWT-аутентификацией и строгую ролевую и ресурсную модель безопасности.

---

## Содержание

- [Архитектура и технологический стек](#архитектура-и-технологический-стек)
- [Структура репозитория](#структура-репозитория)
- [Быстрый старт](#быстрый-старт)
- [Учётные данные seed-пользователей](#учётные-данные-seed-пользователей)
- [Основные страницы (Razor Pages)](#основные-страницы-razor-pages)
- [Маршруты REST API, Swagger и TaskMap.http](#маршруты-rest-api-swagger-и-taskmaphttp)
- [Интеграционное тестирование](#интеграционное-тестирование)

---

## Архитектура и технологический стек

Проект реализует и связывает в единую платформу 6 ключевых технологических блоков ASP.NET Core 9:

### 1. Razor Pages и современный UI
- Многостраничный интерфейс: каталог проектов (`/`), рабочее пространство проекта с переключением **Канбан / Roadmap** (`/Projects/Board/{id}`), создание/редактирование/карточка задачи (`/Tasks/Create`, `/Tasks/Edit/{id}`, `/Tasks/Details/{id}`), профиль и центр уведомлений (`/Profile`), админ-панель (`/Admin`), аутентификация (`/Account/*`).
- Полное соблюдение строгого CSP: ни одного inline-скрипта, inline-обработчика событий или атрибута `style="..."` — вся стилизация меток, статусов, приоритетов и аватаров построена на CSS-токенах.

### 2. AJAX + `X-CSRF-TOKEN`
- Интерактивные операции без перезагрузки страницы через `fetch` и Razor Page Handlers (`?handler=...`):
  - перемещение карточек между колонками (`MoveTask`),
  - голосование за задачу (`ToggleVote`),
  - переключение пометок (`ToggleLabel`),
  - добавление и удаление комментариев (`AddComment`, `DeleteComment`),
  - смена статуса и удаление задач (`ChangeStatus`, `DeleteTask`),
  - управление ролями в админ-панели (`UpdateRole`) и отметка уведомлений прочитанными (`MarkNotificationRead`, `MarkAllRead`).
- Глобальная защита `AutoValidateAntiforgeryTokenAttribute` и передача токена в HTTP-заголовке `X-CSRF-TOKEN`, извлекаемого клиентом из `<meta name="csrf-token">`.

### 3. REST API v1/v2 + JWT + OpenAPI/Swagger
- Две независимые версии контракта:
  - **API v1** (`/api/v1/tasks`) — плоский DTO `TaskV1Dto` для базового CRUD и фильтрации.
  - **API v2** (`/api/v2/tasks`) — обогащённый контракт `TaskV2Dto` с пагинацией `PagedResponse<TaskV2Dto>`, вложенными структурами `Schedule` (`StartDate`, `DueDate`, `IsOverdue`), `Metrics` (`CommentsCount`, `VotesCount`), `CreatedBy`, `Assignee` и `Labels`.
- Аутентификация через **JWT Bearer** (`POST /api/auth/login`), подпись HMAC-SHA256, ограниченный срок жизни токена (до 60 минут), ролевые claims.
- Скоупинг доступа: обычный пользователь видит и изменяет только свои задачи (`403 Forbidden` при попытке доступа к чужим), `Admin` имеет полный доступ.
- Единый формат ошибок `ProblemDetails` / `ValidationProblemDetails` (включая кросс-полевую валидацию `DueDate >= StartDate` в v2).
- Интерактивная документация Swagger UI по адресу `/swagger` с раздельными спецификациями `/swagger/v1/swagger.json` и `/swagger/v2/swagger.json`, а также коллекция HTTP-запросов [`TaskMap.http`](TaskMap.http).

### 4. SignalR в реальном времени и оффлайн-уведомления
- Хаб **`ProjectBoardHub`** по маршруту `/hubs/project-board` с поддержкой двойной аутентификации (Identity Cookie для браузера и JWT Bearer через `access_token` для API/SPA-клиентов).
- Изолированные группы рассылки: `project:{projectId}`, `task:{taskId}`, `user:{userId}`.
- Сервис **`TaskRealtimeNotifier`** на базе `IHubContext<ProjectBoardHub>` рассылает события из Razor Pages и REST API (`TaskCreated`, `TaskUpdated`, `TaskStatusChanged`, `TaskLabelsUpdated`, `TaskDeleted`, `CommentAdded`, `CommentDeleted`, `PersonalNotification`).
- Трекер присутствия **`OnlinePresenceTracker`** отображает список участников онлайн на доске проекта.
- Персональные уведомления сохраняются в таблице `UserNotifications` для оффлайн-пользователей и мгновенно доставляются активным клиентам.

### 5. Entity Framework Core + SQLite
- **7 доменных таблиц** (`Projects`, `TaskItems`, `Labels`, `TaskLabels`, `TaskComments`, `TaskVotes`, `UserNotifications`) поверх таблиц **ASP.NET Core Identity** (`AppUser` с `FullName`, `JobTitle`, `AvatarToken`, `CreatedAt`).
- Связи **M:N с составными первичными ключами**:
  - `TaskLabel (TaskItemId, LabelId)` — назначение пометок задачам;
  - `TaskVote (TaskItemId, UserId)` — уникальные голоса пользователей.
- Настроенный **Fluent API**: уникальные индексы (`Project.Key`, `Label.Name`), составные индексы (`(ProjectId, Status)`, `(Priority, DueDate)`, `(UserId, IsRead, CreatedAt)`), каскадные удаления (`Cascade` для `TaskLabels`, `TaskComments`, `TaskVotes`, `TaskItems` проекта) и `Restrict`/`SetNull` для защиты ссылочной целостности.
- Автоматическое применение EF Core миграций и идемпотентный **`DbSeeder`** при запуске.

### 6. Безопасность
- **ASP.NET Core Identity**: хеширование паролей, уникальность email, политика блокировки **Lockout** (блокировка на 15 минут после 5 неудачных попыток входа).
- **3 роли**: `Admin`, `Maintainer`, `User`.
- **Ресурсная авторизация (`IAuthorizationHandler`)**:
  - `CanEditTask` / `CanDeleteTask` — `Admin` или автор задачи;
  - `CanChangeTaskStatus` — `Admin`, `Maintainer`, автор или исполнитель задачи;
  - `CanDeleteComment` — `Admin`, `Maintainer` или автор комментария.
- **Защита от CSRF и небезопасного выхода**: `GET /Account/Logout` возвращает `405 Method Not Allowed` (`Allow: POST`).
- **Строгие HTTP-заголовки безопасности** (`SecurityHeadersMiddleware`):
  - `Content-Security-Policy`: `default-src 'self'; script-src 'self'; style-src 'self'; ...` (без `'unsafe-inline'` на страницах приложения),
  - `X-Content-Type-Options: nosniff`,
  - `X-Frame-Options: DENY`,
  - `Referrer-Policy: strict-origin-when-cross-origin`,
  - `Strict-Transport-Security: max-age=31536000; includeSubDomains`,
  - `Permissions-Policy: camera=(), geolocation=(), microphone=()`.
- **Защита от XSS**: автоматическое HTML-кодирование в Razor и безопасная работа с DOM через `textContent` / `createElement` на клиенте.
- **Data Protection**: персистентное хранение ключей шифрования cookie и antiforgery-токенов в `src/TaskMap.Web/App_Data/keys`.

---

## Структура репозитория

```text
TaskMap.sln
TaskMap.http                    # Набор готовых HTTP-запросов для проверки API v1/v2
README.md
.config/dotnet-tools.json       # Локальный инструмент dotnet-ef 9.0.5
src/TaskMap.Web/
  Controllers/Api/              # AuthController, TasksV1Controller, TasksV2Controller
  Data/                         # AppDbContext, DbSeeder, Entities/, Migrations/
  Hubs/                         # ProjectBoardHub, TaskRealtimeNotifier, OnlinePresenceTracker
  Models/Api/                   # DTO для Auth, v1, v2 и TaskApiMapper
  Pages/                        # Razor Pages (Account, Admin, Profile, Projects, Tasks, Shared)
  Security/                     # Roles, TaskPolicies, AuthorizationHandlers, JwtTokenService, SecurityHeadersMiddleware
  Services/                     # TaskService (единый доменный слой мутаций, политик и SignalR-событий)
  wwwroot/                      # CSS и модульный JS без inline-кода (включая локальный signalr.min.js)
tests/TaskMap.Tests/
  TaskMapWebFactory.cs          # Изолированная фабрика WebApplicationFactory с временной БД SQLite
  SecurityAndIdentityTests.cs   # Тесты Identity, Lockout, RBAC/resource auth, CSRF, CSP, XSS
  RestApiTests.cs               # Тесты JWT, скоупинга, CRUD v1, каскадного удаления, v2, валидации, Swagger
  SignalRHubTests.cs            # Тесты авторизации и доставки событий SignalR в группы проекта
```

---

## Быстрый старт

Требуется установленный **.NET 9 SDK**.

1. **Восстановите локальные инструменты CLI** (`dotnet-ef`):
   ```bash
   dotnet tool restore
   ```

2. **Примените миграции базы данных SQLite**:
   ```bash
   dotnet ef database update --project src/TaskMap.Web
   ```

3. **Запустите веб-приложение**:
   ```bash
   dotnet run --project src/TaskMap.Web
   ```
   По умолчанию приложение доступно по адресу:
   - HTTP: `http://localhost:5096`
   - HTTPS (профиль `https`): `https://localhost:7152`
   - Swagger UI: `http://localhost:5096/swagger`

   При первом запуске `DbSeeder` автоматически и идемпотентно заполнит базу ролями, тестовыми пользователями, 3 проектами (`CORE`, `WEB`, `OPS`), 6 пометками, 12 задачами, комментариями, голосами и уведомлениями.

4. **Запустите интеграционные тесты**:
   ```bash
   dotnet test
   ```

---

## Учётные данные seed-пользователей

| Email | Пароль | Роль | Описание прав |
| :--- | :--- | :--- | :--- |
| `admin@taskmap.local` | `Admin123!` | `Admin` | Полный доступ: админ-панель, управление ролями/проектами/метками, все задачи в UI и REST API |
| `maintainer@taskmap.local` | `Maint123!` | `Maintainer` | Смена статуса и меток любых задач, модерация комментариев, редактирование своих задач |
| `alice@taskmap.local` | `User123!` | `User` | Создание задач, редактирование/удаление своих задач, комментарии, голосование, доступ к своим задачам в API |
| `bob@taskmap.local` | `User123!` | `User` | Создание задач, редактирование/удаление своих задач, комментарии, голосование, доступ к своим задачам в API |

---

## Основные страницы (Razor Pages)

| Маршрут | Назначение | Доступ |
| :--- | :--- | :--- |
| `/` | Каталог проектов со сводной статистикой и прогрессом | Все пользователи |
| `/Projects/Board/{id}` | Интерактивная Канбан-доска (5 колонок) + Roadmap-таймлайн + онлайн-присутствие | Просмотр — все; действия — по политикам |
| `/Tasks/Create` | Создание новой задачи с выбором проекта, исполнителя, сроков и меток | Авторизованные |
| `/Tasks/Details/{id}` | Карточка задачи, смена статуса, пометки, голосование, живые комментарии (AJAX + SignalR) | Просмотр — все; действия — по политикам |
| `/Tasks/Edit/{id}` | Редактирование параметров задачи и привязанных меток | `CanEditTask` (`Admin` или автор) |
| `/Profile` | Профиль пользователя, созданные задачи и центр уведомлений | Авторизованные |
| `/Admin` | Управление ролями пользователей, проектами и пометками | Только `Admin` |
| `/Account/Login` | Вход по email и паролю (с защитой от перебора Lockout) | Все пользователи |
| `/Account/Register` | Регистрация нового аккаунта с автоматическим назначением роли `User` | Все пользователи |
| `/Account/Logout` | Выход из системы (только `POST`; `GET` возвращает `405 Method Not Allowed`) | Авторизованные |
| `/Account/AccessDenied` | Страница отказа в доступе (`403 Forbidden`) | Все пользователи |

---

## Маршруты REST API, Swagger и TaskMap.http

### Документация и клиентские запросы
- **Swagger UI**: [`/swagger`](http://localhost:5096/swagger)
- **OpenAPI JSON v1**: `/swagger/v1/swagger.json`
- **OpenAPI JSON v2**: `/swagger/v2/swagger.json`
- **HTTP-коллекция**: [`TaskMap.http`](TaskMap.http) — готовые сценарии входа, проверки `401`/`403`/`400`, полного CRUD для v1 и v2, совместимые с VS Code REST Client, Visual Studio и JetBrains Rider.

### Основные эндпоинты REST API

| Метод | Маршрут | Описание | Авторизация |
| :--- | :--- | :--- | :--- |
| `POST` | `/api/auth/login` | Вход по email/паролю и выпуск JWT Bearer токена (до 60 мин.) | Анонимный (`423` при Lockout) |
| `GET` | `/api/v1/tasks` | Список задач (`TaskV1Dto`), фильтры `projectId`, `status`, `priority`, `search` | JWT Bearer (свои / все для `Admin`) |
| `GET` | `/api/v1/tasks/{id}` | Получение задачи по ID (`TaskV1Dto`) | JWT Bearer (`403` для чужих) |
| `POST` | `/api/v1/tasks` | Создание задачи (`201 Created` + `Location` + рассылка SignalR `TaskCreated`) | JWT Bearer |
| `PUT` | `/api/v1/tasks/{id}` | Обновление задачи и меток (`200 OK` + SignalR `TaskUpdated` / `TaskStatusChanged`) | JWT Bearer (владелец / `Admin`) |
| `DELETE` | `/api/v1/tasks/{id}` | Удаление задачи с каскадной очисткой меток, комментариев и голосов (`204 No Content`) | JWT Bearer (владелец / `Admin`) |
| `GET` | `/api/v2/tasks` | Пагинированный список обогащённых задач (`PagedResponse<TaskV2Dto>`), параметры `page`, `pageSize`, `labelId`, `projectId`, `status`, `priority`, `search` | JWT Bearer (свои / все для `Admin`) |
| `GET` | `/api/v2/tasks/{id}` | Получение обогащённой задачи (`Schedule`, `Metrics`, `CreatedBy`, `Assignee`, `Labels`) | JWT Bearer (`403` для чужих) |
| `POST` | `/api/v2/tasks` | Создание обогащённой задачи с валидацией сроков `DueDate >= StartDate` | JWT Bearer |
| `PUT` | `/api/v2/tasks/{id}` | Обновление обогащённой задачи, позиции, сроков и исполнителя | JWT Bearer (владелец / `Admin`) |
| `DELETE` | `/api/v2/tasks/{id}` | Удаление задачи (`204 No Content` + SignalR `TaskDeleted`) | JWT Bearer (владелец / `Admin`) |
| `WS/LP` | `/hubs/project-board` | SignalR Hub для real-time обновлений, присутствия и персональных уведомлений | Cookie или JWT Bearer |

---

## Интеграционное тестирование

Набор интеграционных тестов в `tests/TaskMap.Tests` использует `WebApplicationFactory<Program>` с изолированным временным файлом SQLite на каждый экземпляр фабрики (автоматически удаляемым после прогона) и отключённым файловым хранилищем ключей Data Protection (`Testing:DisablePersistentKeys = true`), благодаря чему тесты не затрагивают рабочую БД `src/TaskMap.Web/taskmap.db`.

Покрытые сценарии:
- **`SecurityAndIdentityTests`**: идемпотентность `DbSeeder`, регистрация с antiforgery-токеном и назначением роли `User`, запрет `GET /Account/Logout` (`405`), блокировка Lockout после 5 неудачных попыток входа, ролевая и ресурсная авторизация (`/Admin`, `CanEditTask`), CSRF-защита AJAX (`X-CSRF-TOKEN` на `ToggleVote`), заголовки безопасности (строгий CSP без `'unsafe-inline'`, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `HSTS`) и HTML-кодирование XSS-нагрузки.
- **`RestApiTests`**: отклонение запросов без токена и с подделанным JWT (`401`), срок жизни и ролевые claims токена, изоляция данных по пользователю (`User` vs `Admin`), полный цикл CRUD v1 с проверкой каскадного удаления `TaskLabels`, `TaskComments` и `TaskVotes` в SQLite, валидация `400 ProblemDetails` (включая `DueDate < StartDate` в v2), контракт пагинации API v2 и доступность Swagger JSON v1/v2.
- **`SignalRHubTests`**: отклонение анонимного подключения к `/hubs/project-board` (`401`) и получение события `TaskCreated` в группе проекта `JoinProjectGroup` при создании задачи через `POST /api/v1/tasks`.
