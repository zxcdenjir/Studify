namespace Studify.Data;

// «Не сдано» — это отсутствие сдачи, поэтому отдельного значения в перечислении нет.
public enum SubmissionStatus
{
    Submitted,
    Reviewed,
    NeedsRevision
}

// Попытка сдачи работы. История сохраняется строками: при переводе студента
// в другую группу старые попытки остаются привязанными к заданию и студенту.
public class TaskSubmission
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    public CourseTask? CourseTask { get; set; }
    public string StudentId { get; set; } = string.Empty;
    public ApplicationUser? Student { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoredName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string? Comment { get; set; }
    public DateTimeOffset SubmittedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Попытка отправлена после того, как преподаватель вернул работу на доработку.</summary>
    public bool IsAfterRevision { get; set; }

    public SubmissionStatus Status { get; set; } = SubmissionStatus.Submitted;
    public int? Score { get; set; }
    public string? Feedback { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
