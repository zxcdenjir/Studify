using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Studify.Components;
using Studify.Components.Account;
using Studify.Data;
using Studify.Services;

var builder = WebApplication.CreateBuilder(args);

// Данные приложения лежат в App_Data рядом с приложением либо в STUDIFY_DATA_DIR
// (так systemd-установка хранит загрузки, ключи и миниатюры в /var/lib/studify).
var appDataPath = StudifyDataDirectory.Resolve(builder.Environment);

// Буферизация больших multipart-загрузок и временные файлы — в App_Data/.tmp:
// системный TEMP в некоторых окружениях (Windows-службы, контейнеры) может быть недоступен.
var localTemp = Path.Combine(appDataPath, ".tmp");
Directory.CreateDirectory(localTemp);
Environment.SetEnvironmentVariable("ASPNETCORE_TEMP", localTemp);
Environment.SetEnvironmentVariable("TMPDIR", localTemp);
Environment.SetEnvironmentVariable("TMP", localTemp);
Environment.SetEnvironmentVariable("TEMP", localTemp);

// При старте подчищаем временные файлы прошлого запуска (незавершённые импорт/экспорт/превью).
try
{
    foreach (var staleFile in Directory.EnumerateFiles(localTemp))
    {
        try
        {
            File.Delete(staleFile);
        }
        catch
        {
            // Занятый файл не мешает запуску.
        }
    }
}
catch
{
    // Каталог временных файлов недоступен — основная проверка будет в /health.
}

// Ключи Data Protection лежат в App_Data/keys: в Docker они переживают пересоздание контейнера,
// а сессии/antiforgery-токены не сбрасываются при обновлении образа.
var keysPath = Path.Combine(appDataPath, "keys");
Directory.CreateDirectory(keysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// Загрузка файлов: верхние границы лимитов задаются в SystemSetting (файл задания/сдачи,
// суммарные вложения задания и видео — до 4096 МБ), поэтому лимиты тела запроса берём
// с запасом на multipart-обёртку.
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = SystemSetting.MegabytesToBytes(SystemSetting.MaxKestrelRequestBodyMb));
builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = SystemSetting.MegabytesToBytes(SystemSetting.MaxServerPayloadMb));
builder.Services.AddMemoryCache();
builder.Services.AddScoped<UploadedFileStorage>();
builder.Services.AddScoped<ImageThumbnailService>();
builder.Services.AddScoped<SystemSettingsService>();
builder.Services.AddScoped<UserScopeService>();
builder.Services.AddScoped<SystemInfoService>();
builder.Services.AddScoped<StudentJournalService>();
builder.Services.AddSingleton<ApplicationState>();
builder.Services.AddSingleton<TerminologyService>();
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddScoped<DataTransferService>();
builder.Services.AddScoped<BulkOnboardingService>();
builder.Services.AddScoped<PrimaryAdminRecoveryService>();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(ApplicationPolicies.StaffOnly, policy =>
        policy.RequireRole(ApplicationRoles.Teacher, ApplicationRoles.Administrator))
    .AddPolicy(ApplicationPolicies.AdminOnly, policy =>
        policy.RequireRole(ApplicationRoles.Administrator));
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ??
                       throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
// В Blazor Static SSR меню и страница могут обращаться к БД одновременно. Контекст на компонент
// (transient) не даёт им делить один экземпляр; сервисы создают собственные контексты при необходимости.
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)), ServiceLifetime.Transient);
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.SignIn.RequireConfirmedEmail = false;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<RussianIdentityErrorDescriber>();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();

// Ограничение частоты запросов к чувствительным страницам: вход, регистрация, мастер и перенос данных.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            "Слишком много попыток. Подождите минуту и повторите.",
            cancellationToken);
    };
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var path = context.Request.Path.Value?.ToLowerInvariant() ?? string.Empty;
        var sensitive = path.StartsWith("/account/login")
            || path.StartsWith("/account/register")
            || path.StartsWith("/account/forgotpassword")
            || path.StartsWith("/account/resetpassword")
            || path.StartsWith("/setup")
            || path.StartsWith("/transfer");
        if (!sensitive)
        {
            return RateLimitPartition.GetNoLimiter("ordinary");
        }

        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

var app = builder.Build();

