using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;
using TaskMap.Web.Models.Api;

namespace TaskMap.Tests;

public sealed class SignalRHubTests(TaskMapWebFactory factory) : IClassFixture<TaskMapWebFactory>
{
    [Fact]
    public async Task ProjectBoardHub_UnauthenticatedConnection_IsRejected()
    {
        var hubUrl = new Uri(factory.Server.BaseAddress, "/hubs/project-board");

        await using var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    [Fact]
    public async Task ProjectBoardHub_AuthenticatedClientInProjectGroup_ReceivesTaskCreatedFromRestApi()
    {
        var projectId = await factory.ExecuteDbAsync(db => db.Projects.Select(p => p.Id).FirstAsync());

        var (apiClient, login) = await factory.CreateAuthenticatedApiClientAsync("alice@taskmap.local", "User123!");
        using (apiClient)
        {
            var hubUrl = new Uri(factory.Server.BaseAddress, "/hubs/project-board");

            await using var connection = new HubConnectionBuilder()
                .WithUrl(hubUrl, options =>
                {
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                    options.Transports = HttpTransportType.LongPolling;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(login.AccessToken);
                })
                .Build();

            var taskCreatedTcs = new TaskCompletionSource<TaskRealtimePayload>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            connection.On<TaskRealtimePayload>("TaskCreated", payload =>
            {
                taskCreatedTcs.TrySetResult(payload);
            });

            await connection.StartAsync();
            await connection.InvokeAsync("JoinProjectGroup", projectId);

            var createRequest = new CreateTaskV1Request
            {
                ProjectId = projectId,
                Title = "SignalR Real-Time Broadcast Verification",
                Description = "Created via REST API v1 to verify SignalR group delivery.",
                Status = TaskItemStatus.Todo,
                Priority = TaskPriority.High
            };

            using var createResponse = await apiClient.PostAsJsonAsync("/api/v1/tasks", createRequest);
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<TaskV1Dto>(TaskMapWebFactory.JsonOptions);
            Assert.NotNull(created);

            var received = await taskCreatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(created.Id, received.Id);
            Assert.Equal(projectId, received.ProjectId);
            Assert.Equal(created.Title, received.Title);
            Assert.Equal(login.UserId, received.CreatedById);
        }
    }
}
