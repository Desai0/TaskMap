using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace TaskMap.Web.Hubs;

[Authorize(AuthenticationSchemes = "Identity.Application," + JwtBearerDefaults.AuthenticationScheme)]
public sealed class ProjectBoardHub(
    IOnlinePresenceTracker presenceTracker,
    ILogger<ProjectBoardHub> logger) : Hub
{
    public static string ProjectGroup(int projectId) => $"project:{projectId}";
    public static string TaskGroup(int taskId) => $"task:{taskId}";
    public static string UserGroup(string userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        var (userId, fullName) = GetCallerIdentity();
        if (!string.IsNullOrEmpty(userId))
        {
            presenceTracker.AddConnection(Context.ConnectionId, userId, fullName);
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
            logger.LogInformation(
                "SignalR connected: ConnectionId={ConnectionId}, UserId={UserId}, FullName={FullName}",
                Context.ConnectionId,
                userId,
                fullName);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var removed = presenceTracker.RemoveConnection(Context.ConnectionId);
        if (removed is not null)
        {
            var (userId, fullName, leftProjectIds) = removed.Value;
            logger.LogInformation(
                "SignalR disconnected: ConnectionId={ConnectionId}, UserId={UserId}, FullName={FullName}, ProjectsLeft={ProjectsCount}",
                Context.ConnectionId,
                userId,
                fullName,
                leftProjectIds.Count);

            foreach (var projectId in leftProjectIds)
            {
                var users = presenceTracker.GetOnlineUsersForProject(projectId);
                await Clients.Group(ProjectGroup(projectId))
                    .SendAsync("OnlineUsersUpdated", new { projectId, users });
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinProjectGroup(int projectId)
    {
        var (_, fullName) = GetCallerIdentity();
        var groupName = ProjectGroup(projectId);

        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        var users = presenceTracker.JoinProject(Context.ConnectionId, projectId);

        await Clients.Group(groupName)
            .SendAsync("OnlineUsersUpdated", new { projectId, users });

        await Clients.OthersInGroup(groupName)
            .SendAsync("UserJoinedProject", new { projectId, fullName });
    }

    public async Task LeaveProjectGroup(int projectId)
    {
        var groupName = ProjectGroup(projectId);

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
        var users = presenceTracker.LeaveProject(Context.ConnectionId, projectId);

        await Clients.Group(groupName)
            .SendAsync("OnlineUsersUpdated", new { projectId, users });
    }

    public async Task JoinTaskGroup(int taskId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, TaskGroup(taskId));
    }

    public async Task LeaveTaskGroup(int taskId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, TaskGroup(taskId));
    }

    private (string UserId, string FullName) GetCallerIdentity()
    {
        var user = Context.User;
        var userId = user?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user?.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? string.Empty;

        var fullName = user?.FindFirstValue(ClaimTypes.Name)
            ?? user?.FindFirstValue(ClaimTypes.Email)
            ?? "Участник";

        return (userId, fullName);
    }
}
