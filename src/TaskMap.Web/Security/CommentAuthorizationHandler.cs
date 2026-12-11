using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Security;

public sealed class CommentAuthorizationHandler : AuthorizationHandler<CommentOperationRequirement, TaskComment>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        CommentOperationRequirement requirement,
        TaskComment resource)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (string.IsNullOrEmpty(userId))
        {
            return Task.CompletedTask;
        }

        if (requirement.Operation == TaskPolicies.CanDeleteComment
            && (context.User.IsInRole(Roles.Admin)
                || context.User.IsInRole(Roles.Maintainer)
                || string.Equals(resource.AuthorId, userId, StringComparison.Ordinal)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
