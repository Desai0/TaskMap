using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Security;

public sealed class TaskAuthorizationHandler : AuthorizationHandler<TaskOperationRequirement, TaskItem>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        TaskOperationRequirement requirement,
        TaskItem resource)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (string.IsNullOrEmpty(userId))
        {
            return Task.CompletedTask;
        }

        if (context.User.IsInRole(Roles.Admin))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        var isAllowed = requirement.Operation switch
        {
            TaskPolicies.CanEditTask or TaskPolicies.CanDeleteTask =>
                string.Equals(resource.CreatedById, userId, StringComparison.Ordinal),

            TaskPolicies.CanChangeTaskStatus =>
                context.User.IsInRole(Roles.Maintainer)
                || string.Equals(resource.CreatedById, userId, StringComparison.Ordinal)
                || string.Equals(resource.AssigneeId, userId, StringComparison.Ordinal),

            _ => false
        };

        if (isAllowed)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
