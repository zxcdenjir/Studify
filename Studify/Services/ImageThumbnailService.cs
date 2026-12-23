using System.Diagnostics;

namespace Studify.Services;

/// <summary>
/// Необязательные миниатюры изображений шагов через ImageMagick CLI.
/// Если инструмент не установлен или не сработал, вызывающий код отдаёт оригинал.
/// </summary>
public sealed class ImageThumbnailService(
    IWebHostEnvironment environment,
    ILogger<ImageThumbnailService> logger)
{
    private const int ThumbnailEdge = 480;

    public string GetThumbnailPath(string storedName) =>
        Path.Combine(StudifyDataDirectory.Resolve(environment), "thumbnails", "post-images", storedName + ".jpg");

    public async Task<string?> GetOrCreateAsync(
        string storedName,
        string originalPath,
        CancellationToken cancellationToken = default)
    {
        var thumbnailPath = GetThumbnailPath(storedName);
        if (File.Exists(thumbnailPath) && new FileInfo(thumbnailPath).Length > 0)
        {
            return thumbnailPath;
        }

        var directory = Path.GetDirectoryName(thumbnailPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Guid.NewGuid():N}.jpg");

        try
        {
            if (await TryConvertAsync(originalPath, tempPath, cancellationToken)
                && File.Exists(tempPath)
                && new FileInfo(tempPath).Length > 0)
            {
                File.Move(tempPath, thumbnailPath, overwrite: true);
                return thumbnailPath;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogDebug(exception, "Не удалось создать миниатюру изображения {StoredName}", storedName);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Временный файл не критичен.
            }
        }

        return null;
    }

    private static async Task<bool> TryConvertAsync(
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        var candidates = OperatingSystem.IsLinux()
            ? new[] { "magick", "convert" }
            : new[] { "magick" };
        foreach (var tool in candidates)
        {
            if (await TryRunAsync(tool, sourcePath, targetPath, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> TryRunAsync(
        string tool,
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = tool,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add(sourcePath);
            startInfo.ArgumentList.Add("-auto-orient");
            startInfo.ArgumentList.Add("-thumbnail");
            startInfo.ArgumentList.Add($"{ThumbnailEdge}x{ThumbnailEdge}>");
            startInfo.ArgumentList.Add("-quality");
            startInfo.ArgumentList.Add("82");
            startInfo.ArgumentList.Add(targetPath);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Процесс уже завершился.
                }

                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }
}
