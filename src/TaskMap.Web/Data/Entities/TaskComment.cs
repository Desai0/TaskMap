namespace TaskMap.Web.Data.Entities;

public class TaskComment
{
    public int Id { get; set; }
    public int TaskItemId { get; set; }
    public string AuthorId { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public TaskItem TaskItem { get; set; } = null!;
    public AppUser Author { get; set; } = null!;
}
