namespace Studify.Services;

// Загруженные файлы лежат на диске вне wwwroot. Наружу они отдаются только
// через endpoints с проверкой доступа, а не по прямой ссылке.
public sealed class UploadedFileStorage(IWebHostEnvironment environment)
{
    // Размеры и количество файлов задаются в настройках SystemSetting.
    public static readonly string[] AllowedPostImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];
    public static readonly string[] AllowedVideoExtensions = [".mp4", ".webm", ".m4v", ".ogv"];

    private const string TaskFilesFolder = "task-files";
    private const string SubmissionFilesFolder = "submission-files";
    private const string PostImagesFolder = "post-images";
    private const string VideosFolder = "videos";

    private readonly string root = StudifyDataDirectory.Resolve(environment);

    public string GetTaskFilePath(string storedName) =>
        Path.Combine(root, TaskFilesFolder, storedName);

    public string GetSubmissionFilePath(string storedName) =>
        Path.Combine(root, SubmissionFilesFolder, storedName);

    public Task<StoredFile> SaveTaskFileAsync(IFormFile file, CancellationToken cancellationToken = default) =>
        SaveAsync(file, TaskFilesFolder, cancellationToken);

    public Task<StoredFile> SaveSubmissionAsync(IFormFile file, CancellationToken cancellationToken = default) =>
        SaveAsync(file, SubmissionFilesFolder, cancellationToken);

    public string GetPostImagePath(string storedName) =>
        Path.Combine(root, PostImagesFolder, storedName);

    public Task<StoredFile> SavePostImageAsync(IFormFile file, CancellationToken cancellationToken = default) =>
        SaveAsync(file, PostImagesFolder, cancellationToken);

    public void DeleteTaskFile(string storedName) => Delete(TaskFilesFolder, storedName);

    public void DeleteSubmission(string storedName) => Delete(SubmissionFilesFolder, storedName);

    public void DeletePostImage(string storedName) => Delete(PostImagesFolder, storedName);

    public string GetVideoPath(string storedName) =>
        Path.Combine(root, VideosFolder, storedName);

    public Task<StoredFile> SaveVideoAsync(IFormFile file, CancellationToken cancellationToken = default) =>
        SaveAsync(file, VideosFolder, cancellationToken);

    public void DeleteVideo(string storedName) => Delete(VideosFolder, storedName);

    // Браузеры на Windows не всегда знают MIME-тип видео, поэтому определяем его по расширению:
    // от этого зависит, сможет ли <video> проигрывать файл.
    public static string ResolveVideoContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".ogv" => "video/ogg",
            _ => "application/octet-stream"
        };

    public static string ResolveImageContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "application/octet-stream"
        };

    // Не доверяем Content-Type из запроса или архива: определяем его по расширению,
    // чтобы файл нельзя было выдать за HTML/скрипт и исполнить в браузере.
    public static string ResolveContentType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".ogv" => "video/ogg",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain; charset=utf-8",
            ".csv" => "text/csv; charset=utf-8",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xls" => "application/vnd.ms-excel",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".ppt" => "application/vnd.ms-powerpoint",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".odt" => "application/vnd.oasis.opendocument.text",
            ".ods" => "application/vnd.oasis.opendocument.spreadsheet",
            ".zip" => "application/zip",
            ".rar" => "application/vnd.rar",
            ".7z" => "application/x-7z-compressed",
            ".gz" => "application/gzip",
            ".tar" => "application/x-tar",
            ".json" => "application/json",
            ".rtf" => "application/rtf",
            ".md" => "text/markdown; charset=utf-8",
            _ => "application/octet-stream"
        };

    private async Task<StoredFile> SaveAsync(IFormFile file, string folder, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(root, folder);
        Directory.CreateDirectory(directory);

        // Имя приходит от клиента: убираем управляющие символы и ограничиваем длину
        // под колонки FileName (260) и StoredName (80).
        var originalName = new string(Path.GetFileName(file.FileName)
            .Where(character => !char.IsControl(character))
            .ToArray());

        if (string.IsNullOrWhiteSpace(originalName))
        {
            originalName = "file";
        }

        if (originalName.Length > 260)
        {
            originalName = originalName[..260];
        }

        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (extension.Length > 20)
        {
            extension = string.Empty;
        }

        var storedName = $"{Guid.NewGuid():N}{extension}";
        var path = Path.Combine(directory, storedName);

        await using (var stream = File.Create(path))
        {
            await file.CopyToAsync(stream, cancellationToken);
        }

        var contentType = ResolveContentType(originalName);

        return new StoredFile(originalName, storedName, contentType, file.Length);
    }

    private void Delete(string folder, string storedName)
    {
        try
        {
            var path = Path.Combine(root, folder, storedName);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Файл уже удалён или занят другим процессом — для очистки после ошибки это не критично.
        }
        catch (UnauthorizedAccessException)
        {
            // Нет прав на удаление — не мешаем основному сценарию.
        }
    }
}

public sealed record StoredFile(string FileName, string StoredName, string ContentType, long SizeBytes);
