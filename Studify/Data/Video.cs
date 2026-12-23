namespace Studify.Data;

/// <summary>Видеоролик раздела: загруженный файл, заголовок и описание; может быть привязан к посту.</summary>
public class Video
{
    public int Id { get; set; }

    public int SectionId { get; set; }

    public Section? Section { get; set; }

    /// <summary>Необязательная привязка к посту того же раздела.</summary>
    public int? PostId { get; set; }

    public Post? Post { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string StoredName { get; set; } = string.Empty;

    public string ContentType { get; set; } = "video/mp4";

    public long SizeBytes { get; set; }

    public DateTimeOffset UploadedAt { get; set; }

    public string AuthorId { get; set; } = string.Empty;

    public ApplicationUser? Author { get; set; }
}
