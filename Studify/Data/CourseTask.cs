namespace Studify.Data;

/// <summary>Тип работы внутри темы: обычное задание или практическая работа.</summary>
public enum CourseTaskKind
{
    Assignment = 0,
    PracticalWork = 1
}

// Задание курса. Названо CourseTask, чтобы не конфликтовать с System.Threading.Tasks.Task.
public class CourseTask
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int MaxScore { get; set; } = 100;

    /// <summary>Вид работы: задание или практическая работа.</summary>
    public CourseTaskKind Kind { get; set; } = CourseTaskKind.Assignment;

    // Задание можно привязать к теме (Post): тогда оно показывается на странице темы.
    public int? PostId { get; set; }
    public Post? Post { get; set; }
    public string TeacherId { get; set; } = string.Empty;
    public ApplicationUser? Teacher { get; set; }
    public ICollection<TaskGroup> TaskGroups { get; set; } = [];
    public ICollection<TaskAttachment> Attachments { get; set; } = [];
    public ICollection<TaskSubmission> Submissions { get; set; } = [];
}
