using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

/// <summary>Строка электронного журнала: задание группы студента и его последняя попытка.</summary>
public sealed record JournalEntry(
    int TaskId,
    int? SubjectId,
    string? SubjectTitle,
    string? SubjectIcon,
    string? TopicTitle,
    string TaskTitle,
    CourseTaskKind Kind,
    int MaxScore,
    DateTimeOffset? Deadline,
    bool IsOpen,
    int? SubmissionId,
    SubmissionStatus? Status,
    DateTimeOffset? SubmittedAt,
    int? Score,
    bool IsAfterRevision,
    string? FileName,
    long? SizeBytes)
{
    public bool IsSubmitted => Status is not null;

    public bool HasScore => Status == SubmissionStatus.Reviewed && Score is not null;

    public double? Percent =>
        HasScore && MaxScore > 0 ? Score!.Value * 100.0 / MaxScore : null;

    public bool IsOverdue => Deadline is { } deadline && deadline <= DateTimeOffset.UtcNow;

    public bool CanSubmit =>
        IsOpen && !IsOverdue && (Status is null || Status == SubmissionStatus.NeedsRevision);
}

/// <summary>Итоги журнала по одному предмету.</summary>
public sealed record JournalSubject(
    int? SubjectId,
    string Title,
    string? Icon,
    IReadOnlyList<JournalEntry> Entries)
{
    public int Total => Entries.Count;

    public int Submitted => Entries.Count(entry => entry.IsSubmitted);

    public int Reviewed => Entries.Count(entry => entry.Status == SubmissionStatus.Reviewed);

    public int Pending => Entries.Count(entry => entry.Status == SubmissionStatus.Submitted);

    public int Revision => Entries.Count(entry => entry.Status == SubmissionStatus.NeedsRevision);

    public GradeAverage? Average => GradeMath.Average(
        Entries.Where(entry => entry.HasScore).Select(entry => (entry.Score!.Value, entry.MaxScore)));

    public int SubmittedPercent => Total == 0 ? 0 : (int)Math.Round(Submitted * 100.0 / Total);
}

/// <summary>Весь журнал студента: плоский список строк и группировка по предметам.</summary>
public sealed record StudentJournalData(
    IReadOnlyList<JournalEntry> Entries,
    IReadOnlyList<JournalSubject> Subjects)
{
    public static readonly StudentJournalData Empty = new([], []);

    public static StudentJournalData FromEntries(IEnumerable<JournalEntry> entries)
    {
        var list = entries.ToList();
        var subjects = list
            .GroupBy(entry => (entry.SubjectId, entry.SubjectTitle, entry.SubjectIcon))
            .Select(group => new JournalSubject(
                group.Key.SubjectId,
                group.Key.SubjectTitle ?? "Без предмета",
                group.Key.SubjectIcon,
                group.ToList()))
            .ToList();

        return new StudentJournalData(list, subjects);
    }

    public bool IsEmpty => Entries.Count == 0;

    public int Total => Entries.Count;

    public int Submitted => Entries.Count(entry => entry.IsSubmitted);

    public int Reviewed => Entries.Count(entry => entry.Status == SubmissionStatus.Reviewed);

    public int Pending => Entries.Count(entry => entry.Status == SubmissionStatus.Submitted);

    public int Revision => Entries.Count(entry => entry.Status == SubmissionStatus.NeedsRevision);

    public int NotSubmitted => Entries.Count(entry => entry.Status is null);

    public int Available => Entries.Count(entry => entry.CanSubmit);

    public GradeAverage? Average => GradeMath.Average(
        Entries.Where(entry => entry.HasScore).Select(entry => (entry.Score!.Value, entry.MaxScore)));

    public int SubmittedPercent => Total == 0 ? 0 : (int)Math.Round(Submitted * 100.0 / Total);
}