// Восстановление доступа главного администратора с сервера (без запуска веб-службы):
//   Studify --recover-primary-admin [--email admin@example.ru] [--password "новый пароль"]
// Без --password пароль генерируется и выводится один раз.
if (args.Any(arg => string.Equals(arg, "--recover-primary-admin", StringComparison.OrdinalIgnoreCase)))
{
    try
    {
        await using var recoveryScope = app.Services.CreateAsyncScope();
        var recovery = recoveryScope.ServiceProvider.GetRequiredService<PrimaryAdminRecoveryService>();
        var recoveryEmail = GetCliOption(args, "--email");
        var recoveryPassword = GetCliOption(args, "--password");
        var result = await recovery.RecoverAsync(recoveryEmail, recoveryPassword);

        Console.WriteLine("Доступ главного администратора восстановлен.");
        Console.WriteLine($"Email (логин): {result.Email}");
        Console.WriteLine($"ФИО: {result.FullName}");
        if (result.Created)
        {
            Console.WriteLine("Создана новая учётная запись главного администратора.");
        }
        else if (result.Promoted)
        {
            Console.WriteLine("Учётная запись назначена главным администратором.");
        }

        if (string.IsNullOrWhiteSpace(recoveryPassword))
        {
            Console.WriteLine($"Новый пароль (сохраните его, больше он не показывается): {result.Password}");
        }
        else
        {
            Console.WriteLine("Пароль изменён на указанный.");
        }
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Не удалось восстановить доступ: {exception.Message}");
        Environment.ExitCode = 1;
    }

    return;
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
if (app.Configuration.GetValue("HttpsRedirection:Enabled", true))
{
    app.UseHttpsRedirection();
}

// Базовые защитные заголовки для всех ответов.
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
    // 'unsafe-inline' в script-src нужен для importmap, который Blazor генерирует инлайном;
    // остальные директивы ограничивают источники скриптов, кадров, форм и подключений.
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; "
        + "img-src 'self' data: blob:; media-src 'self' blob:; font-src 'self'; connect-src 'self' ws: wss:; "
        + "object-src 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Пока первичная настройка не завершена, все страницы ведут в мастер /setup.
// До создания администратора мастер открыт анонимно; после — только вошедшему администратору.
app.Use(async (context, next) =>
{
    var appState = context.RequestServices.GetRequiredService<ApplicationState>();
    if (!appState.SetupCompleted)
    {
        var path = context.Request.Path;
        var isAdmin = context.User.Identity?.IsAuthenticated == true
            && context.User.IsInRole(ApplicationRoles.Administrator);

        if (!appState.HasAdministrator)
        {
            if (!IsSetupBootstrapPath(path))
            {
                context.Response.Redirect("/setup");
                return;
            }
        }
        else if (IsSetupAdminPath(path))
        {
            if (!isAdmin)
            {
                var returnUrl = Uri.EscapeDataString(context.Request.Path + context.Request.QueryString);
                context.Response.Redirect($"/Account/Login?ReturnUrl={returnUrl}");
                return;
            }
        }
        else if (!IsPendingSetupAllowedPath(path))
        {
            context.Response.Redirect(isAdmin ? "/setup" : "/Account/Login?ReturnUrl=%2Fsetup");
            return;
        }
    }

    await next();
});

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();
app.MapExportEndpoints();
app.MapTransferEndpoints();

// Проверка состояния приложения: используется мониторингом и деплоем.
app.MapGet("/health", async (
    ApplicationDbContext dbContext,
    IWebHostEnvironment environment,
    CancellationToken cancellationToken) =>
{
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    var databaseAvailable = false;
    try
    {
        databaseAvailable = await dbContext.Database.CanConnectAsync(cancellationToken);
    }
    catch
    {
        databaseAvailable = false;
    }

    stopwatch.Stop();

    var healthAppDataPath = StudifyDataDirectory.Resolve(environment);
    var storageWritable = false;
    var probePath = Path.Combine(healthAppDataPath, ".health-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(healthAppDataPath);
        await File.WriteAllTextAsync(probePath, "ok", cancellationToken);
        File.Delete(probePath);
        storageWritable = true;
    }
    catch
    {
        try
        {
            if (File.Exists(probePath))
            {
                File.Delete(probePath);
            }
        }
        catch
        {
            // Временный файл проверки не критичен.
        }

        storageWritable = false;
    }

    var healthy = databaseAvailable && storageWritable;
    var version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown";
    var payload = new
    {
        status = healthy ? "healthy" : "degraded",
        version,
        database = new
        {
            available = databaseAvailable,
            latencyMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1)
        },
        storage = new
        {
            appDataWritable = storageWritable
        },
        timestampUtc = DateTimeOffset.UtcNow
    };

    return Results.Json(
        payload,
        statusCode: healthy
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

// Скачивание файла задания: студент — только из своей группы, преподаватель и админ — всегда.
app.MapGet("/tasks/{taskId:int}/files/{attachmentId:int}", async (
    int taskId,
    int attachmentId,
    HttpContext httpContext,
    ApplicationDbContext dbContext,
    UploadedFileStorage storage,
    UserManager<ApplicationUser> userManager) =>
{
    var attachment = await dbContext.TaskAttachments
        .AsNoTracking()
        .FirstOrDefaultAsync(item => item.Id == attachmentId && item.TaskId == taskId);

    if (attachment is null)
    {
        return Results.NotFound();
    }

    var user = await userManager.GetUserAsync(httpContext.User);
    if (user is null)
    {
        return Results.Unauthorized();
    }

    var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Administrator);
    var isTeacher = await userManager.IsInRoleAsync(user, ApplicationRoles.Teacher);

    if (!isAdmin)
    {
        if (isTeacher)
        {
            var ownsTask = await dbContext.CourseTasks
                .AsNoTracking()
                .AnyAsync(task => task.Id == taskId && task.TeacherId == user.Id);
            if (!ownsTask)
            {
                return Results.Forbid();
            }
        }
        else
        {
            var canAccess = user.GroupId is { } groupId
                && await dbContext.TaskGroups
                    .AsNoTracking()
                    .AnyAsync(link => link.TaskId == taskId
                        && link.GroupId == groupId
                        && (link.CourseTask!.Post == null
                            || link.CourseTask.Post.Section!.VisibleToAllGroups
                            || link.CourseTask.Post.Section.GroupVisibility.Any(item => item.GroupId == groupId)));

            if (!canAccess)
            {
                return Results.Forbid();
            }
        }
    }

    var path = storage.GetTaskFilePath(attachment.StoredName);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }

    return Results.File(
        path,
        UploadedFileStorage.ResolveContentType(attachment.FileName),
        attachment.FileName,
        enableRangeProcessing: true);
}).RequireAuthorization();

// Скачивание сданной работы: студент — только свою, преподаватель и админ — любую.
app.MapGet("/tasks/{taskId:int}/submissions/{submissionId:int}/file", async (
    int taskId,
    int submissionId,
    HttpContext httpContext,
    ApplicationDbContext dbContext,
    UploadedFileStorage storage,
    UserManager<ApplicationUser> userManager) =>
{
    var submission = await dbContext.TaskSubmissions
        .AsNoTracking()
        .FirstOrDefaultAsync(item => item.Id == submissionId && item.TaskId == taskId);

    if (submission is null)
    {
        return Results.NotFound();
    }

    var user = await userManager.GetUserAsync(httpContext.User);
    if (user is null)
    {
        return Results.Unauthorized();
    }

    if (submission.StudentId != user.Id)
    {
        var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Administrator);
        var isTeacher = await userManager.IsInRoleAsync(user, ApplicationRoles.Teacher);

        if (!isAdmin)
        {
            if (!isTeacher)
            {
                return Results.Forbid();
            }

            var ownsTask = await dbContext.CourseTasks
                .AsNoTracking()
                .AnyAsync(task => task.Id == taskId && task.TeacherId == user.Id);
            if (!ownsTask)
            {
                return Results.Forbid();
            }
        }
    }

    var path = storage.GetSubmissionFilePath(submission.StoredName);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }

    return Results.File(
        path,
        UploadedFileStorage.ResolveContentType(submission.FileName),
        submission.FileName,
        enableRangeProcessing: true);
}).RequireAuthorization();

