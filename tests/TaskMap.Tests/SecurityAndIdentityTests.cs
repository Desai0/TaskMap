using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Models.Api;
using TaskMap.Web.Security;

namespace TaskMap.Tests;

public sealed class SecurityAndIdentityTests(TaskMapWebFactory factory) : IClassFixture<TaskMapWebFactory>
{
    [Fact]
    public async Task DbSeeder_CalledTwice_IsIdempotentWithoutDuplicatingRecords()
    {
        var before = await factory.ExecuteDbAsync(async db => new
        {
            Roles = await db.Roles.CountAsync(),
            Users = await db.Users.CountAsync(),
            Projects = await db.Projects.CountAsync(),
            Labels = await db.Labels.CountAsync(),
            Tasks = await db.TaskItems.CountAsync(),
            TaskLabels = await db.TaskLabels.CountAsync(),
            Comments = await db.TaskComments.CountAsync(),
            Votes = await db.TaskVotes.CountAsync(),
            Notifications = await db.UserNotifications.CountAsync()
        });

        await factory.ExecuteScopeAsync(DbSeeder.SeedAsync);

        var after = await factory.ExecuteDbAsync(async db => new
        {
            Roles = await db.Roles.CountAsync(),
            Users = await db.Users.CountAsync(),
            Projects = await db.Projects.CountAsync(),
            Labels = await db.Labels.CountAsync(),
            Tasks = await db.TaskItems.CountAsync(),
            TaskLabels = await db.TaskLabels.CountAsync(),
            Comments = await db.TaskComments.CountAsync(),
            Votes = await db.TaskVotes.CountAsync(),
            Notifications = await db.UserNotifications.CountAsync()
        });

        Assert.Equal(before, after);
        Assert.Equal(Roles.All.Count, after.Roles);
        Assert.True(after.Users >= 4);
        Assert.True(after.Projects >= 3);
        Assert.True(after.Labels >= 6);
    }

    [Fact]
    public async Task Register_WithValidPayloadAndAntiforgeryToken_CreatesUserAssignsRoleSetsCookieAndRedirects()
    {
        using var client = factory.CreateCookieClient(allowAutoRedirect: false);
        var email = $"newuser-{Guid.NewGuid():N}@taskmap.local";

        using var getResponse = await client.GetAsync("/Account/Register");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var registerHtml = await getResponse.Content.ReadAsStringAsync();
        var antiforgeryToken = TaskMapWebFactory.ExtractAntiforgeryInputToken(registerHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.FullName"] = "Тестовый Участник",
            ["Input.JobTitle"] = "QA Engineer",
            ["Input.Email"] = email,
            ["Input.Password"] = "Pass1234",
            ["Input.ConfirmPassword"] = "Pass1234",
            ["__RequestVerificationToken"] = antiforgeryToken
        });

        using var postResponse = await client.PostAsync("/Account/Register", form);

        Assert.Equal(HttpStatusCode.Found, postResponse.StatusCode);
        Assert.Equal("/", postResponse.Headers.Location?.OriginalString);
        Assert.True(postResponse.Headers.TryGetValues("Set-Cookie", out var setCookies));
        Assert.Contains(setCookies, c => c.Contains(".AspNetCore.Identity.Application", StringComparison.Ordinal));

        var (createdUser, roles) = await factory.ExecuteScopeAsync(async sp =>
        {
            var userManager = sp.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByEmailAsync(email);
            var userRoles = user is null ? [] : await userManager.GetRolesAsync(user);
            return (user, userRoles);
        });

        Assert.NotNull(createdUser);
        Assert.Contains(Roles.User, roles);