/// <summary>
/// Собирает электронный журнал студента: задания его группы (с учётом видимости предмета)
/// и последние попытки по ним. Преподавателю доступны только его задания.
/// </summary>
public sealed class StudentJournalService(ApplicationDbContext dbContext)
{
    public async Task<StudentJournalData> LoadAsync(
        string studentId,
        int? groupId,
        string? teacherId = null,
        CancellationToken cancellationToken = default)
    {
        if (groupId is not int group)
        {
            return StudentJournalData.Empty;
        }

        var links = await dbContext.TaskGroups
            .AsNoTracking()
            .Where(link => link.GroupId == group)
            .Where(link => link.CourseTask!.Post == null
                || link.CourseTask.Post.Section!.VisibleToAllGroups
                || link.CourseTask.Post.Section.GroupVisibility.Any(sectionGroup => sectionGroup.GroupId == group))
            .Where(link => teacherId == null || link.CourseTask!.TeacherId == teacherId)
            .Select(link => new LinkRow(
                link.TaskId,
                link.CourseTask!.Title,
                link.CourseTask.Kind,
                link.CourseTask.MaxScore,
                link.IsOpen,
                link.Deadline,
                link.CourseTask.Post != null ? link.CourseTask.Post.SectionId : (int?)null,
                link.CourseTask.Post != null ? link.CourseTask.Post.Section!.Title : null,
                link.CourseTask.Post != null ? link.CourseTask.Post.Section!.Icon : null,
                link.CourseTask.Post != null ? link.CourseTask.Post.Section!.SortOrder : int.MaxValue,
                link.CourseTask.Post != null ? link.CourseTask.Post.Title : null))
            .ToListAsync(cancellationToken);

        if (links.Count == 0)
        {
            return StudentJournalData.Empty;
        }

        var taskIds = links.Select(link => link.TaskId).Distinct().ToList();

        var submissions = await dbContext.TaskSubmissions
            .AsNoTracking()
            .Where(submission => submission.StudentId == studentId && taskIds.Contains(submission.TaskId))
            .OrderByDescending(submission => submission.SubmittedAt)
            .ThenByDescending(submission => submission.Id)
            .Select(submission => new SubmissionRow(
                submission.Id,
                submission.TaskId,
                submission.Status,
                submission.SubmittedAt,
                submission.Score,
                submission.IsAfterRevision,
                submission.FileName,
                submission.SizeBytes))
            .ToListAsync(cancellationToken);

        // Запрос упорядочен по убыванию даты, поэтому первая строка задания — последняя попытка.
        var latest = new Dictionary<int, SubmissionRow>();
        foreach (var submission in submissions)
        {
            latest.TryAdd(submission.TaskId, submission);
        }

        var entries = links
            .OrderBy(link => link.SubjectSort)
            .ThenBy(link => link.SubjectTitle, StringComparer.CurrentCulture)
            .ThenBy(link => link.TopicTitle, StringComparer.CurrentCulture)
            .ThenBy(link => link.TaskTitle, StringComparer.CurrentCulture)
            .ThenBy(link => link.TaskId)
            .Select(link =>
            {
                latest.TryGetValue(link.TaskId, out var submission);
                return new JournalEntry(
                    link.TaskId,
                    link.SubjectId,
                    link.SubjectTitle,
                    link.SubjectIcon,
                    link.TopicTitle,
                    link.TaskTitle,
                    link.Kind,
                    link.MaxScore,
                    link.Deadline,
                    link.IsOpen,
                    submission?.Id,
                    submission?.Status,
                    submission?.SubmittedAt,
                    submission?.Score,
                    submission?.IsAfterRevision ?? false,
                    submission?.FileName,
                    submission?.SizeBytes);
            })
            .ToList();

        return StudentJournalData.FromEntries(entries);
    }

    /// <summary>Может ли сотрудник открыть страницу успеваемости студента.</summary>
    public async Task<bool> CanStaffViewStudentAsync(
        UserScope scope,
        string studentId,
        int? studentGroupId,
        CancellationToken cancellationToken = default)
    {
        if (scope.IsAdmin)
        {
            return true;
        }

        if (!scope.IsTeacher || string.IsNullOrEmpty(scope.UserId))
        {
            return false;
        }

        var teacherId = scope.UserId;

        var hasSubmission = await dbContext.TaskSubmissions
            .AsNoTracking()
            .AnyAsync(
                submission => submission.StudentId == studentId && submission.CourseTask!.TeacherId == teacherId,
                cancellationToken);

        if (hasSubmission)
        {
            return true;
        }

        return studentGroupId is int groupId
            && await dbContext.TaskGroups
                .AsNoTracking()
                .AnyAsync(
                    link => link.GroupId == groupId && link.CourseTask!.TeacherId == teacherId,
                    cancellationToken);
    }

    private sealed record LinkRow(
        int TaskId,
        string TaskTitle,
        CourseTaskKind Kind,
        int MaxScore,
        bool IsOpen,
        DateTimeOffset? Deadline,
        int? SubjectId,
        string? SubjectTitle,
        string? SubjectIcon,
        int SubjectSort,
        string? TopicTitle);

    private sealed record SubmissionRow(
        int Id,
        int TaskId,
        SubmissionStatus Status,
        DateTimeOffset SubmittedAt,
        int? Score,
        bool IsAfterRevision,
        string FileName,
        long SizeBytes);
}
