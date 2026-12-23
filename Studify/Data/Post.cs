namespace Studify.Data;

/// <summary>Статус поста: черновик виден только преподавателям, опубликованный — всем.</summary>
public enum PostStatus
{
    Draft = 0,
    Published = 1
}

/// <summary>Пост раздела: заголовок, краткое описание, основной текст и пошаговая инструкция.</summary>
public class Post
{
    public int Id { get; set; }

    public int SectionId { get; set; }

    public Section? Section { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Краткое описание для списков и карточек.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Основной текст поста до пошаговой инструкции.</summary>
    public string Content { get; set; } = string.Empty;

    public PostStatus Status { get; set; } = PostStatus.Draft;

    public string AuthorId { get; set; } = string.Empty;

    public ApplicationUser? Author { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Момент первой публикации; у черновика пустой.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    public ICollection<PostStep> Steps { get; set; } = [];

    public ICollection<Video> Videos { get; set; } = [];

    public ICollection<CourseTask> Tasks { get; set; } = [];
}