// Картинка шага поста: черновик видят только преподаватель и администратор.
app.MapGet("/posts/{postId:int}/steps/{stepId:int}/images/{imageId:int}", async (
    int postId,
    int stepId,
    int imageId,
    HttpContext httpContext,
    ApplicationDbContext dbContext,
    UploadedFileStorage storage,
    ImageThumbnailService thumbnails,
    UserManager<ApplicationUser> userManager,
    CancellationToken cancellationToken) =>
{
    var image = await dbContext.PostImages
        .AsNoTracking()
        .Where(item => item.Id == imageId
            && item.PostStepId == stepId
            && item.PostStep!.PostId == postId)
        .Select(item => new
        {
            item.StoredName,
            item.FileName,
            Status = item.PostStep!.Post!.Status,
            AuthorId = item.PostStep.Post.AuthorId,
            VisibleToAllGroups = item.PostStep.Post.Section!.VisibleToAllGroups,
            VisibleGroupIds = item.PostStep.Post.Section.GroupVisibility.Select(link => link.GroupId).ToList()
        })
        .FirstOrDefaultAsync();

    if (image is null)
    {
        return Results.NotFound();
    }

    var user = await userManager.GetUserAsync(httpContext.User);
    if (user is null)
    {
        return Results.Unauthorized();
    }

    var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Administrator);
    var isTeacher = await userManager.IsInRoleAsync(user, ApplicationRoles.Teacher);

    if (!isAdmin)
    {
        if (isTeacher)
        {
            if (image.AuthorId != user.Id)
            {
                return Results.Forbid();
            }
        }
        else
        {
            var canView = image.Status == PostStatus.Published
                && (image.VisibleToAllGroups
                    || (user.GroupId is int groupId && image.VisibleGroupIds.Contains(groupId)));
            if (!canView)
            {
                return Results.Forbid();
            }
        }
    }

    var path = storage.GetPostImagePath(image.StoredName);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }

    // Изображение шага неизменно для своего Id — можно кэшировать в браузере.
    httpContext.Response.Headers.CacheControl = "private, max-age=86400";
    if (string.Equals(httpContext.Request.Query["size"], "thumb", StringComparison.OrdinalIgnoreCase))
    {
        var thumbnailPath = await thumbnails.GetOrCreateAsync(image.StoredName, path, cancellationToken);
        if (thumbnailPath is not null)
        {
            return Results.File(thumbnailPath, "image/jpeg", enableRangeProcessing: true);
        }
    }

    return Results.File(path, UploadedFileStorage.ResolveImageContentType(image.FileName), enableRangeProcessing: true);
}).RequireAuthorization();

