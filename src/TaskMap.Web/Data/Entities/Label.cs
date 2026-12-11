namespace TaskMap.Web.Data.Entities;

public class Label
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorToken { get; set; } = "slate";
    public string ColorHex { get; set; } = "#475569";
    public string Description { get; set; } = string.Empty;

    public ICollection<TaskLabel> TaskLabels { get; set; } = [];
}
