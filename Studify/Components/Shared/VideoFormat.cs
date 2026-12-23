namespace Studify.Components.Shared;

/// <summary>Подписи видеоролика: формат по расширению и размер файла.</summary>
public static class VideoFormat
{
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
        _ => $"{bytes / (1024.0 * 1024.0):0.#} МБ"
    };

    public static string Extension(string fileName)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.');
        return string.IsNullOrEmpty(extension) ? "VIDEO" : extension.ToUpperInvariant();
    }
}
