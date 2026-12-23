using Microsoft.EntityFrameworkCore;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class VisibilityExtensionsTests
{
    private static readonly UserScope Admin = new("admin", "Администратор", null, null, true, false, false);
    private static readonly UserScope Teacher1 = new("t1", "Иванов", null, null, false, true, false);
    private static readonly UserScope Teacher2 = new("t2", "Петров", null, null, false, true, false);
    private static readonly UserScope StudentG1 = new("s1", "Студент 1", "Группа 1", 1, false, false, true);
    private static readonly UserScope StudentNoGroup = new("s2", "Студент без группы", null, null, false, false, true);

    private static async Task<ApplicationDbContext> SeedAsync()
    {
        var db = TestDb.Create();
        db.Groups.AddRange(new Group { Id = 1, Name = "Группа 1" }, new Group { Id = 2, Name = "Группа 2" });
        db.Users.AddRange(
            TestDb.User("t1", "Иванов"),
            TestDb.User("t2", "Петров"),
            TestDb.User("s1", "Студент 1", 1),
            TestDb.User("s2", "Студент без группы", null));
        db.Sections.AddRange(
            new Section { Id = 1, Title = "Открытый", OwnerId = "t1", VisibleToAllGroups = true, SortOrder = 1 },
            new Section { Id = 2, Title = "Для группы 1", OwnerId = "t1", VisibleToAllGroups = false, SortOrder = 2 },
            new Section { Id = 3, Title = "Для группы 2", OwnerId = "t2", VisibleToAllGroups = false, SortOrder = 3 },
            new Section { Id = 4, Title = "Чужой открытый", OwnerId = "t2", VisibleToAllGroups = true, SortOrder = 4 });
        db.SectionGroups.AddRange(
            new SectionGroup { SectionId = 2, GroupId = 1 },
            new SectionGroup { SectionId = 3, GroupId = 2 });
        db.Posts.AddRange(
            new Post { Id = 1, SectionId = 1, AuthorId = "t1", Title = "Опубликованная", Summary = "", Content = "", Status = PostStatus.Published },
            new Post { Id = 2, SectionId = 1, AuthorId = "t1", Title = "Черновик", Summary = "", Content = "", Status = PostStatus.Draft },
            new Post { Id = 3, SectionId = 2, AuthorId = "t1", Title = "Для Г1", Summary = "", Content = "", Status = PostStatus.Published },
            new Post { Id = 4, SectionId = 3, AuthorId = "t2", Title = "Для Г2", Summary = "", Content = "", Status = PostStatus.Published });
        db.Videos.AddRange(
            new Video { Id = 1, SectionId = 1, AuthorId = "t1", Title = "Видео 1", Description = "", FileName = "a.mp4", StoredName = "a", ContentType = "video/mp4", SizeBytes = 1, UploadedAt = DateTimeOffset.UtcNow },
            new Video { Id = 2, SectionId = 3, AuthorId = "t2", Title = "Видео 2", Description = "", FileName = "b.mp4", StoredName = "b", ContentType = "video/mp4", SizeBytes = 1, UploadedAt = DateTimeOffset.UtcNow });
        db.CourseTasks.AddRange(
            new CourseTask { Id = 1, Title = "Без темы", TeacherId = "t1", PostId = null, MaxScore = 10 },
            new CourseTask { Id = 2, Title = "Открытая тема", TeacherId = "t1", PostId = 1, MaxScore = 10 },
            new CourseTask { Id = 3, Title = "Тема Г1", TeacherId = "t1", PostId = 3, MaxScore = 10 },
            new CourseTask { Id = 4, Title = "Тема Г2", TeacherId = "t2", PostId = 4, MaxScore = 10 });
        db.TaskGroups.AddRange(
            new TaskGroup { TaskId = 1, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 2, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 3, GroupId = 1, IsOpen = true },
            new TaskGroup { TaskId = 4, GroupId = 1, IsOpen = true });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task VisibleSections_DependsOnRoleAndGroups()
    {
        await using var db = await SeedAsync();

        Assert.Equal([1, 2, 3, 4], await db.Sections.VisibleSections(Admin).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync());
        Assert.Equal([1, 2], await db.Sections.VisibleSections(Teacher1).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync());
        Assert.Equal([3, 4], await db.Sections.VisibleSections(Teacher2).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync());
        Assert.Equal([1, 2, 4], await db.Sections.VisibleSections(StudentG1).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync());
        Assert.Equal([1, 4], await db.Sections.VisibleSections(StudentNoGroup).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync());
    }

    [Fact]
    public async Task VisiblePosts_HidesDraftsAndForeignSections()
    {
        await using var db = await SeedAsync();

        Assert.Equal(4, await db.Posts.VisiblePosts(Admin).CountAsync());
        Assert.Equal([1, 2, 3], await db.Posts.VisiblePosts(Teacher1).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());
        Assert.Equal([4], await db.Posts.VisiblePosts(Teacher2).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());
        Assert.Equal([1, 3], await db.Posts.VisiblePosts(StudentG1).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());
        Assert.Equal([1], await db.Posts.VisiblePosts(StudentNoGroup).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());
    }

    [Fact]
    public async Task VisibleVideos_UsesSectionVisibilityAndAuthor()
    {
        await using var db = await SeedAsync();

        Assert.Equal([1, 2], await db.Videos.VisibleVideos(Admin).OrderBy(v => v.Id).Select(v => v.Id).ToListAsync());
        Assert.Equal([1], await db.Videos.VisibleVideos(Teacher1).Select(v => v.Id).ToListAsync());
        Assert.Equal([2], await db.Videos.VisibleVideos(Teacher2).Select(v => v.Id).ToListAsync());
        Assert.Equal([1], await db.Videos.VisibleVideos(StudentG1).Select(v => v.Id).ToListAsync());
        Assert.Equal([1], await db.Videos.VisibleVideos(StudentNoGroup).Select(v => v.Id).ToListAsync());
    }

    [Fact]
    public async Task ManagedTasks_OnlyOwnForTeacherAndNoneForStudent()
    {
        await using var db = await SeedAsync();

        Assert.Equal(4, await db.CourseTasks.ManagedTasks(Admin).CountAsync());
        Assert.Equal([1, 2, 3], await db.CourseTasks.ManagedTasks(Teacher1).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync());
        Assert.Equal([4], await db.CourseTasks.ManagedTasks(Teacher2).Select(t => t.Id).ToListAsync());
        Assert.Empty(await db.CourseTasks.ManagedTasks(StudentG1).ToListAsync());
    }

    [Fact]
    public async Task StudentTaskGroups_HidesTasksFromInvisibleSections()
    {
        await using var db = await SeedAsync();

        var visibleTasks = await db.TaskGroups
            .StudentTaskGroups(StudentG1)
            .Select(link => link.TaskId)
            .OrderBy(id => id)
            .ToListAsync();

        Assert.Equal([1, 2, 3], visibleTasks);
        Assert.Empty(await db.TaskGroups.StudentTaskGroups(StudentNoGroup).ToListAsync());
    }

    [Fact]
    public async Task CanManage_ChecksOwnershipAndAdmin()
    {
        await using var db = await SeedAsync();
        var section = await db.Sections.SingleAsync(s => s.Id == 1);
        var post = await db.Posts.SingleAsync(p => p.Id == 1);
        var task = await db.CourseTasks.SingleAsync(t => t.Id == 1);
        var video = await db.Videos.SingleAsync(v => v.Id == 1);

        Assert.True(Admin.CanManageSection(section));
        Assert.True(Teacher1.CanManageSection(section));
        Assert.False(Teacher2.CanManageSection(section));
        Assert.False(StudentG1.CanManageSection(section));

        Assert.True(Teacher1.CanManagePost(post));
        Assert.False(Teacher2.CanManagePost(post));
        Assert.True(Teacher1.CanManageTask(task));
        Assert.False(Teacher2.CanManageTask(task));
        Assert.True(Teacher1.CanManageVideo(video));
        Assert.False(Teacher2.CanManageVideo(video));
    }
}
