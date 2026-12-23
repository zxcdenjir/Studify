using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Studify.Components.Shared;
using Studify.Data;

namespace Studify.Services;

/// <summary>Экспорт и импорт данных Studify в ZIP (JSON + файлы).</summary>
public sealed class DataTransferService(
    ApplicationDbContext dbContext,
    UploadedFileStorage storage,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    SystemSettingsService settingsService,
    ApplicationState applicationState,
    ILogger<DataTransferService> logger)
{
    public const string ManifestEntryName = "studify-data.json";

    private bool deferFileChanges;
    private readonly List<Action> createdFileDeletes = [];
    private readonly List<Action> deferredDeletes = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task ExportAsync(Stream output, TransferSelection selection, CancellationToken cancellationToken = default)
    {
        ValidateExportSelection(selection);

        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var bundle = await BuildBundleAsync(archive, selection, cancellationToken);
        var json = JsonSerializer.SerializeToUtf8Bytes(bundle, JsonOptions);
        var entry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
        await using var entryStream = entry.Open();
        await entryStream.WriteAsync(json, cancellationToken);
    }

    private static void ValidateExportSelection(TransferSelection selection)
    {
        if (!selection.Any)
        {
            throw new TransferException("Выберите хотя бы один раздел для экспорта.");
        }

        if (selection.Passwords && !selection.Users)
        {
            throw new TransferException("Хэши паролей можно экспортировать только вместе с пользователями.");
        }

        if (selection.Users && !selection.Groups)
        {
            throw new TransferException("Для экспорта пользователей выберите также «Группы / классы».");
        }

        if (selection.Sections && (!selection.Users || !selection.Groups))
        {
            throw new TransferException("Для экспорта предметов выберите также «Пользователи» и «Группы / классы».");
        }

        if (selection.Posts && (!selection.Sections || !selection.Users || !selection.Groups))
        {
            throw new TransferException("Для экспорта тем выберите также «Предметы», «Пользователи» и «Группы / классы».");
        }

        if (selection.Videos && (!selection.Sections || !selection.Posts || !selection.Users || !selection.Groups))
        {
            throw new TransferException("Для экспорта видеороликов выберите также «Предметы», «Темы», «Пользователи» и «Группы / классы».");
        }

        if (selection.Tasks && (!selection.Sections || !selection.Posts || !selection.Users || !selection.Groups))
        {
            throw new TransferException("Для экспорта заданий выберите также «Предметы», «Темы», «Пользователи» и «Группы / классы».");
        }

        if (selection.Submissions && (!selection.Tasks || !selection.Sections || !selection.Posts || !selection.Users || !selection.Groups))
        {
            throw new TransferException("Для экспорта сдач выберите также задания, предметы, темы, пользователей и группы.");
        }
    }

    private async Task<TransferBundle> BuildBundleAsync(
        ZipArchive archive,
        TransferSelection selection,
        CancellationToken cancellationToken)
    {
        var bundle = new TransferBundle
        {
            Categories = selection.Keys().ToList(),
            PasswordsIncluded = selection.Users && selection.Passwords,
            TerminologyMode = applicationState.TerminologyMode
        };

        if (selection.Settings)
        {
            var settings = await settingsService.GetAsync(cancellationToken);
            bundle.Settings = new TransferSettingsDto
            {
                MaxUploadSizeMb = settings.MaxUploadSizeMb,
                MaxTaskFiles = settings.MaxTaskFiles,
                MaxTaskFilesTotalMb = settings.MaxTaskFilesTotalMb,
                MaxVideoSizeMb = settings.MaxVideoSizeMb,
                MaxPostImageSizeMb = settings.MaxPostImageSizeMb,
                MaxPostImagesPerStep = settings.MaxPostImagesPerStep,
                TerminologyMode = settings.TerminologyMode,
                RegistrationMode = settings.RegistrationMode,
                RegistrationInviteCode = settings.RegistrationInviteCode
            };
        }

        var groupMap = new Dictionary<int, int>();
        var userMap = new Dictionary<string, int>();
        var sectionMap = new Dictionary<int, int>();
        var postMap = new Dictionary<int, int>();
        var taskMap = new Dictionary<int, int>();

        if (selection.Groups)
        {
            var groups = await dbContext.Groups
                .AsNoTracking()
                .OrderBy(group => group.Name)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            foreach (var group in groups)
            {
                exportId++;
                groupMap[group.Id] = exportId;
                bundle.Groups.Add(new TransferGroupDto { ExportId = exportId, Name = group.Name });
            }
        }

        if (selection.Users)
        {
            var users = await dbContext.Users
                .AsNoTracking()
                .OrderBy(user => user.FullName)
                .ThenBy(user => user.Id)
                .ToListAsync(cancellationToken);
            var roleLinks = await (
                from userRole in dbContext.UserRoles.AsNoTracking()
                join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                select new { userRole.UserId, RoleName = role.Name })
                .ToListAsync(cancellationToken);
            var rolesByUser = roleLinks
                .Where(link => link.RoleName != null)
                .GroupBy(link => link.UserId)
                .ToDictionary(group => group.Key, group => group.Select(link => link.RoleName!).OrderBy(name => name).ToList());

            var exportId = 0;
            foreach (var user in users)
            {
                exportId++;
                userMap[user.Id] = exportId;
                int? groupExportId = null;
                if (user.GroupId is int groupId)
                {
                    if (!groupMap.TryGetValue(groupId, out var mappedGroup))
                    {
                        throw new TransferException("У пользователя есть ссылка на группу, которая не выбрана для экспорта.");
                    }

                    groupExportId = mappedGroup;
                }

                bundle.Users.Add(new TransferUserDto
                {
                    ExportId = exportId,
                    Email = user.Email,
                    UserName = user.UserName,
                    FullName = user.FullName,
                    GroupExportId = groupExportId,
                    Roles = rolesByUser.GetValueOrDefault(user.Id) ?? [],
                    EmailConfirmed = user.EmailConfirmed,
                    PhoneNumber = user.PhoneNumber,
                    TwoFactorEnabled = user.TwoFactorEnabled,
                    PasswordHash = selection.Passwords ? user.PasswordHash : null,
                    SecurityStamp = selection.Passwords ? user.SecurityStamp : null
                });
            }
        }

        if (selection.Sections)
        {
            var sections = await dbContext.Sections
                .AsNoTracking()
                .Include(section => section.GroupVisibility)
                .OrderBy(section => section.SortOrder)
                .ThenBy(section => section.Id)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            foreach (var section in sections)
            {
                exportId++;
                sectionMap[section.Id] = exportId;
                if (!userMap.TryGetValue(section.OwnerId, out var ownerExportId))
                {
                    throw new TransferException($"Владелец предмета «{section.Title}» не попал в экспорт пользователей.");
                }

                var visibilityIds = new List<int>();
                foreach (var link in section.GroupVisibility.OrderBy(link => link.GroupId))
                {
                    if (!groupMap.TryGetValue(link.GroupId, out var mappedGroup))
                    {
                        throw new TransferException($"Видимость предмета «{section.Title}» ссылается на неэкспортированную группу.");
                    }

                    visibilityIds.Add(mappedGroup);
                }

                bundle.Sections.Add(new TransferSectionDto
                {
                    ExportId = exportId,
                    Title = section.Title,
                    Description = section.Description,
                    Icon = section.Icon,
                    SortOrder = section.SortOrder,
                    OwnerUserExportId = ownerExportId,
                    VisibleToAllGroups = section.VisibleToAllGroups,
                    GroupExportIds = visibilityIds
                });
            }
        }

        if (selection.Posts)
        {
            var posts = await dbContext.Posts
                .AsNoTracking()
                .AsSplitQuery()
                .Include(post => post.Steps)
                .ThenInclude(step => step.Images)
                .OrderBy(post => post.SectionId)
                .ThenBy(post => post.Id)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            var fileCounter = 0;
            foreach (var post in posts)
            {
                exportId++;
                postMap[post.Id] = exportId;
                if (!sectionMap.TryGetValue(post.SectionId, out var sectionExportId))
                {
                    throw new TransferException($"Тема «{post.Title}» ссылается на неэкспортированный предмет.");
                }

                if (!userMap.TryGetValue(post.AuthorId, out var authorExportId))
                {
                    throw new TransferException($"Автор темы «{post.Title}» не попал в экспорт пользователей.");
                }

                var dto = new TransferPostDto
                {
                    ExportId = exportId,
                    SectionExportId = sectionExportId,
                    AuthorUserExportId = authorExportId,
                    Title = post.Title,
                    Summary = post.Summary,
                    Content = post.Content,
                    Status = post.Status,
                    CreatedAt = post.CreatedAt,
                    UpdatedAt = post.UpdatedAt,
                    PublishedAt = post.PublishedAt
                };

                foreach (var step in post.Steps.OrderBy(step => step.SortOrder).ThenBy(step => step.Id))
                {
                    var stepDto = new TransferStepDto
                    {
                        Title = step.Title,
                        Content = step.Content,
                        SortOrder = step.SortOrder
                    };

                    foreach (var image in step.Images.OrderBy(image => image.SortOrder).ThenBy(image => image.Id))
                    {
                        fileCounter++;
                        var extension = SafeExtension(image.FileName, ".bin");
                        var exportPath = $"files/images/{fileCounter}{extension}";
                        var copiedPath = await AddZipFileAsync(
                            archive,
                            storage.GetPostImagePath(image.StoredName),
                            exportPath,
                            bundle.Warnings,
                            cancellationToken);
                        stepDto.Images.Add(new TransferImageDto
                        {
                            FileName = image.FileName,
                            ExportPath = copiedPath,
                            ContentType = image.ContentType,
                            SizeBytes = image.SizeBytes,
                            SortOrder = image.SortOrder
                        });
                    }

                    dto.Steps.Add(stepDto);
                }

                bundle.Posts.Add(dto);
            }
        }

        if (selection.Videos)
        {
            var videos = await dbContext.Videos
                .AsNoTracking()
                .OrderBy(video => video.SectionId)
                .ThenBy(video => video.Id)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            var fileCounter = 0;
            foreach (var video in videos)
            {
                exportId++;
                if (!sectionMap.TryGetValue(video.SectionId, out var sectionExportId))
                {
                    throw new TransferException($"Видеоролик «{video.Title}» ссылается на неэкспортированный предмет.");
                }

                if (!userMap.TryGetValue(video.AuthorId, out var authorExportId))
                {
                    throw new TransferException($"Автор видеоролика «{video.Title}» не попал в экспорт пользователей.");
                }

                int? postExportId = null;
                if (video.PostId is int postId)
                {
                    if (!postMap.TryGetValue(postId, out var mappedPost))
                    {
                        throw new TransferException($"Видеоролик «{video.Title}» ссылается на неэкспортированную тему.");
                    }

                    postExportId = mappedPost;
                }

                fileCounter++;
                var extension = SafeExtension(video.FileName, ".bin");
                var exportPath = $"files/videos/{fileCounter}{extension}";
                var copiedPath = await AddZipFileAsync(
                    archive,
                    storage.GetVideoPath(video.StoredName),
                    exportPath,
                    bundle.Warnings,
                    cancellationToken);

                bundle.Videos.Add(new TransferVideoDto
                {
                    ExportId = exportId,
                    SectionExportId = sectionExportId,
                    PostExportId = postExportId,
                    AuthorUserExportId = authorExportId,
                    Title = video.Title,
                    Description = video.Description,
                    FileName = video.FileName,
                    ExportPath = copiedPath,
                    ContentType = video.ContentType,
                    SizeBytes = video.SizeBytes,
                    UploadedAt = video.UploadedAt
                });
            }
        }

        if (selection.Tasks)
        {
            var tasks = await dbContext.CourseTasks
                .AsNoTracking()
                .AsSplitQuery()
                .Include(task => task.TaskGroups)
                .Include(task => task.Attachments)
                .OrderBy(task => task.Id)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            var fileCounter = 0;
            foreach (var task in tasks)
            {
                exportId++;
                taskMap[task.Id] = exportId;
                if (!userMap.TryGetValue(task.TeacherId, out var teacherExportId))
                {
                    throw new TransferException($"Преподаватель задания «{task.Title}» не попал в экспорт пользователей.");
                }

                int? postExportId = null;
                if (task.PostId is int postId)
                {
                    if (!postMap.TryGetValue(postId, out var mappedPost))
                    {
                        throw new TransferException($"Задание «{task.Title}» ссылается на неэкспортированную тему.");
                    }

                    postExportId = mappedPost;
                }

                var dto = new TransferTaskDto
                {
                    ExportId = exportId,
                    Title = task.Title,
                    Description = task.Description,
                    MaxScore = task.MaxScore,
                    Kind = task.Kind,
                    TeacherUserExportId = teacherExportId,
                    PostExportId = postExportId
                };

                foreach (var link in task.TaskGroups.OrderBy(link => link.GroupId))
                {
                    if (!groupMap.TryGetValue(link.GroupId, out var mappedGroup))
                    {
                        throw new TransferException($"Задание «{task.Title}» назначено на неэкспортированную группу.");
                    }

                    dto.Groups.Add(new TransferTaskGroupDto
                    {
                        GroupExportId = mappedGroup,
                        Deadline = link.Deadline,
                        IsOpen = link.IsOpen
                    });
                }

                foreach (var attachment in task.Attachments.OrderBy(attachment => attachment.Id))
                {
                    fileCounter++;
                    var extension = SafeExtension(attachment.FileName, ".bin");
                    var exportPath = $"files/task-files/{fileCounter}{extension}";
                    var copiedPath = await AddZipFileAsync(
                        archive,
                        storage.GetTaskFilePath(attachment.StoredName),
                        exportPath,
                        bundle.Warnings,
                        cancellationToken);
                    dto.Attachments.Add(new TransferAttachmentDto
                    {
                        FileName = attachment.FileName,
                        ExportPath = copiedPath,
                        ContentType = attachment.ContentType,
                        SizeBytes = attachment.SizeBytes,
                        UploadedAt = attachment.UploadedAt
                    });
                }

                bundle.Tasks.Add(dto);
            }
        }

        if (selection.Submissions)
        {
            var submissions = await dbContext.TaskSubmissions
                .AsNoTracking()
                .OrderBy(submission => submission.Id)
                .ToListAsync(cancellationToken);
            var exportId = 0;
            var fileCounter = 0;
            foreach (var submission in submissions)
            {
                exportId++;
                if (!taskMap.TryGetValue(submission.TaskId, out var taskExportId))
                {
                    throw new TransferException("Сдача ссылается на неэкспортированное задание.");
                }

                if (!userMap.TryGetValue(submission.StudentId, out var studentExportId))
                {
                    throw new TransferException("Сдача ссылается на студента, не попавшего в экспорт пользователей.");
                }

                fileCounter++;
                var extension = SafeExtension(submission.FileName, ".bin");
                var exportPath = $"files/submission-files/{fileCounter}{extension}";
                var copiedPath = await AddZipFileAsync(
                    archive,
                    storage.GetSubmissionFilePath(submission.StoredName),
                    exportPath,
                    bundle.Warnings,
                    cancellationToken);

                bundle.Submissions.Add(new TransferSubmissionDto
                {
                    ExportId = exportId,
                    TaskExportId = taskExportId,
                    StudentUserExportId = studentExportId,
                    FileName = submission.FileName,
                    ExportPath = copiedPath,
                    ContentType = submission.ContentType,
                    SizeBytes = submission.SizeBytes,
                    Comment = submission.Comment,
                    SubmittedAt = submission.SubmittedAt,
                    Status = submission.Status,
                    Score = submission.Score,
                    Feedback = submission.Feedback,
                    ReviewedAt = submission.ReviewedAt,
                    IsAfterRevision = submission.IsAfterRevision
                });
            }
        }

        return bundle;
    }

    private static async Task<TransferBundle> ReadBundleAsync(
        ZipArchive archive,
        CancellationToken cancellationToken)
    {
        if (archive.Entries.Count > TransferLimits.MaxEntries)
        {
            throw new TransferException($"В архиве слишком много файлов (больше {TransferLimits.MaxEntries}).");
        }

        long totalUncompressed = 0;
        foreach (var item in archive.Entries)
        {
            totalUncompressed += item.Length;
            if (totalUncompressed > TransferLimits.MaxUncompressedBytes)
            {
                throw new TransferException("Распакованный архив слишком большой. Уменьшите размер выгрузки.");
            }
        }

        var manifest = archive.GetEntry(ManifestEntryName)
            ?? throw new TransferException("В архиве нет файла studify-data.json — это не экспорт Studify.");
        if (manifest.Length > TransferLimits.MaxManifestBytes)
        {
            throw new TransferException("Файл studify-data.json слишком большой.");
        }

        TransferBundle bundle;
        try
        {
            await using var manifestStream = manifest.Open();
            bundle = await JsonSerializer.DeserializeAsync<TransferBundle>(
                manifestStream,
                JsonOptions,
                cancellationToken)
                ?? throw new TransferException("Не удалось прочитать данные из архива.");
        }
        catch (JsonException)
        {
            throw new TransferException("Не удалось прочитать данные из архива.");
        }

        if (!string.Equals(bundle.App, "Studify", StringComparison.OrdinalIgnoreCase)
            || bundle.FormatVersion != 1)
        {
            throw new TransferException("Неподдерживаемый формат архива. Ожидается экспорт Studify версии 1.");
        }

        return bundle;
    }

    private static async Task<string?> AddZipFileAsync(
        ZipArchive archive,
        string sourcePath,
        string exportPath,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(sourcePath))
        {
            warnings.Add($"Файл не найден и не попал в архив: {Path.GetFileName(sourcePath)}");
            return null;
        }

        var entry = archive.CreateEntry(exportPath, CompressionLevel.NoCompression);
        await using var target = entry.Open();
        await using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            useAsync: true);
        await source.CopyToAsync(target, cancellationToken);
        return exportPath;
    }

    public async Task<ImportReport> ImportAsync(
        Stream zipStream,
        TransferSelection selection,
        TransferImportMode mode,
        bool importPasswords,
        string? actorId = null,
        string? actorName = null,
        CancellationToken cancellationToken = default)
    {
        if (!selection.Any)
        {
            throw new TransferException("Выберите хотя бы один раздел для импорта.");
        }

        if (mode == TransferImportMode.Replace && selection.Sections && (!selection.Posts || !selection.Videos))
        {
            throw new TransferException(
                "Для режима замены предметов выберите также «Темы», «Видеоролики» и связанные разделы.");
        }

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var bundle = await ReadBundleAsync(archive, cancellationToken);

        var report = new ImportReport();
        if (bundle.Warnings.Count > 0)
        {
            report.Messages.AddRange(bundle.Warnings.Take(20));
        }

        var usePasswords = importPasswords && selection.Users && bundle.PasswordsIncluded;
        if (importPasswords && selection.Users && !bundle.PasswordsIncluded)
        {
            report.Messages.Add("В архиве не было хэшей паролей — пользователям понадобится сброс пароля.");
        }

        var isReplace = mode == TransferImportMode.Replace;
        IDbContextTransaction? transaction = null;
        if (isReplace)
        {
            deferFileChanges = true;
            createdFileDeletes.Clear();
            deferredDeletes.Clear();
            if (dbContext.Database.IsRelational())
            {
                transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            }
        }

        try
        {
            if (isReplace)
            {
                if (selection.Submissions || selection.Tasks || selection.Videos || selection.Posts || selection.Sections)
                {
                    await DeleteContentForReplaceAsync(selection, report, cancellationToken);
                }

                if (selection.Users || selection.Groups)
                {
                    report.Lines.Add("Пользователи и группы в режиме замены обновляются по ключам без удаления существующих записей.");
                }
            }

            var groupIds = new Dictionary<int, int>();
            var userIds = new Dictionary<int, string>();
            var sectionIds = new Dictionary<int, int>();
            var postIds = new Dictionary<int, int>();
            var taskIds = new Dictionary<int, int>();

            if (selection.Groups && bundle.Groups.Count > 0)
            {
                await ImportGroupsAsync(bundle.Groups, mode, groupIds, report, cancellationToken);
            }

            if (selection.Users && bundle.Users.Count > 0)
            {
                await ImportUsersAsync(
                    bundle.Users,
                    mode,
                    usePasswords,
                    actorId,
                    groupIds,
                    userIds,
                    report,
                    cancellationToken);
            }

            if (selection.Sections && bundle.Sections.Count > 0)
            {
                await ImportSectionsAsync(bundle.Sections, mode, userIds, groupIds, sectionIds, report, cancellationToken);
            }

            if (selection.Posts && bundle.Posts.Count > 0)
            {
                await ImportPostsAsync(
                    archive,
                    bundle.Posts,
                    mode,
                    sectionIds,
                    userIds,
                    postIds,
                    report,
                    cancellationToken);
            }

            if (selection.Videos && bundle.Videos.Count > 0)
            {
                await ImportVideosAsync(
                    archive,
                    bundle.Videos,
                    mode,
                    sectionIds,
                    postIds,
                    userIds,
                    report,
                    cancellationToken);
            }

            if (selection.Tasks && bundle.Tasks.Count > 0)
            {
                await ImportTasksAsync(
                    archive,
                    bundle.Tasks,
                    mode,
                    userIds,
                    postIds,
                    groupIds,
                    taskIds,
                    report,
                    cancellationToken);
            }

            if (selection.Submissions && bundle.Submissions.Count > 0)
            {
                await ImportSubmissionsAsync(
                    archive,
                    bundle.Submissions,
                    mode,
                    taskIds,
                    userIds,
                    report,
                    cancellationToken);
            }

            if (selection.Settings && bundle.Settings is { } settings && !(isReplace && report.Errors > 0))
            {
                await settingsService.UpdateAsync(
                    new SystemSettingsUpdate(
                        settings.MaxUploadSizeMb,
                        settings.MaxTaskFiles,
                        settings.MaxTaskFilesTotalMb,
                        settings.MaxVideoSizeMb,
                        settings.MaxPostImageSizeMb,
                        settings.MaxPostImagesPerStep,
                        settings.TerminologyMode,
                        settings.RegistrationMode,
                        settings.RegistrationInviteCode),
                    actorId,
                    cancellationToken);
                applicationState.SetTerminologyMode(settings.TerminologyMode);
                report.Lines.Add("Настройки и терминология обновлены.");
                report.Updated++;
            }

            if (isReplace)
            {
                if (report.Errors > 0)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    foreach (var delete in createdFileDeletes)
                    {
                        delete();
                    }

                    createdFileDeletes.Clear();
                    deferredDeletes.Clear();
                    dbContext.ChangeTracker.Clear();
                    report.Lines.Add("Импорт в режиме замены отменён: изменения не применены, база и файлы остались без изменений.");
                }
                else
                {
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }

                    foreach (var delete in deferredDeletes)
                    {
                        delete();
                    }

                    deferredDeletes.Clear();
                    createdFileDeletes.Clear();
                }
            }

            logger.LogInformation(
                "Импорт данных завершён: создано {Created}, обновлено {Updated}, пропущено {Skipped}, ошибок {Errors}",
                report.Created,
                report.Updated,
                report.Skipped,
                report.Errors);
            return report;
        }
        catch
        {
            if (isReplace)
            {
                if (transaction is not null)
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                    catch
                    {
                        // Откат уже мог завершиться ошибкой соединения.
                    }
                }

                foreach (var delete in createdFileDeletes)
                {
                    try
                    {
                        delete();
                    }
                    catch
                    {
                        // Очистка временных файлов не должна скрывать исходную ошибку.
                    }
                }

                createdFileDeletes.Clear();
                deferredDeletes.Clear();
                dbContext.ChangeTracker.Clear();
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            deferFileChanges = false;
        }
    }

    public async Task<ImportPreview> PreviewAsync(
        Stream zipStream,
        TransferSelection selection,
        TransferImportMode mode,
        bool importPasswords,
        CancellationToken cancellationToken = default)
    {
        if (!selection.Any)
        {
            throw new TransferException("Выберите хотя бы один раздел для импорта.");
        }

        if (mode == TransferImportMode.Replace && selection.Sections && (!selection.Posts || !selection.Videos))
        {
            throw new TransferException(
                "Для режима замены предметов выберите также «Темы», «Видеоролики» и связанные разделы.");
        }

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var bundle = await ReadBundleAsync(archive, cancellationToken);
        var preview = new ImportPreview
        {
            PasswordsIncluded = bundle.PasswordsIncluded && selection.Users
        };
        if (bundle.Warnings.Count > 0)
        {
            preview.Messages.AddRange(bundle.Warnings.Take(20));
        }

        if (importPasswords && selection.Users && !bundle.PasswordsIncluded)
        {
            preview.Messages.Add("В архиве нет хэшей паролей — новым пользователям будут сгенерированы временные пароли.");
        }

        if (mode == TransferImportMode.Replace)
        {
            var deletedParts = new List<string>();
            if (selection.Submissions)
            {
                var count = await dbContext.TaskSubmissions.CountAsync(cancellationToken);
                preview.Deleted += count;
                deletedParts.Add($"сдачи — {count}");
            }

            if (selection.Tasks)
            {
                var count = await dbContext.CourseTasks.CountAsync(cancellationToken);
                preview.Deleted += count;
                deletedParts.Add($"задания — {count}");
            }

            if (selection.Videos)
            {
                var count = await dbContext.Videos.CountAsync(cancellationToken);
                preview.Deleted += count;
                deletedParts.Add($"видео — {count}");
            }

            if (selection.Posts)
            {
                var count = await dbContext.Posts.CountAsync(cancellationToken);
                preview.Deleted += count;
                deletedParts.Add($"темы — {count}");
            }

            if (selection.Sections)
            {
                var count = await dbContext.Sections.CountAsync(cancellationToken);
                preview.Deleted += count;
                deletedParts.Add($"предметы — {count}");
            }

            if (deletedParts.Count > 0)
            {
                preview.Lines.Add($"Будет удалено перед импортом: {string.Join(", ", deletedParts)}.");
            }

            if (selection.Users || selection.Groups)
            {
                preview.Messages.Add("Пользователи и группы в режиме замены не удаляются, а обновляются по ключам.");
            }
        }

        await PreviewGroupsAsync(selection, bundle, preview, cancellationToken);
        var userPreview = await PreviewUsersAsync(selection, bundle, mode, preview, cancellationToken);
        var sectionPreview = await PreviewSectionsAsync(selection, bundle, mode, userPreview.HandledExportIds, preview, cancellationToken);
        await PreviewPostsAsync(selection, bundle, mode, sectionPreview.HandledExportIds, sectionPreview.ExistingIds, userPreview.HandledExportIds, preview, cancellationToken);
        await PreviewVideosAsync(selection, bundle, mode, sectionPreview.HandledExportIds, sectionPreview.ExistingIds, userPreview.HandledExportIds, preview, cancellationToken);
        var taskPreview = await PreviewTasksAsync(selection, bundle, mode, userPreview.HandledExportIds, userPreview.ExistingIds, preview, cancellationToken);
        await PreviewSubmissionsAsync(selection, bundle, mode, taskPreview.HandledExportIds, taskPreview.ExistingIds, userPreview.HandledExportIds, userPreview.ExistingIds, preview, cancellationToken);

        if (selection.Settings)
        {
            if (bundle.Settings is not null)
            {
                preview.Updated++;
                preview.Lines.Add("Настройки и терминология: будут обновлены.");
            }
            else
            {
                preview.Lines.Add("Настройки и терминология: в архиве нет данных.");
            }
        }

        return preview;
    }

    private async Task PreviewGroupsAsync(
        TransferSelection selection,
        TransferBundle bundle,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (!selection.Groups)
        {
            return;
        }

        var existing = await dbContext.Groups.AsNoTracking()
            .Select(group => group.Name)
            .ToListAsync(cancellationToken);
        var names = existing.Select(name => name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var created = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Groups)
        {
            var name = dto.Name?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > 100)
            {
                errors++;
                AddPreviewError(preview, $"Группа «{dto.Name}»: название должно быть от 1 до 100 символов.");
                continue;
            }

            if (!names.Add(name))
            {
                skipped++;
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Группы / классы", created, 0, skipped, errors);
    }

    private async Task<PreviewUserMap> PreviewUsersAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        var result = new PreviewUserMap();
        if (!selection.Users)
        {
            return result;
        }

        var existing = await dbContext.Users.AsNoTracking()
            .Select(user => new { user.Id, user.Email, user.UserName })
            .ToListAsync(cancellationToken);
        var existingByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in existing)
        {
            if (!string.IsNullOrWhiteSpace(user.Email))
            {
                existingByKey.TryAdd(user.Email.Trim(), user.Id);
            }

            if (!string.IsNullOrWhiteSpace(user.UserName))
            {
                existingByKey.TryAdd(user.UserName.Trim(), user.Id);
            }
        }

        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Users)
        {
            var email = (dto.Email ?? dto.UserName ?? string.Empty).Trim();
            var userName = (dto.UserName ?? dto.Email ?? string.Empty).Trim();
            if (userName.Length == 0)
            {
                errors++;
                AddPreviewError(preview, $"Пользователь «{dto.FullName}»: не указан email или логин.");
                continue;
            }

            string? existingId = null;
            if (!existingByKey.TryGetValue(userName, out existingId)
                && (email.Length == 0 || !existingByKey.TryGetValue(email, out existingId)))
            {
                existingId = null;
            }

            if (existingId is not null)
            {
                result.HandledExportIds.Add(dto.ExportId);
                result.ExistingIds[dto.ExportId] = existingId;
                if (mode == TransferImportMode.Append)
                {
                    skipped++;
                }
                else
                {
                    updated++;
                }
            }
            else
            {
                result.HandledExportIds.Add(dto.ExportId);
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Пользователи", created, updated, skipped, errors);
        return result;
    }

    private async Task<PreviewKeyMap> PreviewSectionsAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        HashSet<int> handledUsers,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        var result = new PreviewKeyMap();
        if (!selection.Sections)
        {
            return result;
        }

        var existingByTitle = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (mode != TransferImportMode.Replace)
        {
            var existing = await dbContext.Sections.AsNoTracking()
                .Select(section => new { section.Id, section.Title })
                .ToListAsync(cancellationToken);
            existingByTitle = existing
                .GroupBy(section => section.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
        }
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Sections)
        {
            var title = dto.Title?.Trim() ?? string.Empty;
            if (title.Length == 0 || title.Length > 200)
            {
                errors++;
                AddPreviewError(preview, $"Предмет «{dto.Title}»: название должно быть от 1 до 200 символов.");
                continue;
            }

            if (!handledUsers.Contains(dto.OwnerUserExportId))
            {
                errors++;
                AddPreviewError(preview, $"Предмет «{title}»: владелец не найден среди импортируемых пользователей.");
                continue;
            }

            result.HandledExportIds.Add(dto.ExportId);
            if (existingByTitle.TryGetValue(title, out var existingId))
            {
                result.ExistingIds[dto.ExportId] = existingId;
                if (mode == TransferImportMode.Append)
                {
                    skipped++;
                }
                else
                {
                    updated++;
                }
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Предметы", created, updated, skipped, errors);
        return result;
    }

    private async Task PreviewPostsAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        HashSet<int> handledSections,
        Dictionary<int, int> existingSections,
        HashSet<int> handledUsers,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (!selection.Posts)
        {
            return;
        }

        var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mode != TransferImportMode.Replace)
        {
            var existing = await dbContext.Posts.AsNoTracking()
                .Select(post => new { post.SectionId, post.Title })
                .ToListAsync(cancellationToken);
            existingKeys = existing
                .Select(post => PostKey(post.SectionId, post.Title.Trim()))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Posts)
        {
            var title = dto.Title?.Trim() ?? string.Empty;
            if (title.Length == 0 || title.Length > 200)
            {
                errors++;
                AddPreviewError(preview, $"Тема «{dto.Title}»: название должно быть от 1 до 200 символов.");
                continue;
            }

            if (!handledSections.Contains(dto.SectionExportId))
            {
                errors++;
                AddPreviewError(preview, $"Тема «{title}»: предмет не найден.");
                continue;
            }

            if (!handledUsers.Contains(dto.AuthorUserExportId))
            {
                errors++;
                AddPreviewError(preview, $"Тема «{title}»: автор не найден.");
                continue;
            }

            var isExisting = existingSections.TryGetValue(dto.SectionExportId, out var sectionId)
                && existingKeys.Contains(PostKey(sectionId, title));
            if (isExisting)
            {
                if (mode == TransferImportMode.Append) skipped++;
                else updated++;
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Темы и шаги", created, updated, skipped, errors);
    }

    private async Task PreviewVideosAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        HashSet<int> handledSections,
        Dictionary<int, int> existingSections,
        HashSet<int> handledUsers,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (!selection.Videos)
        {
            return;
        }

        var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mode != TransferImportMode.Replace)
        {
            var existing = await dbContext.Videos.AsNoTracking()
                .Select(video => new { video.SectionId, video.Title })
                .ToListAsync(cancellationToken);
            existingKeys = existing
                .Select(video => PostKey(video.SectionId, video.Title.Trim()))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Videos)
        {
            var title = dto.Title?.Trim() ?? string.Empty;
            if (title.Length == 0 || title.Length > 200)
            {
                errors++;
                AddPreviewError(preview, $"Видеоролик «{dto.Title}»: название должно быть от 1 до 200 символов.");
                continue;
            }

            if (!handledSections.Contains(dto.SectionExportId))
            {
                errors++;
                AddPreviewError(preview, $"Видеоролик «{title}»: предмет не найден.");
                continue;
            }

            if (!handledUsers.Contains(dto.AuthorUserExportId))
            {
                errors++;
                AddPreviewError(preview, $"Видеоролик «{title}»: автор не найден.");
                continue;
            }

            var isExisting = existingSections.TryGetValue(dto.SectionExportId, out var sectionId)
                && existingKeys.Contains(PostKey(sectionId, title));
            if (isExisting)
            {
                if (mode == TransferImportMode.Append) skipped++;
                else updated++;
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Видеоролики", created, updated, skipped, errors);
    }

    private async Task<PreviewKeyMap> PreviewTasksAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        HashSet<int> handledUsers,
        Dictionary<int, string> existingUsers,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        var result = new PreviewKeyMap();
        if (!selection.Tasks)
        {
            return result;
        }

        var existingByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (mode != TransferImportMode.Replace)
        {
            var existing = await dbContext.CourseTasks.AsNoTracking()
                .Select(task => new { task.Id, task.TeacherId, task.Title })
                .ToListAsync(cancellationToken);
            foreach (var task in existing)
            {
                existingByKey.TryAdd(TaskKey(task.TeacherId, task.Title.Trim()), task.Id);
            }
        }

        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Tasks)
        {
            var title = dto.Title?.Trim() ?? string.Empty;
            if (title.Length == 0 || title.Length > 200)
            {
                errors++;
                AddPreviewError(preview, $"Задание «{dto.Title}»: название должно быть от 1 до 200 символов.");
                continue;
            }

            if (!handledUsers.Contains(dto.TeacherUserExportId))
            {
                errors++;
                AddPreviewError(preview, $"Задание «{title}»: преподаватель не найден.");
                continue;
            }

            result.HandledExportIds.Add(dto.ExportId);
            if (existingUsers.TryGetValue(dto.TeacherUserExportId, out var teacherId)
                && existingByKey.TryGetValue(TaskKey(teacherId, title), out var existingId))
            {
                result.ExistingIds[dto.ExportId] = existingId;
                if (mode == TransferImportMode.Append) skipped++;
                else updated++;
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Задания", created, updated, skipped, errors);
        return result;
    }

    private async Task PreviewSubmissionsAsync(
        TransferSelection selection,
        TransferBundle bundle,
        TransferImportMode mode,
        HashSet<int> handledTasks,
        Dictionary<int, int> existingTasks,
        HashSet<int> handledUsers,
        Dictionary<int, string> existingUsers,
        ImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (!selection.Submissions)
        {
            return;
        }

        var existingKeys = new HashSet<string>();
        if (mode != TransferImportMode.Replace)
        {
            var existing = await dbContext.TaskSubmissions.AsNoTracking()
                .Select(submission => new { submission.TaskId, submission.StudentId, submission.SubmittedAt })
                .ToListAsync(cancellationToken);
            existingKeys = existing
                .Select(submission => SubmissionKey(submission.TaskId, submission.StudentId, submission.SubmittedAt))
                .ToHashSet();
        }
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = 0;
        foreach (var dto in bundle.Submissions)
        {
            if (!handledTasks.Contains(dto.TaskExportId))
            {
                errors++;
                AddPreviewError(preview, "Сдача пропущена: задание не найдено.");
                continue;
            }

            if (!handledUsers.Contains(dto.StudentUserExportId))
            {
                errors++;
                AddPreviewError(preview, "Сдача пропущена: студент не найден.");
                continue;
            }

            var isExisting = existingTasks.TryGetValue(dto.TaskExportId, out var taskId)
                && existingUsers.TryGetValue(dto.StudentUserExportId, out var studentId)
                && existingKeys.Contains(SubmissionKey(taskId, studentId, dto.SubmittedAt.ToUniversalTime()));
            if (isExisting)
            {
                if (mode == TransferImportMode.Append) skipped++;
                else updated++;
            }
            else
            {
                created++;
            }
        }

        preview.Created += created;
        preview.Updated += updated;
        preview.Skipped += skipped;
        preview.Errors += errors;
        AddPreviewSummary(preview, "Сдачи и успеваемость", created, updated, skipped, errors);
    }

    private sealed class PreviewKeyMap
    {
        public HashSet<int> HandledExportIds { get; } = [];
        public Dictionary<int, int> ExistingIds { get; } = [];
    }

    private sealed class PreviewUserMap
    {
        public HashSet<int> HandledExportIds { get; } = [];
        public Dictionary<int, string> ExistingIds { get; } = [];
    }

    private static void AddPreviewSummary(
        ImportPreview preview,
        string label,
        int created,
        int updated,
        int skipped,
        int errors)
    {
        var parts = new List<string> { $"будет создано {created}" };
        if (updated > 0)
        {
            parts.Add($"обновлено {updated}");
        }

        parts.Add($"пропущено {skipped}");
        if (errors > 0)
        {
            parts.Add($"ошибок {errors}");
        }

        preview.Lines.Add($"{label}: {string.Join(", ", parts)}.");
    }

    private static void AddPreviewError(ImportPreview preview, string message)
    {
        if (preview.Messages.Count < 100)
        {
            preview.Messages.Add(message);
        }
    }

    private async Task DeleteContentForReplaceAsync(
        TransferSelection selection,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();

        if (selection.Submissions)
        {
            var submissions = await dbContext.TaskSubmissions.ToListAsync(cancellationToken);
            var storedNames = submissions.Select(submission => submission.StoredName).ToList();
            dbContext.TaskSubmissions.RemoveRange(submissions);
            deferredDeletes.AddRange(storedNames.Select<string, Action>(storedName => () => storage.DeleteSubmission(storedName)));
            report.Lines.Add($"Удалено старых сдач: {storedNames.Count}.");
        }

        if (selection.Tasks)
        {
            var tasks = await dbContext.CourseTasks
                .Include(task => task.TaskGroups)
                .Include(task => task.Attachments)
                .ToListAsync(cancellationToken);
            var attachmentFiles = tasks
                .SelectMany(task => task.Attachments)
                .Select(attachment => attachment.StoredName)
                .ToList();
            // Если раздел «Сдачи» не выбран, удаление заданий всё равно каскадно удалит их сдачи.
            var remainingSubmissions = selection.Submissions
                ? []
                : await dbContext.TaskSubmissions.ToListAsync(cancellationToken);
            var submissionFiles = remainingSubmissions.Select(submission => submission.StoredName).ToList();
            dbContext.TaskSubmissions.RemoveRange(remainingSubmissions);
            dbContext.CourseTasks.RemoveRange(tasks);
            deferredDeletes.AddRange(attachmentFiles.Select<string, Action>(storedName => () => storage.DeleteTaskFile(storedName)));
            deferredDeletes.AddRange(submissionFiles.Select<string, Action>(storedName => () => storage.DeleteSubmission(storedName)));
            report.Lines.Add($"Удалено старых заданий: файлов вложений {attachmentFiles.Count}, сдач {submissionFiles.Count}.");
        }

        if (selection.Videos)
        {
            var videos = await dbContext.Videos.ToListAsync(cancellationToken);
            var videoFiles = videos.Select(video => video.StoredName).ToList();
            dbContext.Videos.RemoveRange(videos);
            deferredDeletes.AddRange(videoFiles.Select<string, Action>(storedName => () => storage.DeleteVideo(storedName)));
            report.Lines.Add($"Удалено старых видеороликов: {videoFiles.Count}.");
        }

        if (selection.Posts)
        {
            var posts = await dbContext.Posts
                .Include(post => post.Steps)
                .ThenInclude(step => step.Images)
                .ToListAsync(cancellationToken);
            var imageFiles = posts
                .SelectMany(post => post.Steps)
                .SelectMany(step => step.Images)
                .Select(image => image.StoredName)
                .ToList();
            dbContext.Posts.RemoveRange(posts);
            deferredDeletes.AddRange(imageFiles.Select<string, Action>(storedName => () => storage.DeletePostImage(storedName)));
            report.Lines.Add($"Удалено старых тем (изображений: {imageFiles.Count}).");
        }

        if (selection.Sections)
        {
            var sections = await dbContext.Sections
                .Include(section => section.GroupVisibility)
                .ToListAsync(cancellationToken);
            dbContext.Sections.RemoveRange(sections);
            report.Lines.Add($"Удалено старых предметов: {sections.Count}.");
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
    }

    private async Task ImportGroupsAsync(
        List<TransferGroupDto> groups,
        TransferImportMode mode,
        Dictionary<int, int> groupIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var skipped = 0;
        var errors = 0;
        try
        {
            var existing = await dbContext.Groups.ToListAsync(cancellationToken);
            var existingByName = existing
                .GroupBy(group => group.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var pendingByName = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
            var resolved = new Dictionary<int, Group>();

            foreach (var dto in groups)
            {
                var name = dto.Name?.Trim() ?? string.Empty;
                if (name.Length == 0 || name.Length > 100)
                {
                    errors++;
                    report.Error($"Группа «{dto.Name}»: название должно быть от 1 до 100 символов.");
                    continue;
                }

                if (existingByName.TryGetValue(name, out var existingGroup))
                {
                    groupIds[dto.ExportId] = existingGroup.Id;
                    skipped++;
                    continue;
                }

                if (pendingByName.TryGetValue(name, out var pendingGroup))
                {
                    resolved[dto.ExportId] = pendingGroup;
                    skipped++;
                    continue;
                }

                var group = new Group { Name = name };
                dbContext.Groups.Add(group);
                pendingByName[name] = group;
                resolved[dto.ExportId] = group;
                created++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var (exportId, group) in resolved)
            {
                groupIds[exportId] = group.Id;
            }

            report.Created += created;
            report.Skipped += skipped;
            report.Lines.Add($"Группы / классы: создано {created}, пропущено {skipped}, ошибок {errors}.");
        }
        catch (Exception exception)
        {
            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать группы: {exception.Message}");
            logger.LogError(exception, "Импорт групп не удался");
        }
    }

    private async Task ImportUsersAsync(
        List<TransferUserDto> users,
        TransferImportMode mode,
        bool usePasswords,
        string? actorId,
        Dictionary<int, int> groupIds,
        Dictionary<int, string> userIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var generatedPasswords = 0;
        var existingUsers = await dbContext.Users.ToListAsync(cancellationToken);
        var userByKey = new Dictionary<string, ApplicationUser>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingUsers)
        {
            if (!string.IsNullOrWhiteSpace(existing.Email))
            {
                userByKey[existing.Email.Trim()] = existing;
            }

            if (!string.IsNullOrWhiteSpace(existing.UserName))
            {
                userByKey.TryAdd(existing.UserName.Trim(), existing);
            }
        }

        foreach (var dto in users)
        {
            try
            {
                var email = (dto.Email ?? dto.UserName ?? string.Empty).Trim();
                var userName = (dto.UserName ?? dto.Email ?? string.Empty).Trim();
                if (userName.Length == 0)
                {
                    report.Error($"Пользователь «{dto.FullName}»: не указан email или логин.");
                    continue;
                }

                var fullName = string.IsNullOrWhiteSpace(dto.FullName) ? userName : dto.FullName.Trim();
                int? groupId = null;
                if (dto.GroupExportId is int groupExportId)
                {
                    if (groupIds.TryGetValue(groupExportId, out var mapped))
                    {
                        groupId = mapped;
                    }
                    else if (mode != TransferImportMode.Replace)
                    {
                        report.Messages.Add($"Пользователь {email}: группа не найдена, привязка сброшена.");
                    }
                }

                var roles = new List<string>();
                foreach (var role in dto.Roles.Where(role => !string.IsNullOrWhiteSpace(role)).Distinct())
                {
                    if (await roleManager.RoleExistsAsync(role))
                    {
                        roles.Add(role);
                    }
                }

                if (userByKey.TryGetValue(userName, out var existingByUserName)
                    || (email.Length > 0 && userByKey.TryGetValue(email, out existingByUserName)))
                {
                    var existing = existingByUserName!;
                    userIds[dto.ExportId] = existing.Id;
                    if (mode == TransferImportMode.Append)
                    {
                        skipped++;
                        continue;
                    }

                    existing.FullName = fullName;
                    existing.GroupId = groupId;
                    existing.EmailConfirmed = existing.EmailConfirmed || dto.EmailConfirmed;
                    if (!string.IsNullOrWhiteSpace(dto.PhoneNumber))
                    {
                        existing.PhoneNumber = dto.PhoneNumber;
                    }

                    if (usePasswords
                        && !string.IsNullOrWhiteSpace(dto.PasswordHash)
                        && existing.Id != actorId)
                    {
                        existing.PasswordHash = dto.PasswordHash;
                        if (!string.IsNullOrWhiteSpace(dto.SecurityStamp))
                        {
                            existing.SecurityStamp = dto.SecurityStamp;
                        }
                    }

                    await dbContext.SaveChangesAsync(cancellationToken);
                    await EnsureRolesAsync(existing, roles);
                    updated++;
                    continue;
                }

                var user = new ApplicationUser
                {
                    UserName = userName,
                    Email = email.Length > 0 ? email : null,
                    FullName = fullName,
                    GroupId = groupId,
                    EmailConfirmed = dto.EmailConfirmed,
                    PhoneNumber = dto.PhoneNumber,
                    TwoFactorEnabled = dto.TwoFactorEnabled,
                    SecurityStamp = usePasswords && !string.IsNullOrWhiteSpace(dto.SecurityStamp)
                        ? dto.SecurityStamp
                        : Guid.NewGuid().ToString()
                };

                if (usePasswords && !string.IsNullOrWhiteSpace(dto.PasswordHash))
                {
                    user.PasswordHash = dto.PasswordHash;
                }
                else
                {
                    var temporaryPassword = PasswordGenerator.Generate();
                    user.PasswordHash = userManager.PasswordHasher.HashPassword(user, temporaryPassword);
                    generatedPasswords++;
                    report.Credentials.Add(new ImportCredential(
                        fullName,
                        email.Length > 0 ? email : userName,
                        temporaryPassword));
                }

                var createResult = await userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                {
                    report.Error($"Пользователь {email}: {string.Join(" ", createResult.Errors.Select(error => error.Description))}");
                    continue;
                }

                var roleErrors = await EnsureRolesAsync(user, roles);
                if (roleErrors.Count > 0)
                {
                    report.Messages.Add($"Пользователь {email}: роли не назначены — {string.Join(" ", roleErrors)}");
                }

                userIds[dto.ExportId] = user.Id;
                userByKey[userName] = user;
                if (!string.IsNullOrWhiteSpace(user.Email))
                {
                    userByKey[user.Email] = user;
                }

                created++;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Не удалось импортировать пользователя {Email}", dto.Email);
                report.Error($"Пользователь {dto.Email ?? dto.FullName}: {exception.Message}");
            }
        }

        report.Created += created;
        report.Updated += updated;
        report.Skipped += skipped;
        var passwordNote = generatedPasswords > 0
            ? $"{(usePasswords ? "пароли из архива перенесены" : "пароли существующих пользователей сохранены")}; новым пользователям сгенерированы временные пароли: {generatedPasswords} (см. отчёт)"
            : usePasswords
                ? "пароли перенесены из архива"
                : "пароли существующих пользователей не менялись";
        report.Lines.Add($"Пользователи: создано {created}, обновлено {updated}, пропущено {skipped}; {passwordNote}.");
    }

    private async Task<List<string>> EnsureRolesAsync(ApplicationUser user, List<string> roles)
    {
        var errors = new List<string>();
        var currentRoles = await userManager.GetRolesAsync(user);
        foreach (var role in roles)
        {
            if (currentRoles.Contains(role))
            {
                continue;
            }

            var result = await userManager.AddToRoleAsync(user, role);
            if (!result.Succeeded)
            {
                errors.AddRange(result.Errors.Select(error => error.Description));
            }
        }

        return errors;
    }

    private async Task ImportSectionsAsync(
        List<TransferSectionDto> sections,
        TransferImportMode mode,
        Dictionary<int, string> userIds,
        Dictionary<int, int> groupIds,
        Dictionary<int, int> sectionIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        try
        {
            var existing = await dbContext.Sections
                .Include(section => section.GroupVisibility)
                .OrderBy(section => section.Id)
                .ToListAsync(cancellationToken);
            var existingByTitle = existing
                .GroupBy(section => section.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var pendingByTitle = new Dictionary<string, Section>(StringComparer.OrdinalIgnoreCase);
            var resolved = new Dictionary<int, Section>();

            foreach (var dto in sections)
            {
                var title = dto.Title?.Trim() ?? string.Empty;
                if (title.Length == 0 || title.Length > 200)
                {
                    report.Error($"Предмет «{dto.Title}»: название должно быть от 1 до 200 символов.");
                    continue;
                }

                if (!userIds.TryGetValue(dto.OwnerUserExportId, out var ownerId))
                {
                    report.Error($"Предмет «{title}»: владелец не найден среди импортированных пользователей.");
                    continue;
                }

                var visibilityIds = new HashSet<int>();
                foreach (var groupExportId in dto.GroupExportIds)
                {
                    if (groupIds.TryGetValue(groupExportId, out var groupId))
                    {
                        visibilityIds.Add(groupId);
                    }
                }

                if (existingByTitle.TryGetValue(title, out var existingSection))
                {
                    sectionIds[dto.ExportId] = existingSection.Id;
                    if (mode == TransferImportMode.Append)
                    {
                        skipped++;
                        continue;
                    }

                    existingSection.OwnerId = ownerId;
                    existingSection.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
                    existingSection.Icon = string.IsNullOrWhiteSpace(dto.Icon) ? null : SectionIcons.Resolve(dto.Icon);
                    existingSection.SortOrder = Math.Max(1, dto.SortOrder);
                    existingSection.VisibleToAllGroups = dto.VisibleToAllGroups;
                    SyncSectionGroups(existingSection, visibilityIds);
                    updated++;
                    continue;
                }

                if (pendingByTitle.TryGetValue(title, out var pendingSection))
                {
                    resolved[dto.ExportId] = pendingSection;
                    skipped++;
                    continue;
                }

                var section = new Section
                {
                    Title = title,
                    Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                    Icon = string.IsNullOrWhiteSpace(dto.Icon) ? null : SectionIcons.Resolve(dto.Icon),
                    SortOrder = Math.Max(1, dto.SortOrder),
                    OwnerId = ownerId,
                    VisibleToAllGroups = dto.VisibleToAllGroups
                };
                foreach (var groupId in visibilityIds)
                {
                    section.GroupVisibility.Add(new SectionGroup { GroupId = groupId });
                }

                dbContext.Sections.Add(section);
                pendingByTitle[title] = section;
                resolved[dto.ExportId] = section;
                created++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var (exportId, section) in resolved)
            {
                sectionIds[exportId] = section.Id;
            }

            report.Created += created;
            report.Updated += updated;
            report.Skipped += skipped;
            report.Lines.Add($"Предметы: создано {created}, обновлено {updated}, пропущено {skipped}.");
        }
        catch (Exception exception)
        {
            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать предметы: {exception.Message}");
            logger.LogError(exception, "Импорт предметов не удался");
        }
    }

    private static void SyncSectionGroups(Section section, HashSet<int> targetIds)
    {
        foreach (var link in section.GroupVisibility.Where(link => !targetIds.Contains(link.GroupId)).ToList())
        {
            section.GroupVisibility.Remove(link);
        }

        foreach (var groupId in targetIds.Where(groupId => section.GroupVisibility.All(link => link.GroupId != groupId)))
        {
            section.GroupVisibility.Add(new SectionGroup { SectionId = section.Id, GroupId = groupId });
        }
    }

    private async Task ImportPostsAsync(
        ZipArchive archive,
        List<TransferPostDto> posts,
        TransferImportMode mode,
        Dictionary<int, int> sectionIds,
        Dictionary<int, string> userIds,
        Dictionary<int, int> postIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var filesCreated = new List<string>();
        try
        {
            var existing = await dbContext.Posts
                .Include(post => post.Steps)
                .ThenInclude(step => step.Images)
                .OrderBy(post => post.Id)
                .ToListAsync(cancellationToken);
            var existingByKey = existing
                .GroupBy(post => PostKey(post.SectionId, post.Title), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var pendingByKey = new Dictionary<string, Post>(StringComparer.OrdinalIgnoreCase);
            var resolved = new Dictionary<int, Post>();

            foreach (var dto in posts)
            {
                var title = dto.Title?.Trim() ?? string.Empty;
                if (title.Length == 0 || title.Length > 200)
                {
                    report.Error($"Тема «{dto.Title}»: название должно быть от 1 до 200 символов.");
                    continue;
                }

                if (!sectionIds.TryGetValue(dto.SectionExportId, out var sectionId))
                {
                    report.Error($"Тема «{title}»: предмет не найден.");
                    continue;
                }

                if (!userIds.TryGetValue(dto.AuthorUserExportId, out var authorId))
                {
                    report.Error($"Тема «{title}»: автор не найден.");
                    continue;
                }

                var key = PostKey(sectionId, title);
                if (existingByKey.TryGetValue(key, out var existingPost))
                {
                    postIds[dto.ExportId] = existingPost.Id;
                    if (mode == TransferImportMode.Append)
                    {
                        skipped++;
                        continue;
                    }

                    var oldImageStoredNames = existingPost.Steps
                        .SelectMany(step => step.Images)
                        .Select(image => image.StoredName)
                        .ToList();
                    existingPost.SectionId = sectionId;
                    existingPost.AuthorId = authorId;
                    existingPost.Title = title;
                    existingPost.Summary = dto.Summary?.Trim() ?? string.Empty;
                    existingPost.Content = dto.Content?.Trim() ?? string.Empty;
                    existingPost.Status = dto.Status;
                    existingPost.CreatedAt = dto.CreatedAt.ToUniversalTime();
                    existingPost.UpdatedAt = dto.UpdatedAt.ToUniversalTime();
                    existingPost.PublishedAt = dto.PublishedAt?.ToUniversalTime();

                    dbContext.PostSteps.RemoveRange(existingPost.Steps);
                    existingPost.Steps.Clear();
                    var fileStart = filesCreated.Count;
                    await AddPostStepsAsync(archive, existingPost, dto.Steps, filesCreated, report, cancellationToken);
                    await dbContext.SaveChangesAsync(cancellationToken);
                    if (!deferFileChanges)
                    {
                        ForgetCommittedFiles(filesCreated, fileStart);
                    }

                    foreach (var storedName in oldImageStoredNames)
                    {
                        if (deferFileChanges)
                        {
                            deferredDeletes.Add(() => storage.DeletePostImage(storedName));
                        }
                        else
                        {
                            storage.DeletePostImage(storedName);
                        }
                    }

                    updated++;
                    continue;
                }

                if (pendingByKey.TryGetValue(key, out var pendingPost))
                {
                    resolved[dto.ExportId] = pendingPost;
                    skipped++;
                    continue;
                }

                var post = new Post
                {
                    SectionId = sectionId,
                    AuthorId = authorId,
                    Title = title,
                    Summary = dto.Summary?.Trim() ?? string.Empty,
                    Content = dto.Content?.Trim() ?? string.Empty,
                    Status = dto.Status,
                    CreatedAt = dto.CreatedAt.ToUniversalTime(),
                    UpdatedAt = dto.UpdatedAt.ToUniversalTime(),
                    PublishedAt = dto.PublishedAt?.ToUniversalTime()
                };
                await AddPostStepsAsync(archive, post, dto.Steps, filesCreated, report, cancellationToken);
                dbContext.Posts.Add(post);
                pendingByKey[key] = post;
                resolved[dto.ExportId] = post;
                created++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var (exportId, post) in resolved)
            {
                postIds[exportId] = post.Id;
            }

            if (!deferFileChanges)
            {
                filesCreated.Clear();
            }

            report.Created += created;
            report.Updated += updated;
            report.Skipped += skipped;
            report.Lines.Add($"Темы и шаги: создано {created}, обновлено {updated}, пропущено {skipped}.");
        }
        catch (Exception exception)
        {
            if (!deferFileChanges)
            {
                foreach (var storedName in filesCreated)
                {
                    storage.DeletePostImage(storedName);
                }
            }

            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать темы: {exception.Message}");
            logger.LogError(exception, "Импорт тем не удался");
        }
    }

    private async Task AddPostStepsAsync(
        ZipArchive archive,
        Post post,
        List<TransferStepDto> steps,
        List<string> filesCreated,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        foreach (var stepDto in steps)
        {
            var step = new PostStep
            {
                Title = string.IsNullOrWhiteSpace(stepDto.Title) ? "Шаг" : stepDto.Title.Trim(),
                Content = stepDto.Content?.Trim() ?? string.Empty,
                SortOrder = Math.Max(1, stepDto.SortOrder)
            };

            foreach (var imageDto in stepDto.Images)
            {
                var fileName = string.IsNullOrWhiteSpace(imageDto.FileName) ? "image" : imageDto.FileName.Trim();
                var imageContentType = UploadedFileStorage.ResolveImageContentType(fileName);
                if (imageContentType == "application/octet-stream")
                {
                    report.Error($"Изображение «{fileName}»: недопустимый формат файла.");
                    continue;
                }

                var storedName = BuildStoredName(fileName);
                var targetPath = storage.GetPostImagePath(storedName);
                if (!await CopyZipEntryAsync(archive, imageDto.ExportPath, targetPath, cancellationToken))
                {
                    report.Error($"Изображение «{fileName}»: файл отсутствует в архиве.");
                    continue;
                }

                filesCreated.Add(storedName);
                if (deferFileChanges)
                {
                    createdFileDeletes.Add(() => storage.DeletePostImage(storedName));
                }

                step.Images.Add(new PostImage
                {
                    FileName = fileName,
                    StoredName = storedName,
                    ContentType = imageContentType,
                    SizeBytes = imageDto.SizeBytes,
                    SortOrder = imageDto.SortOrder
                });
            }

            post.Steps.Add(step);
        }
    }

    private async Task ImportVideosAsync(
        ZipArchive archive,
        List<TransferVideoDto> videos,
        TransferImportMode mode,
        Dictionary<int, int> sectionIds,
        Dictionary<int, int> postIds,
        Dictionary<int, string> userIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var filesCreated = new List<string>();
        try
        {
            var existing = await dbContext.Videos.ToListAsync(cancellationToken);
            var byKey = existing
                .GroupBy(video => PostKey(video.SectionId, video.Title), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var dto in videos)
            {
                var title = dto.Title?.Trim() ?? string.Empty;
                if (title.Length == 0 || title.Length > 200)
                {
                    report.Error($"Видеоролик «{dto.Title}»: название должно быть от 1 до 200 символов.");
                    continue;
                }

                if (!sectionIds.TryGetValue(dto.SectionExportId, out var sectionId))
                {
                    report.Error($"Видеоролик «{title}»: предмет не найден.");
                    continue;
                }

                if (!userIds.TryGetValue(dto.AuthorUserExportId, out var authorId))
                {
                    report.Error($"Видеоролик «{title}»: автор не найден.");
                    continue;
                }

                int? postId = null;
                if (dto.PostExportId is int postExportId)
                {
                    if (postIds.TryGetValue(postExportId, out var mappedPost))
                    {
                        postId = mappedPost;
                    }
                }

                var key = PostKey(sectionId, title);
                byKey.TryGetValue(key, out var existingVideo);
                if (existingVideo is not null && mode == TransferImportMode.Append)
                {
                    skipped++;
                    continue;
                }

                if (existingVideo is null)
                {
                    if (string.IsNullOrWhiteSpace(dto.ExportPath))
                    {
                        report.Error($"Видеоролик «{title}»: файл отсутствует в архиве.");
                        continue;
                    }

                    var fileName = string.IsNullOrWhiteSpace(dto.FileName) ? "video" : dto.FileName.Trim();
                    var storedName = BuildStoredName(fileName);
                    if (!await CopyZipEntryAsync(archive, dto.ExportPath, storage.GetVideoPath(storedName), cancellationToken))
                    {
                        report.Error($"Видеоролик «{title}»: не удалось извлечь файл из архива.");
                        continue;
                    }

                    filesCreated.Add(storedName);
                    if (deferFileChanges)
                    {
                        createdFileDeletes.Add(() => storage.DeleteVideo(storedName));
                    }

                    var video = new Video
                    {
                        SectionId = sectionId,
                        PostId = postId,
                        Title = title,
                        Description = dto.Description?.Trim() ?? string.Empty,
                        FileName = fileName,
                        StoredName = storedName,
                        ContentType = UploadedFileStorage.ResolveVideoContentType(fileName),
                        SizeBytes = dto.SizeBytes,
                        UploadedAt = dto.UploadedAt.ToUniversalTime(),
                        AuthorId = authorId
                    };
                    dbContext.Videos.Add(video);
                    byKey[key] = video;
                    created++;
                    continue;
                }

                var oldStoredName = existingVideo.StoredName;
                existingVideo.SectionId = sectionId;
                existingVideo.PostId = postId;
                existingVideo.Title = title;
                existingVideo.Description = dto.Description?.Trim() ?? string.Empty;
                existingVideo.AuthorId = authorId;
                if (!string.IsNullOrWhiteSpace(dto.ExportPath))
                {
                    var fileName = string.IsNullOrWhiteSpace(dto.FileName) ? "video" : dto.FileName.Trim();
                    var storedName = BuildStoredName(fileName);
                    if (await CopyZipEntryAsync(archive, dto.ExportPath, storage.GetVideoPath(storedName), cancellationToken))
                    {
                        var fileStart = filesCreated.Count;
                        filesCreated.Add(storedName);
                        if (deferFileChanges)
                        {
                            createdFileDeletes.Add(() => storage.DeleteVideo(storedName));
                        }

                        existingVideo.FileName = fileName;
                        existingVideo.StoredName = storedName;
                        existingVideo.ContentType = UploadedFileStorage.ResolveVideoContentType(fileName);
                        existingVideo.SizeBytes = dto.SizeBytes;
                        await dbContext.SaveChangesAsync(cancellationToken);
                        if (!deferFileChanges)
                        {
                            ForgetCommittedFiles(filesCreated, fileStart);
                        }

                        if (oldStoredName != storedName)
                        {
                            if (deferFileChanges)
                            {
                                deferredDeletes.Add(() => storage.DeleteVideo(oldStoredName));
                            }
                            else
                            {
                                storage.DeleteVideo(oldStoredName);
                            }
                        }
                    }
                    else
                    {
                        report.Error($"Видеоролик «{title}»: файл из архива не найден, оставлен прежний файл.");
                    }
                }

                await dbContext.SaveChangesAsync(cancellationToken);
                updated++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            if (!deferFileChanges)
            {
                filesCreated.Clear();
            }

            report.Created += created;
            report.Updated += updated;
            report.Skipped += skipped;
            report.Lines.Add($"Видеоролики: создано {created}, обновлено {updated}, пропущено {skipped}.");
        }
        catch (Exception exception)
        {
            if (!deferFileChanges)
            {
                foreach (var storedName in filesCreated)
                {
                    storage.DeleteVideo(storedName);
                }
            }

            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать видеоролики: {exception.Message}");
            logger.LogError(exception, "Импорт видеороликов не удался");
        }
    }

    private async Task ImportTasksAsync(
        ZipArchive archive,
        List<TransferTaskDto> tasks,
        TransferImportMode mode,
        Dictionary<int, string> userIds,
        Dictionary<int, int> postIds,
        Dictionary<int, int> groupIds,
        Dictionary<int, int> taskIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var filesCreated = new List<string>();
        try
        {
            var existing = await dbContext.CourseTasks
                .Include(task => task.TaskGroups)
                .Include(task => task.Attachments)
                .OrderBy(task => task.Id)
                .ToListAsync(cancellationToken);
            var existingByKey = existing
                .GroupBy(task => TaskKey(task.TeacherId, task.Title), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var pendingByKey = new Dictionary<string, CourseTask>(StringComparer.OrdinalIgnoreCase);
            var resolved = new Dictionary<int, CourseTask>();

            foreach (var dto in tasks)
            {
                var title = dto.Title?.Trim() ?? string.Empty;
                if (title.Length == 0 || title.Length > 200)
                {
                    report.Error($"Задание «{dto.Title}»: название должно быть от 1 до 200 символов.");
                    continue;
                }

                if (!userIds.TryGetValue(dto.TeacherUserExportId, out var teacherId))
                {
                    report.Error($"Задание «{title}»: преподаватель не найден.");
                    continue;
                }

                int? postId = null;
                if (dto.PostExportId is int postExportId && postIds.TryGetValue(postExportId, out var mappedPost))
                {
                    postId = mappedPost;
                }

                var key = TaskKey(teacherId, title);
                if (existingByKey.TryGetValue(key, out var existingTask))
                {
                    taskIds[dto.ExportId] = existingTask.Id;
                    if (mode == TransferImportMode.Append)
                    {
                        skipped++;
                        continue;
                    }

                    existingTask.Description = dto.Description?.Trim() ?? string.Empty;
                    existingTask.MaxScore = Math.Clamp(dto.MaxScore, 1, 1000);
                    existingTask.Kind = dto.Kind;
                    existingTask.PostId = postId;
                    SyncTaskGroups(existingTask, dto.Groups, groupIds);
                    var oldFiles = existingTask.Attachments.Select(attachment => attachment.StoredName).ToList();
                    dbContext.TaskAttachments.RemoveRange(existingTask.Attachments);
                    existingTask.Attachments.Clear();
                    var fileStart = filesCreated.Count;
                    foreach (var attachmentDto in dto.Attachments)
                    {
                        var attachment = await CreateAttachmentAsync(archive, existingTask.Id, attachmentDto, filesCreated, report, cancellationToken);
                        if (attachment is not null)
                        {
                            existingTask.Attachments.Add(attachment);
                            dbContext.TaskAttachments.Add(attachment);
                        }
                    }

                    await dbContext.SaveChangesAsync(cancellationToken);
                    if (!deferFileChanges)
                    {
                        ForgetCommittedFiles(filesCreated, fileStart);
                    }

                    foreach (var storedName in oldFiles)
                    {
                        if (deferFileChanges)
                        {
                            deferredDeletes.Add(() => storage.DeleteTaskFile(storedName));
                        }
                        else
                        {
                            storage.DeleteTaskFile(storedName);
                        }
                    }

                    updated++;
                    continue;
                }

                if (pendingByKey.TryGetValue(key, out var pendingTask))
                {
                    resolved[dto.ExportId] = pendingTask;
                    skipped++;
                    continue;
                }

                var task = new CourseTask
                {
                    Title = title,
                    Description = dto.Description?.Trim() ?? string.Empty,
                    MaxScore = Math.Clamp(dto.MaxScore, 1, 1000),
                    Kind = dto.Kind,
                    PostId = postId,
                    TeacherId = teacherId
                };
                SyncTaskGroups(task, dto.Groups, groupIds);
                dbContext.CourseTasks.Add(task);
                foreach (var attachmentDto in dto.Attachments)
                {
                    var attachment = await CreateAttachmentAsync(archive, 0, attachmentDto, filesCreated, report, cancellationToken);
                    if (attachment is not null)
                    {
                        task.Attachments.Add(attachment);
                    }
                }

                pendingByKey[key] = task;
                resolved[dto.ExportId] = task;
                created++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var (exportId, task) in resolved)
            {
                taskIds[exportId] = task.Id;
            }

            if (!deferFileChanges)
            {
                filesCreated.Clear();
            }

            report.Created += created;
            report.Updated += updated;
            report.Skipped += skipped;
            report.Lines.Add($"Задания: создано {created}, обновлено {updated}, пропущено {skipped}.");
        }
        catch (Exception exception)
        {
            if (!deferFileChanges)
            {
                foreach (var storedName in filesCreated)
                {
                    storage.DeleteTaskFile(storedName);
                }
            }

            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать задания: {exception.Message}");
            logger.LogError(exception, "Импорт заданий не удался");
        }
    }

    private static void SyncTaskGroups(CourseTask task, List<TransferTaskGroupDto> groups, Dictionary<int, int> groupIds)
    {
        var target = new Dictionary<int, TransferTaskGroupDto>();
        foreach (var group in groups)
        {
            if (groupIds.TryGetValue(group.GroupExportId, out var groupId))
            {
                target[groupId] = group;
            }
        }

        foreach (var link in task.TaskGroups.Where(link => !target.ContainsKey(link.GroupId)).ToList())
        {
            task.TaskGroups.Remove(link);
        }

        foreach (var (groupId, dto) in target)
        {
            var link = task.TaskGroups.FirstOrDefault(item => item.GroupId == groupId);
            if (link is null)
            {
                task.TaskGroups.Add(new TaskGroup
                {
                    GroupId = groupId,
                    Deadline = dto.Deadline?.ToUniversalTime(),
                    IsOpen = dto.IsOpen
                });
            }
            else
            {
                link.Deadline = dto.Deadline?.ToUniversalTime();
                link.IsOpen = dto.IsOpen;
            }
        }
    }

    private async Task<TaskAttachment?> CreateAttachmentAsync(
        ZipArchive archive,
        int taskId,
        TransferAttachmentDto dto,
        List<string> filesCreated,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var fileName = string.IsNullOrWhiteSpace(dto.FileName) ? "file" : dto.FileName.Trim();
        if (string.IsNullOrWhiteSpace(dto.ExportPath))
        {
            report.Error($"Вложение «{fileName}»: файл отсутствует в архиве.");
            return null;
        }

        var storedName = BuildStoredName(fileName);
        if (!await CopyZipEntryAsync(archive, dto.ExportPath, storage.GetTaskFilePath(storedName), cancellationToken))
        {
            report.Error($"Вложение «{fileName}»: не удалось извлечь файл из архива.");
            return null;
        }

        filesCreated.Add(storedName);
        if (deferFileChanges)
        {
            createdFileDeletes.Add(() => storage.DeleteTaskFile(storedName));
        }

        return new TaskAttachment
        {
            TaskId = taskId,
            FileName = fileName,
            StoredName = storedName,
            ContentType = UploadedFileStorage.ResolveContentType(fileName),
            SizeBytes = dto.SizeBytes,
            UploadedAt = dto.UploadedAt.ToUniversalTime()
        };
    }

    private async Task ImportSubmissionsAsync(
        ZipArchive archive,
        List<TransferSubmissionDto> submissions,
        TransferImportMode mode,
        Dictionary<int, int> taskIds,
        Dictionary<int, string> userIds,
        ImportReport report,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var filesCreated = new List<string>();
        try
        {
            var existing = await dbContext.TaskSubmissions.ToListAsync(cancellationToken);
            var byKey = existing
                .GroupBy(submission => SubmissionKey(submission.TaskId, submission.StudentId, submission.SubmittedAt))
                .ToDictionary(group => group.Key, group => group.First());

            foreach (var dto in submissions)
            {
                if (!taskIds.TryGetValue(dto.TaskExportId, out var taskId))
                {
                    report.Error("Сдача пропущена: задание не найдено.");
                    continue;
                }

                if (!userIds.TryGetValue(dto.StudentUserExportId, out var studentId))
                {
                    report.Error("Сдача пропущена: студент не найден.");
                    continue;
                }

                var submittedAt = dto.SubmittedAt.ToUniversalTime();
                var key = SubmissionKey(taskId, studentId, submittedAt);
                if (byKey.TryGetValue(key, out var existingSubmission))
                {
                    if (mode == TransferImportMode.Append)
                    {
                        skipped++;
                        continue;
                    }

                    existingSubmission.Status = dto.Status;
                    existingSubmission.Score = dto.Score;
                    existingSubmission.Feedback = string.IsNullOrWhiteSpace(dto.Feedback) ? null : dto.Feedback.Trim();
                    existingSubmission.ReviewedAt = dto.ReviewedAt?.ToUniversalTime();
                    existingSubmission.Comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
                    existingSubmission.IsAfterRevision = dto.IsAfterRevision;
                    if (!string.IsNullOrWhiteSpace(dto.ExportPath))
                    {
                        var fileName = string.IsNullOrWhiteSpace(dto.FileName) ? "file" : dto.FileName.Trim();
                        var storedName = BuildStoredName(fileName);
                        if (await CopyZipEntryAsync(archive, dto.ExportPath, storage.GetSubmissionFilePath(storedName), cancellationToken))
                        {
                            var fileStart = filesCreated.Count;
                            filesCreated.Add(storedName);
                            if (deferFileChanges)
                            {
                                createdFileDeletes.Add(() => storage.DeleteSubmission(storedName));
                            }

                            var oldStoredName = existingSubmission.StoredName;
                            existingSubmission.FileName = fileName;
                            existingSubmission.StoredName = storedName;
                            existingSubmission.ContentType = UploadedFileStorage.ResolveContentType(fileName);
                            existingSubmission.SizeBytes = dto.SizeBytes;
                            await dbContext.SaveChangesAsync(cancellationToken);
                            if (!deferFileChanges)
                            {
                                ForgetCommittedFiles(filesCreated, fileStart);
                            }

                            if (deferFileChanges)
                            {
                                deferredDeletes.Add(() => storage.DeleteSubmission(oldStoredName));
                            }
                            else
                            {
                                storage.DeleteSubmission(oldStoredName);
                            }
                        }
                        else
                        {
                            report.Error($"Сдача «{fileName}»: файл из архива не найден, оставлен прежний файл.");
                        }
                    }

                    await dbContext.SaveChangesAsync(cancellationToken);
                    updated++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(dto.ExportPath))
                {
                    report.Error($"Сдача студента {studentId} от {submittedAt:dd.MM.yyyy HH:mm}: файл отсутствует в архиве.");
                    continue;
                }

                var newFileName = string.IsNullOrWhiteSpace(dto.FileName) ? "file" : dto.FileName.Trim();
                var newStoredName = BuildStoredName(newFileName);
                if (!await CopyZipEntryAsync(archive, dto.ExportPath, storage.GetSubmissionFilePath(newStoredName), cancellationToken))
                {
                    report.Error($"Сдача «{newFileName}»: не удалось извлечь файл из архива.");
                    continue;
                }

                filesCreated.Add(newStoredName);
                if (deferFileChanges)
                {
                    createdFileDeletes.Add(() => storage.DeleteSubmission(newStoredName));
                }

                var submission = new TaskSubmission
                {
                    TaskId = taskId,
                    StudentId = studentId,
                    FileName = newFileName,
                    StoredName = newStoredName,
                    ContentType = UploadedFileStorage.ResolveContentType(newFileName),
                    SizeBytes = dto.SizeBytes,
                    Comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim(),
                    SubmittedAt = submittedAt,
                    Status = dto.Status,
                    Score = dto.Score,
                    Feedback = string.IsNullOrWhiteSpace(dto.Feedback) ? null : dto.Feedback.Trim(),
                    ReviewedAt = dto.ReviewedAt?.ToUniversalTime(),
                    IsAfterRevision = dto.IsAfterRevision
                };
                dbContext.TaskSubmissions.Add(submission);
                byKey[key] = submission;
                created++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            if (!deferFileChanges)
            {
                filesCreated.Clear();
            }

            report.Created += created;
            report.Updated += updated;
            report.Skipped += skipped;
            report.Lines.Add($"Сдачи и успеваемость: создано {created}, обновлено {updated}, пропущено {skipped}.");
        }
        catch (Exception exception)
        {
            if (!deferFileChanges)
            {
                foreach (var storedName in filesCreated)
                {
                    storage.DeleteSubmission(storedName);
                }
            }

            dbContext.ChangeTracker.Clear();
            report.Error($"Не удалось импортировать сдачи: {exception.Message}");
            logger.LogError(exception, "Импорт сдач не удался");
        }
    }

    private static string PostKey(int sectionId, string title) =>
        $"{sectionId}:{title.Trim()}";

    private static string TaskKey(string teacherId, string title) =>
        $"{teacherId}:{title.Trim()}";

    private static string SubmissionKey(int taskId, string studentId, DateTimeOffset submittedAt) =>
        $"{taskId}:{studentId}:{submittedAt.UtcDateTime.Ticks}";

    private static string SafeExtension(string fileName, string fallback)
    {
        var extension = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length > 15)
        {
            return fallback;
        }

        return new string(extension.ToLowerInvariant().Where(character => char.IsLetterOrDigit(character) || character == '.').ToArray());
    }

    private static string BuildStoredName(string fileName)
    {
        var extension = SafeExtension(fileName, string.Empty);
        return $"{Guid.NewGuid():N}{extension}";
    }

    private static void ForgetCommittedFiles(List<string> filesCreated, int startIndex)
    {
        if (filesCreated.Count > startIndex)
        {
            filesCreated.RemoveRange(startIndex, filesCreated.Count - startIndex);
        }
    }

    private static async Task<bool> CopyZipEntryAsync(
        ZipArchive archive,
        string? exportPath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(exportPath))
        {
            return false;
        }

        var normalized = exportPath.Replace('\\', '/');
        if (normalized.Contains("..", StringComparison.Ordinal) || normalized.StartsWith('/'))
        {
            return false;
        }

        var entry = archive.GetEntry(normalized);
        if (entry is null)
        {
            return false;
        }

        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            await using var source = entry.Open();
            await using var target = new FileStream(
                targetPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                useAsync: true);
            await source.CopyToAsync(target, cancellationToken);
            return true;
        }
        catch
        {
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }

            throw;
        }
    }

}
