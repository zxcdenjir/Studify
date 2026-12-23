namespace Studify.Data;

// Файл, приложенный преподавателем к заданию: методичка, шаблон, пример работы.
// На диске лежит под StoredName (Guid), исходное имя показывается студенту.
public class TaskAttachment
{
    public int Id { get; set; }
    public int TaskId { get; set; }
    public CourseTask? CourseTask { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoredName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
}