// Видеоролик: range-запросы нужны плееру для перемотки. Доступ по правам предмета/владельца.
app.MapGet("/videos/{videoId:int}/file", async (
    int videoId,
    HttpContext httpContext,
    ApplicationDbContext dbContext,
    UploadedFileStorage storage,
    UserManager<ApplicationUser> userManager) =>
{
    var video = await dbContext.Videos
        .AsNoTracking()
        .Where(item => item.Id == videoId)
        .Select(item => new
        {
            item.StoredName,
            item.FileName,
            item.AuthorId,
            VisibleToAllGroups = item.Section!.VisibleToAllGroups,
            VisibleGroupIds = item.Section.GroupVisibility.Select(link => link.GroupId).ToList()
        })
        .FirstOrDefaultAsync();

    if (video is null)
    {
        return Results.NotFound();
    }

    var user = await userManager.GetUserAsync(httpContext.User);
    if (user is null)
    {
        return Results.Unauthorized();
    }

    var isAdmin = await userManager.IsInRoleAsync(user, ApplicationRoles.Administrator);
    if (!isAdmin)
    {
        var isTeacher = await userManager.IsInRoleAsync(user, ApplicationRoles.Teacher);
        if (isTeacher)
        {
            if (video.AuthorId != user.Id)
            {
                return Results.Forbid();
            }
        }
        else
        {
            var canView = video.VisibleToAllGroups
                || (user.GroupId is int groupId && video.VisibleGroupIds.Contains(groupId));
            if (!canView)
            {
                return Results.Forbid();
            }
        }
    }

    var path = storage.GetVideoPath(video.StoredName);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }

    return Results.File(path, UploadedFileStorage.ResolveVideoContentType(video.FileName), enableRangeProcessing: true);
}).RequireAuthorization();

if (builder.Configuration.GetValue("Database:ApplyMigrationsOnStartup", false))
{
    await ApplyMigrationsWithRetryAsync(app);
}

using (var startupScope = app.Services.CreateAsyncScope())
{
    try
    {
        var startupDb = startupScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await app.Services.GetRequiredService<ApplicationState>().LoadAsync(startupDb);
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Не удалось загрузить состояние приложения при старте");
    }
}

app.Run();

static string? GetCliOption(string[] arguments, string name)
{
    for (var index = 0; index < arguments.Length - 1; index++)
    {
        if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
        {
            return arguments[index + 1];
        }
    }

    return null;
}

static bool IsFrameworkOrStaticPath(PathString path) =>
    path.StartsWithSegments("/_framework")
    || path.StartsWithSegments("/_blazor")
    || Path.HasExtension(path.Value);

static bool IsSetupBootstrapPath(PathString path) =>
    path.StartsWithSegments("/setup")
    || path.StartsWithSegments("/health")
    || IsFrameworkOrStaticPath(path);

static bool IsSetupAdminPath(PathString path) =>
    path.StartsWithSegments("/setup");

static bool IsPendingSetupAllowedPath(PathString path) =>
    path.StartsWithSegments("/setup")
    || path.StartsWithSegments("/health")
    || path.StartsWithSegments("/Account/Login")
    || path.StartsWithSegments("/Account/Logout")
    || IsFrameworkOrStaticPath(path);

static async Task ApplyMigrationsWithRetryAsync(WebApplication app)
{
    const int attempts = 20;
    for (var attempt = 1; attempt <= attempts; attempt++)
    {
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.MigrateAsync();
            app.Logger.LogInformation("Миграции базы данных применены");
            return;
        }
        catch (Exception exception) when (attempt < attempts)
        {
            app.Logger.LogWarning(exception, "База данных ещё недоступна (попытка {Attempt}/{Attempts})", attempt, attempts);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}