        // Verify the issued auth cookie actually grants access to an [Authorize] page.
        using var profileResponse = await client.GetAsync("/Profile");
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
    }

    [Fact]
    public async Task Logout_GetRequest_Returns405MethodNotAllowed()
    {
        using var client = factory.CreateCookieClient(allowAutoRedirect: false);

        using var response = await client.GetAsync("/Account/Logout");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("POST", response.Content.Headers.Allow);
    }

    [Fact]
    public async Task LockoutPolicy_FiveConsecutiveFailedLogins_LocksOutSixthCorrectAttempt()
    {
        using var isolatedFactory = new TaskMapWebFactory();
        using var client = isolatedFactory.CreateClient();

        const string email = "bob@taskmap.local";
        const string correctPassword = "User123!";
        const string wrongPassword = "WrongPassword999!";

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var failedResponse = await client.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest { Email = email, Password = wrongPassword });

            Assert.True(
                failedResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Locked,
                $"Attempt {attempt} returned unexpected status {failedResponse.StatusCode}");
        }

        using var sixthAttempt = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest { Email = email, Password = correctPassword });

        Assert.NotEqual(HttpStatusCode.OK, sixthAttempt.StatusCode);
        Assert.True(
            sixthAttempt.StatusCode is HttpStatusCode.Locked or HttpStatusCode.Unauthorized,
            $"Expected 423 Locked or 401 Unauthorized after lockout, got {sixthAttempt.StatusCode}");
    }

    [Fact]
    public async Task RoleBasedAuthorization_AdminPage_EnforcesAnonymousRegularUserAndAdminAccess()
    {
        // Anonymous -> 302 redirect to /Account/Login
        using var anonClient = factory.CreateCookieClient(allowAutoRedirect: false);
        using var anonResponse = await anonClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Found, anonResponse.StatusCode);
        Assert.Contains("/Account/Login", anonResponse.Headers.Location?.OriginalString ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Regular User (Alice) -> 403 Forbidden (after redirect to /Account/AccessDenied)
        using var aliceClient = factory.CreateCookieClient(allowAutoRedirect: true);
        await factory.LoginViaCookieAsync(aliceClient, "alice@taskmap.local", "User123!");
        using var aliceResponse = await aliceClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Forbidden, aliceResponse.StatusCode);

        // Admin -> 200 OK
        using var adminClient = factory.CreateCookieClient(allowAutoRedirect: false);
        await factory.LoginViaCookieAsync(adminClient, "admin@taskmap.local", "Admin123!");
        using var adminResponse = await adminClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
    }

    [Fact]
    public async Task ResourceBasedAuthorization_CanEditTask_AllowsOwnerAndAdminDeniesOtherUser()
    {
        var (aliceTaskId, bobTaskId) = await factory.ExecuteDbAsync(async db =>
        {
            var aliceId = await db.Users.Where(u => u.Email == "alice@taskmap.local").Select(u => u.Id).SingleAsync();
            var bobId = await db.Users.Where(u => u.Email == "bob@taskmap.local").Select(u => u.Id).SingleAsync();

            var aTaskId = await db.TaskItems.Where(t => t.CreatedById == aliceId).Select(t => t.Id).FirstAsync();
            var bTaskId = await db.TaskItems.Where(t => t.CreatedById == bobId).Select(t => t.Id).FirstAsync();
            return (aTaskId, bTaskId);
        });

        using var aliceClient = factory.CreateCookieClient(allowAutoRedirect: true);
        await factory.LoginViaCookieAsync(aliceClient, "alice@taskmap.local", "User123!");

        using var aliceEditBobTask = await aliceClient.GetAsync($"/Tasks/Edit/{bobTaskId}");
        Assert.Equal(HttpStatusCode.Forbidden, aliceEditBobTask.StatusCode);

        using var aliceEditOwnTask = await aliceClient.GetAsync($"/Tasks/Edit/{aliceTaskId}");
        Assert.Equal(HttpStatusCode.OK, aliceEditOwnTask.StatusCode);

        using var adminClient = factory.CreateCookieClient(allowAutoRedirect: true);
        await factory.LoginViaCookieAsync(adminClient, "admin@taskmap.local", "Admin123!");

        using var adminEditBobTask = await adminClient.GetAsync($"/Tasks/Edit/{bobTaskId}");
        Assert.Equal(HttpStatusCode.OK, adminEditBobTask.StatusCode);
    }

    [Fact]
    public async Task AjaxCsrfProtection_ToggleVote_RequiresValidCsrfHeaderAndPersistsVote()
    {
        var (aliceId, targetProjectId, targetTaskId) = await factory.ExecuteDbAsync(async db =>
        {
            var aId = await db.Users.Where(u => u.Email == "alice@taskmap.local").Select(u => u.Id).SingleAsync();
            var task = await db.TaskItems
                .Where(t => !t.Votes.Any(v => v.UserId == aId))
                .OrderBy(t => t.Id)
                .Select(t => new { t.ProjectId, t.Id })
                .FirstAsync();
            return (aId, task.ProjectId, task.Id);
        });

        using var aliceClient = factory.CreateCookieClient(allowAutoRedirect: false);
        await factory.LoginViaCookieAsync(aliceClient, "alice@taskmap.local", "User123!");

        // Load board page to obtain antiforgery cookie + meta csrf-token
        using var boardGet = await aliceClient.GetAsync($"/Projects/Board/{targetProjectId}");
        Assert.Equal(HttpStatusCode.OK, boardGet.StatusCode);
        var boardHtml = await boardGet.Content.ReadAsStringAsync();
        var csrfToken = TaskMapWebFactory.ExtractMetaCsrfToken(boardHtml);

        var endpoint = $"/Projects/Board/{targetProjectId}?handler=ToggleVote";
        var payloadJson = JsonSerializer.Serialize(new { taskId = targetTaskId });

        // 1. Without X-CSRF-TOKEN -> 400 Bad Request
        using (var missingHeaderRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        })
        {
            using var badResponse = await aliceClient.SendAsync(missingHeaderRequest);
            Assert.Equal(HttpStatusCode.BadRequest, badResponse.StatusCode);
        }

        // Verify DB was NOT modified
        var voteExistsBefore = await factory.ExecuteDbAsync(db =>
            db.TaskVotes.AnyAsync(v => v.TaskItemId == targetTaskId && v.UserId == aliceId));
        Assert.False(voteExistsBefore);

        // 2. With valid X-CSRF-TOKEN -> 200 OK and persists TaskVote in SQLite
        using (var validRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        })
        {
            validRequest.Headers.Add("X-CSRF-TOKEN", csrfToken);
            using var okResponse = await aliceClient.SendAsync(validRequest);
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        }

        var voteExistsAfter = await factory.ExecuteDbAsync(db =>
            db.TaskVotes.AnyAsync(v => v.TaskItemId == targetTaskId && v.UserId == aliceId));
        Assert.True(voteExistsAfter);
    }

    [Fact]
    public async Task SecurityHeaders_HomePage_ReturnsStrictCspAndHardeningHeaders()
    {
        using var client = factory.CreateCookieClient(allowAutoRedirect: false);
        using var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(response.Headers.TryGetValues("Content-Security-Policy", out var cspValues));
        var csp = string.Join("; ", cspValues);
        Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("style-src 'self'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'", csp, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("nosniff", GetSingleHeader(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", GetSingleHeader(response, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", GetSingleHeader(response, "Referrer-Policy"));
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task XssProtection_ScriptTagInTaskDescription_IsHtmlEncodedOnDetailsPage()
    {
        const string xssPayload = "<script>alert('XSS')</script>";
        var projectId = await factory.ExecuteDbAsync(db => db.Projects.Select(p => p.Id).FirstAsync());

        var (apiClient, _) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (apiClient)
        {
            using var createResponse = await apiClient.PostAsJsonAsync(
                "/api/v1/tasks",
                new CreateTaskV1Request
                {
                    ProjectId = projectId,
                    Title = "XSS Encoding Verification Task",
                    Description = xssPayload,
                    Status = TaskItemStatus.Todo,
                    Priority = TaskPriority.Medium
                });

            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<TaskV1Dto>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(created);

            using var webClient = factory.CreateCookieClient(allowAutoRedirect: false);
            using var detailsResponse = await webClient.GetAsync($"/Tasks/Details/{created.Id}");
            Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);

            var html = await detailsResponse.Content.ReadAsStringAsync();
            Assert.DoesNotContain(xssPayload, html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        }
    }

    private static string GetSingleHeader(HttpResponseMessage response, string headerName)
    {
        Assert.True(response.Headers.TryGetValues(headerName, out var values), $"Missing header '{headerName}'.");
        return Assert.Single(values);
    }
}
