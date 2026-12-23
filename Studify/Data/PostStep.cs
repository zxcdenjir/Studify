namespace Studify.Data;

/// <summary>Шаг пошаговой инструкции внутри поста.</summary>
public class PostStep
{
    public int Id { get; set; }

    public int PostId { get; set; }

    public Post? Post { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    /// <summary>Порядок шага в посте. Первый шаг — 1.</summary>
    public int SortOrder { get; set; }

    public ICollection<PostImage> Images { get; set; } = [];
}
