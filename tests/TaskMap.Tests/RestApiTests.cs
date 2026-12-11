using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Models.Api;
using TaskMap.Web.Security;

namespace TaskMap.Tests;

public sealed class RestApiTests(TaskMapWebFactory factory) : IClassFixture<TaskMapWebFactory>
{
    [Fact]
    public async Task GetTasksV1_WithoutBearerToken_Returns401Unauthorized()
    {
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/v1/tasks");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetTasksV1_WithTamperedJwtPayload_Returns401Unauthorized()
    {
        var (client, login) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (client)
        {
            var parts = login.AccessToken.Split('.');
            Assert.Equal(3, parts.Length);

            var payloadBytes = Base64UrlDecode(parts[1]);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);
            var tamperedJson = payloadJson.Replace("\"User\"", "\"Admin\"", StringComparison.Ordinal);
            Assert.NotEqual(payloadJson, tamperedJson);

            var tamperedToken = $"{parts[0]}.{Base64UrlEncode(Encoding.UTF8.GetBytes(tamperedJson))}.{parts[2]}";

            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tasks");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tamperedToken);

            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task AuthLogin_ReturnsValidJwtWithBoundedExpirationAndRoleClaims()
    {
        using var client = factory.CreateClient();
        var beforeUtc = DateTime.UtcNow;

        var login = await factory.LoginViaApiAsync(client, "admin@taskmap.local", "Admin123!");

        Assert.Equal("Bearer", login.TokenType);
        Assert.False(string.IsNullOrWhiteSpace(login.AccessToken));
        Assert.True(login.ExpiresAtUtc > beforeUtc);
        Assert.True(login.ExpiresAtUtc <= DateTime.UtcNow.AddMinutes(61));
        Assert.Contains(Roles.Admin, login.Roles);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken);
        var roleClaims = jwt.Claims
            .Where(c => c.Type is ClaimTypes.Role or "role")
            .Select(c => c.Value)
            .ToArray();

        Assert.Contains(Roles.Admin, roleClaims);
        Assert.Equal(login.UserId, jwt.Subject);
    }

    [Fact]
    public async Task TasksV1_UserScoping_RestrictsRegularUserAndAllowsAdminFullVisibility()
    {
        var bobTaskId = await factory.ExecuteDbAsync(async db =>
        {
            var bobId = await db.Users.Where(u => u.Email == "bob@taskmap.local").Select(u => u.Id).SingleAsync();
            return await db.TaskItems.Where(t => t.CreatedById == bobId).Select(t => t.Id).FirstAsync();
        });

        var (aliceClient, aliceLogin) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (aliceClient)
        {
            var aliceTasks = await aliceClient.GetFromJsonAsync<List<TaskV1Dto>>(
                "/api/v1/tasks",
                TaskMapWebFactory.JsonOptions);

            Assert.NotNull(aliceTasks);
            Assert.NotEmpty(aliceTasks);
            Assert.All(aliceTasks, task => Assert.Equal(aliceLogin.UserId, task.CreatedById));

            using var bobTaskResponse = await aliceClient.GetAsync($"/api/v1/tasks/{bobTaskId}");
            Assert.Equal(HttpStatusCode.Forbidden, bobTaskResponse.StatusCode);
        }

        var (adminClient, _) = await factory.CreateAuthenticatedApiClientAsync("admin@taskmap.local", "Admin123!");
        using (adminClient)
        {
            var allTasks = await adminClient.GetFromJsonAsync<List<TaskV1Dto>>(
                "/api/v1/tasks",
                TaskMapWebFactory.JsonOptions);

            Assert.NotNull(allTasks);
            var distinctOwners = allTasks.Select(t => t.CreatedById).Distinct().Count();
            Assert.True(distinctOwners > 1, "Admin should observe tasks from multiple distinct owners.");
        }
    }

    [Fact]
    public async Task TasksV1_FullCrudAndCascadeDelete_PersistsAndCleansUpRelatedEntities()
    {
        var (projectId, labelIds, bobId) = await factory.ExecuteDbAsync(async db =>
        {
            var pId = await db.Projects.Select(p => p.Id).FirstAsync();
            var lIds = await db.Labels.OrderBy(l => l.Id).Select(l => l.Id).Take(3).ToListAsync();
            var bId = await db.Users.Where(u => u.Email == "bob@taskmap.local").Select(u => u.Id).SingleAsync();
            return (pId, lIds, bId);
        });

        var (aliceClient, aliceLogin) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (aliceClient)
        {
            // CREATE
            var createPayload = new CreateTaskV1Request
            {
                ProjectId = projectId,
                Title = "API v1 Full CRUD Lifecycle Task",
                Description = "Initial integration test description",
                Status = TaskItemStatus.Todo,
                Priority = TaskPriority.High,
                DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)),
                LabelIds = [labelIds[0], labelIds[1]]
            };

            using var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/tasks", createPayload);
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            Assert.NotNull(createResponse.Headers.Location);

            var created = await createResponse.Content.ReadFromJsonAsync<TaskV1Dto>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(created);
            Assert.Equal(aliceLogin.UserId, created.CreatedById);
            Assert.Equal(2, created.LabelNames.Count);

            // GET
            using var getResponse = await aliceClient.GetAsync($"/api/v1/tasks/{created.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetched = await getResponse.Content.ReadFromJsonAsync<TaskV1Dto>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(fetched);
            Assert.Equal(created.Id, fetched.Id);
            Assert.Equal(createPayload.Title, fetched.Title);

            // UPDATE
            var updatePayload = new UpdateTaskV1Request
            {
                Title = "API v1 Updated Lifecycle Task",
                Description = "Updated description",
                Status = TaskItemStatus.InProgress,
                Priority = TaskPriority.Critical,
                DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(15)),
                LabelIds = [labelIds[2]]
            };

            using var updateResponse = await aliceClient.PutAsJsonAsync($"/api/v1/tasks/{created.Id}", updatePayload);
            Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
            var updated = await updateResponse.Content.ReadFromJsonAsync<TaskV1Dto>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(updated);
            Assert.Equal(updatePayload.Title, updated.Title);
            Assert.Equal(TaskItemStatus.InProgress.ToString(), updated.Status);
            Assert.Equal(TaskPriority.Critical.ToString(), updated.Priority);
            Assert.Single(updated.LabelNames);

            // Attach Comment + Vote directly in SQLite to verify cascade deletion
            await factory.ExecuteDbAsync(async db =>
            {
                db.TaskComments.Add(new TaskComment
                {
                    TaskItemId = created.Id,
                    AuthorId = bobId,
                    Body = "Comment verifying cascade delete",
                    CreatedAt = DateTime.UtcNow
                });
                db.TaskVotes.Add(new TaskVote
                {
                    TaskItemId = created.Id,
                    UserId = bobId,
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            });

            // DELETE
            using var deleteResponse = await aliceClient.DeleteAsync($"/api/v1/tasks/{created.Id}");
            Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

            // Verify 404 on subsequent GET
            using var getDeletedResponse = await aliceClient.GetAsync($"/api/v1/tasks/{created.Id}");
            Assert.Equal(HttpStatusCode.NotFound, getDeletedResponse.StatusCode);

            // Verify SQLite cascade deleted TaskLabels, TaskComments, and TaskVotes
            var remaining = await factory.ExecuteDbAsync(async db => new
            {
                TaskCount = await db.TaskItems.CountAsync(t => t.Id == created.Id),
                LabelLinks = await db.TaskLabels.CountAsync(tl => tl.TaskItemId == created.Id),
                Comments = await db.TaskComments.CountAsync(c => c.TaskItemId == created.Id),
                Votes = await db.TaskVotes.CountAsync(v => v.TaskItemId == created.Id)
            });

            Assert.Equal(0, remaining.TaskCount);
            Assert.Equal(0, remaining.LabelLinks);
            Assert.Equal(0, remaining.Comments);
            Assert.Equal(0, remaining.Votes);
        }
    }

    [Fact]
    public async Task ValidationErrors_InvalidTitleInV1AndInvalidDateRangeInV2_Return400ProblemDetails()
    {
        var projectId = await factory.ExecuteDbAsync(db => db.Projects.Select(p => p.Id).FirstAsync());
        var (aliceClient, _) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (aliceClient)
        {
            // v1: Title shorter than MinimumLength = 3
            using var v1Invalid = await aliceClient.PostAsJsonAsync(
                "/api/v1/tasks",
                new CreateTaskV1Request
                {
                    ProjectId = projectId,
                    Title = "ab",
                    Status = TaskItemStatus.Todo,
                    Priority = TaskPriority.Medium
                });

            Assert.Equal(HttpStatusCode.BadRequest, v1Invalid.StatusCode);
            var v1Problem = await v1Invalid.Content.ReadFromJsonAsync<ValidationProblemDetails>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(v1Problem);
            Assert.Equal(400, v1Problem.Status);
            Assert.Contains(v1Problem.Errors.Keys, k => k.Equals("Title", StringComparison.OrdinalIgnoreCase));

            // v2: DueDate < StartDate
            var startDate = new DateOnly(2026, 12, 20);
            var dueDate = new DateOnly(2026, 12, 10);

            using var v2Invalid = await aliceClient.PostAsJsonAsync(
                "/api/v2/tasks",
                new CreateTaskV2Request
                {
                    ProjectId = projectId,
                    Title = "Valid title with reversed schedule dates",
                    StartDate = startDate,
                    DueDate = dueDate
                });

            Assert.Equal(HttpStatusCode.BadRequest, v2Invalid.StatusCode);
            var v2Problem = await v2Invalid.Content.ReadFromJsonAsync<ValidationProblemDetails>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(v2Problem);
            Assert.Equal(400, v2Problem.Status);
            Assert.Contains(v2Problem.Errors.Keys, k => k.Equals("DueDate", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task TasksV2_PagedEndpoint_ReturnsEnrichedContractWithScheduleMetricsAndLabels()
    {
        var (adminClient, _) = await factory.CreateAuthenticatedApiClientAsync("admin@taskmap.local", "Admin123!");
        using (adminClient)
        {
            using var response = await adminClient.GetAsync("/api/v2/tasks?page=1&pageSize=5");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var paged = await response.Content.ReadFromJsonAsync<PagedResponse<TaskV2Dto>>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(paged);
            Assert.Equal(1, paged.Page);
            Assert.Equal(5, paged.PageSize);
            Assert.Equal(5, paged.Items.Count);
            Assert.True(paged.TotalCount >= 12);

            Assert.All(paged.Items, item =>
            {
                Assert.NotNull(item.Schedule);
                Assert.NotNull(item.Metrics);
                Assert.NotNull(item.CreatedBy);
                Assert.NotNull(item.Labels);
                Assert.False(string.IsNullOrWhiteSpace(item.ProjectKey));
                Assert.False(string.IsNullOrWhiteSpace(item.ProjectName));
            });

            Assert.Contains(paged.Items, item => item.Labels.Count > 0);
        }
    }

    [Theory]
    [InlineData("/swagger/v1/swagger.json", "/api/v1/tasks")]
    [InlineData("/swagger/v2/swagger.json", "/api/v2/tasks")]
    public async Task SwaggerEndpoints_Return200OkWithValidOpenApiJson(string swaggerUrl, string expectedPath)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(swaggerUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("paths", out var paths));
        Assert.True(paths.TryGetProperty(expectedPath, out _));
    }

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            _ => padded
        };
        return Convert.FromBase64String(padded);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
