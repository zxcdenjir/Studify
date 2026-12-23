namespace Studify.Data;

// Назначение задания группе: доступность и дедлайн задаются отдельно для каждой группы.
public class TaskGroup
{
    public int TaskId { get; set; }
    public CourseTask? CourseTask { get; set; }
    public int GroupId { get; set; }
    public Group? Group { get; set; }
    public bool IsOpen { get; set; }
    public DateTimeOffset? Deadline { get; set; }
}
