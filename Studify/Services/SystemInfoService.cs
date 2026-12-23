using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

/// <summary>Сведения о каталоге загрузок на диске.</summary>
public sealed record StorageFolderInfo(string Title, long SizeBytes, int FileCount, bool Available);

/// <summary>Техническое состояние приложения для кабинета администратора.</summary>
public sealed record SystemInfo(
    string AppVersion,
    string NetVersion,
    string OsDescription,
    string Architecture,
    TimeSpan Uptime,
    long WorkingSetBytes,
    long ManagedMemoryBytes,
    long MemoryLoadBytes,
    long MemoryTotalBytes,
    long DiskTotalBytes,
    long DiskFreeBytes,
    long DiskUsedBytes,
    string AppDataPath,
    IReadOnlyList<StorageFolderInfo> Folders,
    bool DatabaseAvailable,
    double? DatabaseLatencyMs)
{
    public long DiskUsedPercent =>
        DiskTotalBytes > 0 ? (long)Math.Round(DiskUsedBytes * 100.0 / DiskTotalBytes) : 0;

    public long MemoryLoadPercent =>
        MemoryTotalBytes > 0 ? (long)Math.Round(MemoryLoadBytes * 100.0 / MemoryTotalBytes) : 0;

    public long DiskFreePercent => DiskTotalBytes > 0 ? 100 - DiskUsedPercent : 0;
}

/// <summary>
/// Собирает техническую информацию: версии, память, диск с App_Data, размеры каталогов
/// и доступность базы. Любая ошибка доступа превращается в недоступное значение, а не в исключение.
/// </summary>
public sealed class SystemInfoService(
    IWebHostEnvironment environment,
    ApplicationDbContext dbContext,
    ILogger<SystemInfoService> logger)
{
    private static readonly (string Title, string Folder)[] StorageFolders =
    [
        ("Изображения шагов", "post-images"),
        ("Видеоролики", "videos"),
        ("Вложения заданий", "task-files"),
        ("Работы студентов", "submission-files")
    ];

    public async Task<SystemInfo> GetAsync(CancellationToken cancellationToken = default)
    {
        var appDataPath = StudifyDataDirectory.Resolve(environment);

        (bool databaseAvailable, double? latency) = await CheckDatabaseAsync(cancellationToken);
        (long diskTotal, long diskFree) = ReadDrive(appDataPath);
        var memory = GC.GetGCMemoryInfo();
        var process = Process.GetCurrentProcess();

        TimeSpan uptime;
        try
        {
            uptime = DateTime.Now - process.StartTime;
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "Не удалось определить время запуска процесса");
            uptime = TimeSpan.Zero;
        }

        var version = typeof(SystemInfoService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(SystemInfoService).Assembly.GetName().Version?.ToString()
            ?? "—";

        var plusIndex = version.IndexOf('+');
        if (plusIndex > 0)
        {
            version = version[..plusIndex];
        }

        return new SystemInfo(
            version,
            Environment.Version.ToString(),
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            uptime,
            process.WorkingSet64,
            GC.GetTotalMemory(false),
            Math.Max(0, memory.MemoryLoadBytes),
            Math.Max(0, memory.TotalAvailableMemoryBytes),
            diskTotal,
            diskFree,
            Math.Max(0, diskTotal - diskFree),
            appDataPath,
            ReadFolders(appDataPath),
            databaseAvailable,
            latency);
    }

    private async Task<(bool Available, double? LatencyMs)> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
            stopwatch.Stop();
            return (canConnect, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            logger.LogWarning(exception, "База данных недоступна при сборе технической информации");
            return (false, null);
        }
    }

    private (long Total, long Free) ReadDrive(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                return (0, 0);
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? (drive.TotalSize, drive.AvailableFreeSpace) : (0, 0);
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "Не удалось прочитать сведения о диске {Path}", path);
            return (0, 0);
        }
    }

    private List<StorageFolderInfo> ReadFolders(string appDataPath)
    {
        var result = new List<StorageFolderInfo>();

        foreach (var (title, folder) in StorageFolders)
        {
            result.Add(ReadFolder(title, Path.Combine(appDataPath, folder)));
        }

        return result;
    }

    private StorageFolderInfo ReadFolder(string title, string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return new StorageFolderInfo(title, 0, 0, false);
            }

            long size = 0;
            var count = 0;

            foreach (var file in Directory.EnumerateFiles(path))
            {
                count++;
                size += new FileInfo(file).Length;
            }

            return new StorageFolderInfo(title, size, count, true);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Не удалось прочитать размер каталога {Path}", path);
            return new StorageFolderInfo(title, 0, 0, false);
        }
    }
}
