namespace TaskMap.Web.Data.Entities;

public class TaskVote
{
    public int TaskItemId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public TaskItem TaskItem { get; set; } = null!;
    public AppUser User { get; set; } = null!;
}
