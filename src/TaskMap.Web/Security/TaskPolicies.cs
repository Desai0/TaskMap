using Microsoft.AspNetCore.Authorization;

namespace TaskMap.Web.Security;

public static class TaskPolicies
{
    public const string CanEditTask = "CanEditTask";
    public const string CanDeleteTask = "CanDeleteTask";
    public const string CanChangeTaskStatus = "CanChangeTaskStatus";
    public const string CanDeleteComment = "CanDeleteComment";
}

public sealed record TaskOperationRequirement(string Operation) : IAuthorizationRequirement;

public sealed record CommentOperationRequirement(string Operation) : IAuthorizationRequirement;
