namespace TaskMap.Web.Data.Entities;

public class TaskLabel
{
    public int TaskItemId { get; set; }
    public int LabelId { get; set; }
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

    public TaskItem TaskItem { get; set; } = null!;
    public Label Label { get; set; } = null!;
}
