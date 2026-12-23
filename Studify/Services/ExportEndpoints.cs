using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

/// <summary>Формирует CSV с BOM и разделителем «;» — удобно открывать в русском Excel.</summary>
public static class CsvExport
{
    public static byte[] Build(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var builder = new StringBuilder();
        builder.Append(string.Join(';', header.Select(Escape))).Append("\r\n");

        foreach (var row in rows)
        {
            builder.Append(string.Join(';', row.Select(Escape))).Append("\r\n");
        }

        var body = Encoding.UTF8.GetBytes(builder.ToString());
        var preamble = Encoding.UTF8.GetPreamble();
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        return text.Contains(';') || text.Contains('"') || text.Contains('\n') || text.Contains('\r')
            ? $"\"{text.Replace("\"", "\"\"")}\""
            : text;
    }
}

public static class ExportEndpoints
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly string[] JournalHeader =
    [
        "Студент", "Группа", "Предмет", "Тема", "Тип", "Задание",
        "Дедлайн", "Дата сдачи", "Статус", "Оценка", "Макс. балл", "Процент"
    ];

    private static readonly string[] PerformanceHeader =
    [
        "Студент", "Группа", "Заданий", "Сдано", "Проверено", "На проверке",
        "На доработке", "Средний балл, %", "Средний балл"
    ];

    public static void MapExportEndpoints(this WebApplication app)
    {
        // Журнал текущего студента.
        app.MapGet("/cabinet/journal.csv", async (
            HttpContext httpContext,
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext dbContext,
            StudentJournalService journalService,
            CancellationToken cancellationToken) =>
        {
            var user = await userManager.GetUserAsync(httpContext.User);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            var data = await journalService.LoadAsync(
                user.Id,
                user.GroupId,
                cancellationToken: cancellationToken);
            var groupName = user.GroupId is int groupId
                ? await dbContext.Groups.AsNoTracking()
                    .Where(group => group.Id == groupId)
                    .Select(group => group.Name)
                    .FirstOrDefaultAsync(cancellationToken) ?? "Без группы"
                : "Без группы";
            var studentName = string.IsNullOrWhiteSpace(user.FullName) ? "Студент" : user.FullName;
            var rows = data.Entries
                .Select(entry => JournalRow(studentName, groupName, entry))
                .ToList();

            return Results.File(
                CsvExport.Build(JournalHeader, rows),
                "text/csv; charset=utf-8",
                $"journal-{DateTime.Now:yyyyMMdd}.csv");
        }).RequireAuthorization();

        // Журнал выбранного студента с теми же фильтрами, что на странице успеваемости.
        app.MapGet("/performance/students/{studentId}/export.csv", async (
            string studentId,
            HttpContext httpContext,
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            UserScopeService scopeService,
            StudentJournalService journalService,
            CancellationToken cancellationToken) =>
        {
            var scope = await scopeService.GetAsync(httpContext.User);
            if (!scope.IsStaff)
            {
                return Results.Forbid();
            }

            var student = await dbContext.Users
                .AsNoTracking()
                .Where(user => user.Id == studentId)
                .Select(user => new
                {
                    user.Id,
                    user.FullName,
                    user.GroupId,
                    GroupName = user.Group != null ? user.Group.Name : "Без группы"
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (student is null)
            {
                return Results.NotFound();
            }

            var studentEntity = await userManager.FindByIdAsync(student.Id);
            if (studentEntity is null || !await userManager.IsInRoleAsync(studentEntity, ApplicationRoles.Student))
            {
                return Results.NotFound();
            }

            if (!await journalService.CanStaffViewStudentAsync(scope, student.Id, student.GroupId, cancellationToken))
            {
                return Results.Forbid();
            }

            var fullData = await journalService.LoadAsync(
                student.Id,
                student.GroupId,
                scope.IsAdmin ? null : scope.UserId,
                cancellationToken);

            var query = httpContext.Request.Query;
            int? subjectId = int.TryParse(query["subject"], out var subjectValue) && subjectValue >= 0
                ? subjectValue
                : null;
            int? taskId = int.TryParse(query["task"], out var taskValue) && taskValue > 0
                ? taskValue
                : null;
            var statusFilter = query["status"].ToString() is { Length: > 0 } statusValue
                && statusValue is "none" or "submitted" or "reviewed" or "revision"
                    ? statusValue
                    : null;
            int? period = int.TryParse(query["period"], out var periodValue) && periodValue is 30 or 90
                ? periodValue
                : null;
            DateTimeOffset? cutoff = period is int days ? DateTimeOffset.UtcNow.AddDays(-days) : null;

            var entries = fullData.Entries
                .Where(entry => subjectId is not int subject
                        || (subject == 0 ? entry.SubjectId is null : entry.SubjectId == subject))
                .Where(entry => taskId is not int task || entry.TaskId == task)
                .Where(entry => MatchesStatus(entry.Status, statusFilter))
                .Where(entry => cutoff is not { } periodStart
                        || (entry.SubmittedAt is { } submittedAt && submittedAt >= periodStart))
                .ToList();

            var studentName = string.IsNullOrWhiteSpace(student.FullName) ? "Студент" : student.FullName;
            var rows = entries
                .Select(entry => JournalRow(studentName, student.GroupName, entry))
                .ToList();

            return Results.File(
                CsvExport.Build(JournalHeader, rows),
                "text/csv; charset=utf-8",
                $"performance-student-{DateTime.Now:yyyyMMdd}.csv");
        }).RequireAuthorization(ApplicationPolicies.StaffOnly);

        // Сводная ведомость по студентам (с фильтрами по группе и заданию).
        app.MapGet("/performance/export.csv", async (
            HttpContext httpContext,
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            UserScopeService scopeService,
            CancellationToken cancellationToken) =>
        {
            var scope = await scopeService.GetAsync(httpContext.User);
            if (!scope.IsStaff)
            {
                return Results.Forbid();
            }

            var query = httpContext.Request.Query;
            int? groupIdFilter = int.TryParse(query["group"], out var groupValue) && groupValue > 0
                ? groupValue
                : null;
            int? taskIdFilter = int.TryParse(query["task"], out var taskValue) && taskValue > 0
                ? taskValue
                : null;

            var tasks = await dbContext.CourseTasks
                .AsNoTracking()
                .ManagedTasks(scope)
                .OrderBy(task => task.Title)
                .ThenBy(task => task.Id)
                .Select(task => new TaskBrief(task.Id, task.Title, task.MaxScore))
                .ToListAsync(cancellationToken);

            if (taskIdFilter is int selectedTaskId && tasks.All(task => task.Id != selectedTaskId))
            {
                taskIdFilter = null;
            }

            if (taskIdFilter is int taskIdFilterValue)
            {
                tasks = tasks.Where(task => task.Id == taskIdFilterValue).ToList();
            }

            var taskLookup = tasks.ToDictionary(task => task.Id);
            var taskIds = tasks.Select(task => task.Id).ToList();
            var groups = await dbContext.Groups
                .AsNoTracking()
                .OrderBy(group => group.Name)
                .ToDictionaryAsync(group => group.Id, group => group.Name, cancellationToken);

            if (groupIdFilter is int selectedGroupId && !groups.ContainsKey(selectedGroupId))
            {
                groupIdFilter = null;
            }

            var students = (await userManager.GetUsersInRoleAsync(ApplicationRoles.Student))
                .Where(student => groupIdFilter is null || student.GroupId == groupIdFilter)
                .Select(student => new StudentInfo(
                    student.Id,
                    string.IsNullOrWhiteSpace(student.FullName) ? "Без имени" : student.FullName,
                    student.GroupId,
                    student.GroupId is int groupId
                        ? groups.GetValueOrDefault(groupId, "Группа не найдена")
                        : "Без группы"))
                .OrderBy(student => student.GroupName, StringComparer.CurrentCulture)
                .ThenBy(student => student.Name, StringComparer.CurrentCulture)
                .ThenBy(student => student.Id, StringComparer.Ordinal)
                .ToList();

            var assignments = taskIds.Count == 0
                ? []
                : await dbContext.TaskGroups
                    .AsNoTracking()
                    .Where(link => taskIds.Contains(link.TaskId))
                    .Select(link => new Assignment(link.TaskId, link.GroupId))
                    .ToListAsync(cancellationToken);

            var assignmentsByGroup = assignments
                .GroupBy(link => link.GroupId)
                .ToDictionary(group => group.Key, group => group.Select(link => link.TaskId).ToHashSet());

            var studentIds = students.Select(student => student.Id).ToList();
            var attempts = taskIds.Count == 0 || studentIds.Count == 0
                ? []
                : await dbContext.TaskSubmissions
                    .AsNoTracking()
                    .Where(submission => taskIds.Contains(submission.TaskId)
                        && studentIds.Contains(submission.StudentId))
                    .OrderByDescending(submission => submission.SubmittedAt)
                    .ThenByDescending(submission => submission.Id)
                    .Select(submission => new Attempt(
                        submission.TaskId,
                        submission.StudentId,
                        submission.Status,
                        submission.Score))
                    .ToListAsync(cancellationToken);

            // Запрос упорядочен по убыванию даты, поэтому первая попытка в группе — последняя.
            var latestAttempts = new Dictionary<(int TaskId, string StudentId), Attempt>();
            foreach (var attempt in attempts)
            {
                latestAttempts.TryAdd((attempt.TaskId, attempt.StudentId), attempt);
            }

            var rows = new List<IReadOnlyList<string?>>();
            foreach (var student in students)
            {
                var groupTaskIds = student.GroupId is int groupId
                    && assignmentsByGroup.TryGetValue(groupId, out var assigned)
                        ? assigned
                        : [];
                var total = groupTaskIds.Count;
                var submitted = 0;
                var reviewed = 0;
                var pending = 0;
                var revision = 0;
                var results = new List<(int Score, int MaxScore)>();

                foreach (var groupTaskId in groupTaskIds)
                {
                    if (!latestAttempts.TryGetValue((groupTaskId, student.Id), out var attempt))
                    {
                        continue;
                    }

                    submitted++;
                    switch (attempt.Status)
                    {
                        case SubmissionStatus.Submitted:
                            pending++;
                            break;
                        case SubmissionStatus.Reviewed:
                            reviewed++;
                            if (attempt.Score is int score
                                && taskLookup.TryGetValue(groupTaskId, out var task)
                                && task.MaxScore > 0)
                            {
                                results.Add((score, task.MaxScore));
                            }

                            break;
                        case SubmissionStatus.NeedsRevision:
                            revision++;
                            break;
                    }
                }

                var average = GradeMath.Average(results);
                rows.Add(
                [
                    student.Name,
                    student.GroupName,
                    total.ToString(CultureInfo.InvariantCulture),
                    submitted.ToString(CultureInfo.InvariantCulture),
                    reviewed.ToString(CultureInfo.InvariantCulture),
                    pending.ToString(CultureInfo.InvariantCulture),
                    revision.ToString(CultureInfo.InvariantCulture),
                    average is null ? "" : GradeMath.PercentInt(average).ToString(CultureInfo.InvariantCulture),
                    GradeMath.ScoreLabel(average)
                ]);
            }

            return Results.File(
                CsvExport.Build(PerformanceHeader, rows),
                "text/csv; charset=utf-8",
                $"performance-{DateTime.Now:yyyyMMdd}.csv");
        }).RequireAuthorization(ApplicationPolicies.StaffOnly);
    }

    private static IReadOnlyList<string?> JournalRow(string studentName, string groupName, JournalEntry entry) =>
    [
        studentName,
        groupName,
        entry.SubjectTitle ?? "Без предмета",
        entry.TopicTitle ?? "Без темы",
        entry.Kind == CourseTaskKind.PracticalWork ? "Практическая работа" : "Задание",
        entry.TaskTitle,
        entry.Deadline is { } deadline
            ? deadline.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Ru)
            : "",
        entry.SubmittedAt is { } submittedAt
            ? submittedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Ru)
            : "",
        StatusLabel(entry.Status),
        entry.Score?.ToString(CultureInfo.InvariantCulture) ?? "",
        entry.MaxScore.ToString(CultureInfo.InvariantCulture),
        entry.Percent is { } percent ? percent.ToString("0.#", Ru) : ""
    ];

    private static bool MatchesStatus(SubmissionStatus? status, string? filter) => filter switch
    {
        "none" => status is null,
        "submitted" => status == SubmissionStatus.Submitted,
        "reviewed" => status == SubmissionStatus.Reviewed,
        "revision" => status == SubmissionStatus.NeedsRevision,
        _ => true
    };

    private static string StatusLabel(SubmissionStatus? status) => status switch
    {
        SubmissionStatus.Submitted => "На проверке",
        SubmissionStatus.Reviewed => "Проверено",
        SubmissionStatus.NeedsRevision => "На доработке",
        _ => "Не сдано"
    };

    private sealed record TaskBrief(int Id, string Title, int MaxScore);

    private sealed record StudentInfo(string Id, string Name, int? GroupId, string GroupName);

    private sealed record Assignment(int TaskId, int GroupId);

    private sealed record Attempt(int TaskId, string StudentId, SubmissionStatus Status, int? Score);
}
