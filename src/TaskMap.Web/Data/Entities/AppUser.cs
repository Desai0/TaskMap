using Microsoft.AspNetCore.Identity;

namespace TaskMap.Web.Data.Entities;

public class AppUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string? JobTitle { get; set; }
    public string AvatarToken { get; set; } = "blue";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Project> OwnedProjects { get; set; } = [];
    public ICollection<TaskItem> CreatedTasks { get; set; } = [];
    public ICollection<TaskItem> AssignedTasks { get; set; } = [];
    public ICollection<TaskComment> Comments { get; set; } = [];
    public ICollection<TaskVote> TaskVotes { get; set; } = [];
    public ICollection<UserNotification> Notifications { get; set; } = [];
}
