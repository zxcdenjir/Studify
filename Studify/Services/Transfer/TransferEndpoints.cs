using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Studify.Data;

namespace Studify.Services;

public static class TransferReportStore
{
    private const string Prefix = "studify:transfer-report:";

    public static string Store(IMemoryCache cache, ImportReport report)
    {
        var id = Guid.NewGuid().ToString("N");
        cache.Set(Prefix + id, report, TimeSpan.FromMinutes(30));
        return id;
    }

    public static ImportReport? Take(IMemoryCache cache, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var key = Prefix + id;
        if (!cache.TryGetValue(key, out ImportReport? report))
        {
            return null;
        }

        cache.Remove(key);
        return report;
    }
}

public static class TransferPreviewStore
{
    private const string Prefix = "studify:transfer-preview:";

    public static string Store(IMemoryCache cache, TransferPreviewEntry entry)
    {
        var id = Guid.NewGuid().ToString("N");
        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)
        };
        options.RegisterPostEvictionCallback((_, value, _, _) =>
        {
            if (value is TransferPreviewEntry preview)
            {
                TryDeleteFile(preview.FilePath);
            }
        });
        cache.Set(Prefix + id, entry, options);
        return id;
    }

    public static TransferPreviewEntry? Get(IMemoryCache cache, string? id) =>
        !string.IsNullOrWhiteSpace(id) && cache.TryGetValue(Prefix + id, out TransferPreviewEntry? entry)
            ? entry
            : null;

    public static void Remove(IMemoryCache cache, string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            cache.Remove(Prefix + id);
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Временный файл не критичен.
        }
    }
}

