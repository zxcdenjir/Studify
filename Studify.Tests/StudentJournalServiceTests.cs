using Microsoft.EntityFrameworkCore;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class StudentJournalServiceTests
{
    private static DateTimeOffset Utc(int day) => new(2026, 1, day, 12, 0, 0, TimeSpan.Zero);

    private static async Task<ApplicationDbContext> SeedAsync()
    {
        var db = TestDb.Create();
        db.Groups.AddRange(new Group { Id = 1, Name = "ИВ1-23-1" }, new Group { Id = 2, Name = "ИВ1-24-1" });
        db.Sections.AddRange(
            new Section { Id = 1, Title = "Математика", Icon = "sigma", OwnerId = "t1", VisibleToAllGroups = true, SortOrder = 1 },
            new Section { Id = 2, Title = "Скрытый предмет", Icon = "book", OwnerId = "t2", VisibleToAllGroups = false, SortOrder = 2 });
        db.Users.AddRange(
            TestDb.User("t1", "Иванов"),
            TestDb.User("t2", "Петров"),
            TestDb.User("s1", "Студент", 1));
        db.Posts.AddRange(
            new Post { Id = 1, SectionId = 1, AuthorId = "t1", Title = "Тема 1", Summary = "", Content = "", Status = PostStatus.Published },
            new Post { Id = 2, SectionId = 2, AuthorId = "t2", Title = "Скрытая тема", Summary = "", Content = "", Status = PostStatus.Published });
        db.CourseTasks.AddRange(
            new CourseTask { Id = 1, Title = "Задача A", TeacherId = "t1", PostId = 1, MaxScore = 10 },
            new CourseTask { Id = 2, Title = "Задача B", TeacherId = "t1", PostId = 1, MaxScore = 10 },
            new CourseTask { Id = 3, Title = "Задача C", TeacherId = "t2", PostId = 1, MaxScore = 10 },
            new CourseTask { Id = 4, Title = "Скрытая задача", TeacherId = "t2", PostId = 2, MaxScore = 10 });
        db.TaskGroups.AddRange(
            new TaskGroup { TaskId = 1, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 2, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 3, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 4, GroupId = 1, IsOpen = true });
        db.TaskSubmissions.AddRange(
            new TaskSubmission { Id = 1, TaskId = 1, StudentId = "s1", FileName = "old.pdf", StoredName = "old", ContentType = "application/pdf", SizeBytes = 1, SubmittedAt = Utc(1), Status = SubmissionStatus.Reviewed, Score = 9, ReviewedAt = Utc(1) },
            new TaskSubmission { Id = 2, TaskId = 1, StudentId = "s1", FileName = "new.pdf", StoredName = "new", ContentType = "application/pdf", SizeBytes = 1, SubmittedAt = Utc(3), Status = SubmissionStatus.NeedsRevision, Feedback = "Доработать" },
            new TaskSubmission { Id = 3, TaskId = 2, StudentId = "s1", FileName = "b.pdf", StoredName = "b", ContentType = "application/pdf", SizeBytes = 1, SubmittedAt = Utc(2), Status = SubmissionStatus.Reviewed, Score = 8, ReviewedAt = Utc(2) },
            new TaskSubmission { Id = 4, TaskId = 3, StudentId = "s1", FileName = "c.pdf", StoredName = "c", ContentType = "application/pdf", SizeBytes = 1, SubmittedAt = Utc(2), Status = SubmissionStatus.Reviewed, Score = 7, ReviewedAt = Utc(2) });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task LoadAsync_GroupsBySubjectAndUsesLatestAttempt()
    {
        await using var db = await SeedAsync();
        var service = new StudentJournalService(db);

        var data = await service.LoadAsync("s1", 1);

        Assert.Equal(3, data.Total);
        Assert.Equal(3, data.Submitted);
        Assert.Equal(2, data.Reviewed);
        Assert.Equal(1, data.Revision);
        Assert.Equal(0, data.Pending);
        Assert.Equal(0, data.NotSubmitted);
        var subject = Assert.Single(data.Subjects);
        Assert.Equal("Математика", subject.Title);
        Assert.Equal(3, subject.Total);
        Assert.Equal(3, subject.Submitted);
        Assert.Equal(2, subject.Reviewed);
        Assert.Equal(1, subject.Revision);
        Assert.Equal(100, subject.SubmittedPercent);
        Assert.NotNull(subject.Average);
        Assert.Equal(75, subject.Average!.Percent, 3);

        var latest = data.Entries.Single(entry => entry.TaskId == 1);
        Assert.Equal(SubmissionStatus.NeedsRevision, latest.Status);
        Assert.False(latest.HasScore);
        Assert.Null(latest.Percent);
        Assert.True(latest.CanSubmit);

        var taskB = data.Entries.Single(entry => entry.TaskId == 2);
        Assert.Equal(80, taskB.Percent!.Value, 3);
        Assert.True(taskB.HasScore);
        Assert.False(taskB.CanSubmit);
    }

    [Fact]
    public async Task LoadAsync_TeacherFilterReturnsOnlyTeachersTasks()
    {
        await using var db = await SeedAsync();
        var service = new StudentJournalService(db);

        var teacher1 = await service.LoadAsync("s1", 1, "t1");
        var teacher2 = await service.LoadAsync("s1", 1, "t2");

        Assert.Equal([1, 2], teacher1.Entries.Select(e => e.TaskId).OrderBy(id => id).ToList());
        Assert.Equal([3], teacher2.Entries.Select(e => e.TaskId).OrderBy(id => id).ToList());
    }

    [Fact]
    public async Task LoadAsync_ReturnsEmptyWithoutGroup()
    {
        await using var db = await SeedAsync();
        var service = new StudentJournalService(db);

        var data = await service.LoadAsync("s1", null);

        Assert.True(data.IsEmpty);
        Assert.Empty(data.Subjects);
    }

    [Fact]
    public async Task LoadAsync_ExcludesHiddenSection()
    {
        await using var db = await SeedAsync();
        var service = new StudentJournalService(db);

        var data = await service.LoadAsync("s1", 1);

        Assert.DoesNotContain(data.Entries, entry => entry.TaskId == 4);
    }

    [Fact]
    public async Task CanStaffViewStudent_ChecksAdminTeacherAndGroup()
    {
        await using var db = await SeedAsync();
        var service = new StudentJournalService(db);
        var admin = new UserScope("admin", "Админ", null, null, true, false, false);
        var teacher1 = new UserScope("t1", "Иванов", null, null, false, true, false);
        var teacher2 = new UserScope("t2", "Петров", null, null, false, true, false);
        var teacher3 = new UserScope("t3", "Сидоров", null, null, false, true, false);

        Assert.True(await service.CanStaffViewStudentAsync(admin, "s1", 1));
        Assert.True(await service.CanStaffViewStudentAsync(teacher1, "s1", 1));
        Assert.True(await service.CanStaffViewStudentAsync(teacher2, "s1", 1));
        Assert.False(await service.CanStaffViewStudentAsync(teacher3, "s1", 1));
        // У преподавателя есть сдача студента по своему заданию — доступ есть даже без группы.
        Assert.True(await service.CanStaffViewStudentAsync(teacher1, "s1", null));
        Assert.False(await service.CanStaffViewStudentAsync(teacher3, "s1", null));
    }
}
