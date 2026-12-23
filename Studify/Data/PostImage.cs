namespace Studify.Data;

/// <summary>Изображение шага. Файл лежит в App_Data/post-images, в БД — только метаданные.</summary>
public class PostImage
{
    public int Id { get; set; }

    public int PostStepId { get; set; }

    public PostStep? PostStep { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string StoredName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }
}
