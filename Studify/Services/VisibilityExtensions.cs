using Studify.Data;

namespace Studify.Services;

/// <summary>
/// Правила видимости: преподаватель работает только со своими сущностями,
/// администратор видит всё, студент — предметы своей группы и только опубликованное.
/// </summary>
public static class VisibilityExtensions
{
    public static IQueryable<Section> VisibleSections(this IQueryable<Section> query, UserScope scope)
    {
        if (scope.IsAdmin)
        {
            return query;
        }

        if (scope.IsTeacher)
        {
            return query.Where(section => section.OwnerId == scope.UserId);
        }

        var groupId = scope.GroupId;
        return query.Where(section =>
            section.VisibleToAllGroups
            || (groupId != null && section.GroupVisibility.Any(link => link.GroupId == groupId)));
    }

    public static IQueryable<Post> VisiblePosts(this IQueryable<Post> query, UserScope scope)
    {
        if (scope.IsAdmin)
        {
            return query;
        }

        if (scope.IsTeacher)
        {
            return query.Where(post => post.AuthorId == scope.UserId);
        }

        var groupId = scope.GroupId;
        return query.Where(post =>
            post.Status == PostStatus.Published
            && (post.Section!.VisibleToAllGroups
                || (groupId != null && post.Section.GroupVisibility.Any(link => link.GroupId == groupId))));
    }

    public static IQueryable<Video> VisibleVideos(this IQueryable<Video> query, UserScope scope)
    {
        if (scope.IsAdmin)
        {
            return query;
        }

        if (scope.IsTeacher)
        {
            return query.Where(video => video.AuthorId == scope.UserId);
        }

        var groupId = scope.GroupId;
        return query.Where(video =>
            video.Section!.VisibleToAllGroups
            || (groupId != null && video.Section.GroupVisibility.Any(link => link.GroupId == groupId)));
    }

    /// <summary>Задания, которыми управляет сотрудник (преподаватель — только своими).</summary>
    public static IQueryable<CourseTask> ManagedTasks(this IQueryable<CourseTask> query, UserScope scope)
    {
        if (scope.IsAdmin)
        {
            return query;
        }

        if (scope.IsTeacher)
        {
            return query.Where(task => task.TeacherId == scope.UserId);
        }

        return query.Where(task => false);
    }

    /// <summary>Назначения заданий группе студента с учётом видимости предмета.</summary>
    public static IQueryable<TaskGroup> StudentTaskGroups(this IQueryable<TaskGroup> query, UserScope scope)
    {
        if (scope.GroupId is not int groupId)
        {
            return query.Where(link => false);
        }

        return query.Where(link =>
            link.GroupId == groupId
            && (link.CourseTask!.Post == null
                || link.CourseTask.Post.Section!.VisibleToAllGroups
                || link.CourseTask.Post.Section.GroupVisibility.Any(groupLink => groupLink.GroupId == groupId)));
    }

    public static bool CanManageSection(this UserScope scope, Section section) =>
        scope.IsAdmin || (scope.IsTeacher && section.OwnerId == scope.UserId);

    public static bool CanManagePost(this UserScope scope, Post post) =>
        scope.IsAdmin || (scope.IsTeacher && post.AuthorId == scope.UserId);

    public static bool CanManageTask(this UserScope scope, CourseTask task) =>
        scope.IsAdmin || (scope.IsTeacher && task.TeacherId == scope.UserId);

    public static bool CanManageVideo(this UserScope scope, Video video) =>
        scope.IsAdmin || (scope.IsTeacher && video.AuthorId == scope.UserId);

    public static string KindLabel(this CourseTask task) =>
        task.Kind == CourseTaskKind.PracticalWork ? "Практическая работа" : "Задание";
}