public static class TransferEndpoints
{
    public static void MapTransferEndpoints(this WebApplication app)
    {
        app.MapPost("/setup/import/run", async (
            HttpContext httpContext,
            DataTransferService transfer,
            IMemoryCache cache,
            ApplicationState appState,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            if (appState.SetupCompleted)
            {
                return Results.Redirect("/");
            }

            ImportReport report;
            try
            {
                await ValidateAntiforgeryAsync(httpContext);
                var form = await httpContext.Request.ReadFormAsync(cancellationToken);
                var selection = ParseSelection(form);
                var mode = ParseMode(form["mode"]);
                var usePasswords = form["usePasswords"].Count > 0;
                var confirmReplace = form["confirmReplace"].Count > 0;
                if (mode == TransferImportMode.Replace && !confirmReplace)
                {
                    throw new TransferException("Для режима замены подтвердите замену выбранных разделов.");
                }

                var file = form.Files["archive"];
                if (file is null || file.Length == 0)
                {
                    throw new TransferException("Выберите ZIP-архив экспорта Studify.");
                }

                ValidateArchiveSize(file.Length);
                var tempPath = await SaveUploadToTempAsync(file, environment, "import", cancellationToken);
                try
                {
                    await using var stream = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    report = await transfer.ImportAsync(
                        stream,
                        selection,
                        mode,
                        usePasswords,
                        null,
                        "Мастер настройки",
                        cancellationToken);
                }
                finally
                {
                    TryDelete(tempPath);
                }
            }
            catch (Exception exception) when (exception is TransferException or AntiforgeryValidationException or InvalidDataException)
            {
                report = ErrorReport(exception.Message);
            }
            catch (Exception exception)
            {
                report = ErrorReport("Не удалось импортировать архив. Проверьте, что это ZIP-экспорт Studify.");
                app.Logger.LogError(exception, "Ошибка импорта в мастере настройки");
            }

            var reportId = TransferReportStore.Store(cache, report);
            return Results.Redirect($"/setup/import?report={reportId}");
        }).RequireAuthorization(ApplicationPolicies.AdminOnly);

        app.MapPost("/setup/complete", async (
            HttpContext httpContext,
            ApplicationState appState,
            SystemSettingsService settingsService,
            UserManager<ApplicationUser> userManager,
            CancellationToken cancellationToken) =>
        {
            if (appState.SetupCompleted)
            {
                return Results.Redirect("/");
            }

            try
            {
                await ValidateAntiforgeryAsync(httpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest();
            }

            var admins = await userManager.GetUsersInRoleAsync(ApplicationRoles.Administrator);
            var admin = admins.FirstOrDefault();
            if (admin is null)
            {
                // Без администратора установка остаётся в мастере на первом шаге.
                return Results.Redirect("/setup");
            }

            await settingsService.CompleteSetupAsync(admin.Id, cancellationToken);
            appState.SetSetupCompleted(true);
            return Results.Redirect("/");
        }).RequireAuthorization(ApplicationPolicies.AdminOnly);

        app.MapPost("/transfer/export/run", async (
            HttpContext httpContext,
            DataTransferService transfer,
            UserManager<ApplicationUser> userManager,
            AuditLogService audit,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await ValidateAntiforgeryAsync(httpContext);
                var form = await httpContext.Request.ReadFormAsync(cancellationToken);
                var selection = ParseSelection(form);
                var tempPath = CreateTempFilePath(environment, $"export-{Guid.NewGuid():N}.zip");
                var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    81920,
                    FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                try
                {
                    await transfer.ExportAsync(stream, selection, cancellationToken);
                    var user = await userManager.GetUserAsync(httpContext.User);
                    await audit.RecordAsync(
                        user?.Id,
                        user?.FullName,
                        "transfer.exported",
                        "transfer",
                        null,
                        $"Экспорт ZIP: разделы {string.Join(", ", selection.Keys())}; хэши паролей: {(selection.Passwords ? "да" : "нет")}.");
                    stream.Position = 0;
                    return Results.Stream(
                        stream,
                        "application/zip",
                        $"studify-export-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
                }
                catch
                {
                    await stream.DisposeAsync();
                    throw;
                }
            }
            catch (TransferException exception)
            {
                return Results.Redirect($"/transfer?error={Uri.EscapeDataString(exception.Message)}");
            }
        }).RequireAuthorization(ApplicationPolicies.AdminOnly);

        app.MapPost("/transfer/preview/run", async (
            HttpContext httpContext,
            DataTransferService transfer,
            IMemoryCache cache,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            string? tempPath = null;
            try
            {
                await ValidateAntiforgeryAsync(httpContext);
                var form = await httpContext.Request.ReadFormAsync(cancellationToken);
                var selection = ParseSelection(form);
                var mode = ParseMode(form["mode"]);
                var usePasswords = form["usePasswords"].Count > 0;
                var confirmReplace = form["confirmReplace"].Count > 0;
                var file = form.Files["archive"];
                if (file is null || file.Length == 0)
                {
                    throw new TransferException("Выберите ZIP-архив экспорта Studify.");
                }

                ValidateArchiveSize(file.Length);
                tempPath = await SaveUploadToTempAsync(file, environment, "preview", cancellationToken);
                ImportPreview preview;
                await using (var stream = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                {
                    preview = await transfer.PreviewAsync(stream, selection, mode, usePasswords, cancellationToken);
                }

                var entry = new TransferPreviewEntry(
                    tempPath,
                    preview,
                    selection,
                    mode,
                    usePasswords && preview.PasswordsIncluded,
                    confirmReplace);
                var previewId = TransferPreviewStore.Store(cache, entry);
                tempPath = null;
                return Results.Redirect($"/transfer?preview={previewId}");
            }
            catch (Exception exception) when (exception is TransferException or AntiforgeryValidationException or InvalidDataException)
            {
                if (tempPath is not null)
                {
                    TransferPreviewStore.TryDeleteFile(tempPath);
                }

                return Results.Redirect($"/transfer?error={Uri.EscapeDataString(exception.Message)}");
            }
            catch (Exception exception)
            {
                if (tempPath is not null)
                {
                    TransferPreviewStore.TryDeleteFile(tempPath);
                }

                app.Logger.LogError(exception, "Ошибка предварительной проверки архива");
                return Results.Redirect($"/transfer?error={Uri.EscapeDataString("Не удалось проверить архив. Убедитесь, что это ZIP-экспорт Studify.")}");
            }
        }).RequireAuthorization(ApplicationPolicies.AdminOnly);

        app.MapPost("/transfer/import/run", async (
            HttpContext httpContext,
            DataTransferService transfer,
            UserManager<ApplicationUser> userManager,
            AuditLogService audit,
            IMemoryCache cache,
            IWebHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            ImportReport report;
            string? tempPath = null;
            string? previewId = null;
            try
            {
                await ValidateAntiforgeryAsync(httpContext);
                var form = await httpContext.Request.ReadFormAsync(cancellationToken);
                TransferSelection selection;
                TransferImportMode mode;
                bool usePasswords;
                bool confirmReplace;

                var providedPreviewId = form["previewId"].ToString();
                if (!string.IsNullOrWhiteSpace(providedPreviewId))
                {
                    var entry = TransferPreviewStore.Get(cache, providedPreviewId)
                        ?? throw new TransferException("Превью устарело — загрузите архив ещё раз.");
                    if (!File.Exists(entry.FilePath))
                    {
                        TransferPreviewStore.Remove(cache, providedPreviewId);
                        throw new TransferException("Временный файл превью не найден — загрузите архив ещё раз.");
                    }

                    previewId = providedPreviewId;
                    tempPath = entry.FilePath;
                    selection = entry.Selection;
                    mode = entry.Mode;
                    usePasswords = entry.UsePasswords;
                    confirmReplace = entry.ConfirmReplace;
                }
                else
                {
                    selection = ParseSelection(form);
                    mode = ParseMode(form["mode"]);
                    usePasswords = form["usePasswords"].Count > 0;
                    confirmReplace = form["confirmReplace"].Count > 0;
                    var file = form.Files["archive"];
                    if (file is null || file.Length == 0)
                    {
                        throw new TransferException("Выберите ZIP-архив экспорта Studify.");
                    }

                    ValidateArchiveSize(file.Length);
                    tempPath = await SaveUploadToTempAsync(file, environment, "import", cancellationToken);
                }

                if (mode == TransferImportMode.Replace && !confirmReplace)
                {
                    throw new TransferException("Для режима замены подтвердите замену выбранных разделов.");
                }

                var user = await userManager.GetUserAsync(httpContext.User);
                try
                {
                    await using var stream = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    report = await transfer.ImportAsync(
                        stream,
                        selection,
                        mode,
                        usePasswords,
                        user?.Id,
                        user?.FullName,
                        cancellationToken);
                }
                finally
                {
                    if (previewId is not null)
                    {
                        TransferPreviewStore.Remove(cache, previewId);
                    }

                    TryDelete(tempPath);
                }

                await audit.RecordAsync(
                    user?.Id,
                    user?.FullName,
                    "transfer.imported",
                    "transfer",
                    null,
                    $"Импорт ZIP: создано {report.Created}, обновлено {report.Updated}, пропущено {report.Skipped}, ошибок {report.Errors}.");
            }
            catch (Exception exception) when (exception is TransferException or AntiforgeryValidationException or InvalidDataException)
            {
                if (previewId is null && tempPath is not null)
                {
                    TryDelete(tempPath);
                }

                report = ErrorReport(exception.Message);
            }
            catch (Exception exception)
            {
                if (previewId is null && tempPath is not null)
                {
                    TryDelete(tempPath);
                }

                report = ErrorReport("Не удалось импортировать архив. Проверьте формат ZIP-файла.");
                app.Logger.LogError(exception, "Ошибка импорта данных");
            }

            var reportId = TransferReportStore.Store(cache, report);
            return Results.Redirect($"/transfer?report={reportId}");
        }).RequireAuthorization(ApplicationPolicies.AdminOnly);
    }

    private static void ValidateArchiveSize(long length)
    {
        if (length <= 0)
        {
            throw new TransferException("Выберите ZIP-архив экспорта Studify.");
        }

        if (length > TransferLimits.MaxArchiveBytes)
        {
            throw new TransferException("Архив слишком большой: допустимо не более 2 ГБ.");
        }
    }

    private static async Task ValidateAntiforgeryAsync(HttpContext httpContext)
    {
        var antiforgery = httpContext.RequestServices.GetRequiredService<IAntiforgery>();
        await antiforgery.ValidateRequestAsync(httpContext);
    }

    private static TransferSelection ParseSelection(IFormCollection form)
    {
        var categories = form["categories"].ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new TransferSelection
        {
            Groups = categories.Contains(TransferCategories.Groups),
            Users = categories.Contains(TransferCategories.Users),
            Sections = categories.Contains(TransferCategories.Sections),
            Posts = categories.Contains(TransferCategories.Posts),
            Videos = categories.Contains(TransferCategories.Videos),
            Tasks = categories.Contains(TransferCategories.Tasks),
            Submissions = categories.Contains(TransferCategories.Submissions),
            Settings = categories.Contains(TransferCategories.Settings),
            Passwords = form["passwords"].Count > 0
        };
    }

    private static TransferImportMode ParseMode(Microsoft.Extensions.Primitives.StringValues value) =>
        int.TryParse(value.ToString(), out var mode) && Enum.IsDefined(typeof(TransferImportMode), mode)
            ? (TransferImportMode)mode
            : TransferImportMode.Append;

    private static string CreateTempFilePath(IWebHostEnvironment environment, string fileName)
    {
        var directory = Path.Combine(StudifyDataDirectory.Resolve(environment), ".tmp");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, fileName);
    }

    private static async Task<string> SaveUploadToTempAsync(
        IFormFile file,
        IWebHostEnvironment environment,
        string prefix,
        CancellationToken cancellationToken)
    {
        var path = CreateTempFilePath(environment, $"{prefix}-{Guid.NewGuid():N}.zip");
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await file.CopyToAsync(stream, cancellationToken);
            return path;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Временный файл не критичен.
        }
    }

    private static ImportReport ErrorReport(string message) => new()
    {
        Errors = 1,
        Messages = [message]
    };
}
