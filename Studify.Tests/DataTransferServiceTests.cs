using System.IO.Compression;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class DataTransferServiceTests
{
    private sealed class FakeEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Studify";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestHost : IAsyncDisposable
    {
        public required ServiceProvider Provider { get; init; }
        public required IServiceScope Scope { get; init; }
        public required ApplicationDbContext Db { get; init; }
        public required DataTransferService Transfer { get; init; }
        public required UserManager<ApplicationUser> Users { get; init; }
        public required RoleManager<IdentityRole> Roles { get; init; }
        public required string RootPath { get; init; }

        public async ValueTask DisposeAsync()
        {
            Scope.Dispose();
            await Provider.DisposeAsync();
            try
            {
                if (Directory.Exists(RootPath))
                {
                    Directory.Delete(RootPath, recursive: true);
                }
            }
            catch
            {
                // Временная папка не должна ломать тест.
            }
        }
    }

    private static async Task<TestHost> CreateHostAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IWebHostEnvironment>(new FakeEnvironment { ContentRootPath = root });
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseInMemoryDatabase("transfer-" + Guid.NewGuid()));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddSingleton<ApplicationState>();
        services.AddSingleton<TerminologyService>();
        services.AddScoped<SystemSettingsService>();
        services.AddScoped<UploadedFileStorage>();
        services.AddScoped<DataTransferService>();
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Groups.RemoveRange(db.Groups);
        db.SystemSettings.RemoveRange(db.SystemSettings);
        await db.SaveChangesAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { ApplicationRoles.Administrator, ApplicationRoles.Teacher, ApplicationRoles.Student })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        return new TestHost
        {
            Provider = provider,
            Scope = scope,
            Db = db,
            Transfer = scope.ServiceProvider.GetRequiredService<DataTransferService>(),
            Users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            Roles = roleManager,
            RootPath = root
        };
    }

    private static async Task SeedSourceAsync(TestHost host)
    {
        var db = host.Db;
        var storage = host.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        var group = new Group { Name = "10А" };
        db.Groups.Add(group);
        await db.SaveChangesAsync();

        var admin = TestDb.User("admin-1", "Администратор");
        admin.UserName = "admin@test.local";
        admin.Email = "admin@test.local";
        var teacher = TestDb.User("teacher-1", "Иванов Иван");
        teacher.UserName = "teacher@test.local";
        teacher.Email = "teacher@test.local";
        var student = TestDb.User("student-1", "Петров Пётр", group.Id);
        student.UserName = "student@test.local";
        student.Email = "student@test.local";

        Assert.True((await host.Users.CreateAsync(admin, "Passw0rd!")).Succeeded);
        Assert.True((await host.Users.CreateAsync(teacher, "Passw0rd!")).Succeeded);
        Assert.True((await host.Users.CreateAsync(student, "Passw0rd!")).Succeeded);
        await host.Users.AddToRoleAsync(admin, ApplicationRoles.Administrator);
        await host.Users.AddToRoleAsync(teacher, ApplicationRoles.Teacher);
        await host.Users.AddToRoleAsync(student, ApplicationRoles.Student);

        var section = new Section
        {
            Title = "Математика",
            Description = "Основы",
            Icon = "sigma",
            SortOrder = 1,
            OwnerId = teacher.Id,
            VisibleToAllGroups = false
        };
        section.GroupVisibility.Add(new SectionGroup { GroupId = group.Id });
        db.Sections.Add(section);
        await db.SaveChangesAsync();

        var post = new Post
        {
            SectionId = section.Id,
            AuthorId = teacher.Id,
            Title = "Дроби",
            Summary = "Кратко",
            Content = "Полный текст",
            Status = PostStatus.Published,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-2),
            UpdatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            PublishedAt = DateTimeOffset.UtcNow.AddDays(-1)
        };
        var step = new PostStep { Title = "Шаг 1", Content = "Текст шага", SortOrder = 1 };
        var imageStoredName = Guid.NewGuid().ToString("N") + ".png";
        await WriteFileAsync(storage.GetPostImagePath(imageStoredName), [1, 2, 3, 4]);
        step.Images.Add(new PostImage
        {
            FileName = "scheme.png",
            StoredName = imageStoredName,
            ContentType = "image/png",
            SizeBytes = 4,
            SortOrder = 1
        });
        post.Steps.Add(step);
        db.Posts.Add(post);
        await db.SaveChangesAsync();

        var videoStoredName = Guid.NewGuid().ToString("N") + ".mp4";
        await WriteFileAsync(storage.GetVideoPath(videoStoredName), [5, 6, 7]);
        db.Videos.Add(new Video
        {
            SectionId = section.Id,
            PostId = post.Id,
            AuthorId = teacher.Id,
            Title = "Видеоурок",
            Description = "Описание",
            FileName = "lesson.mp4",
            StoredName = videoStoredName,
            ContentType = "video/mp4",
            SizeBytes = 3,
            UploadedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });

        var attachmentStoredName = Guid.NewGuid().ToString("N") + ".pdf";
        await WriteFileAsync(storage.GetTaskFilePath(attachmentStoredName), [8, 9]);
        var task = new CourseTask
        {
            Title = "Домашняя работа",
            Description = "Решить номера",
            MaxScore = 20,
            Kind = CourseTaskKind.PracticalWork,
            PostId = post.Id,
            TeacherId = teacher.Id
        };
        task.TaskGroups.Add(new TaskGroup { GroupId = group.Id, IsOpen = true, Deadline = DateTimeOffset.UtcNow.AddDays(3) });
        task.Attachments.Add(new TaskAttachment
        {
            FileName = "task.pdf",
            StoredName = attachmentStoredName,
            ContentType = "application/pdf",
            SizeBytes = 2,
            UploadedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.CourseTasks.Add(task);
        await db.SaveChangesAsync();

        var submissionStoredName = Guid.NewGuid().ToString("N") + ".pdf";
        await WriteFileAsync(storage.GetSubmissionFilePath(submissionStoredName), [10, 11, 12]);
        db.TaskSubmissions.Add(new TaskSubmission
        {
            TaskId = task.Id,
            StudentId = student.Id,
            FileName = "answer.pdf",
            StoredName = submissionStoredName,
            ContentType = "application/pdf",
            SizeBytes = 3,
            Comment = "Готово",
            SubmittedAt = DateTimeOffset.UtcNow.AddHours(-2),
            Status = SubmissionStatus.Reviewed,
            Score = 18,
            Feedback = "Хорошо",
            ReviewedAt = DateTimeOffset.UtcNow.AddHours(-1),
            IsAfterRevision = false
        });

        var settings = new SystemSetting
        {
            Id = SystemSetting.SingletonId,
            MaxUploadSizeMb = 30,
            MaxTaskFiles = 5,
            MaxTaskFilesTotalMb = 500,
            MaxVideoSizeMb = 900,
            MaxPostImageSizeMb = 8,
            MaxPostImagesPerStep = 4,
            TerminologyMode = TerminologyMode.ClassesTeachers,
            SetupCompleted = true,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.SystemSettings.Add(settings);
        await db.SaveChangesAsync();
    }

    private static async Task WriteFileAsync(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(path, bytes);
    }

    [Fact]
    public async Task ExportThenImport_RoundTripsDataAndFiles()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);

        var zipPath = Path.Combine(source.RootPath, "export.zip");
        await using (var stream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            await source.Transfer.ExportAsync(stream, TransferSelection.All(passwords: true));
        }

        await using (var verifyZip = ZipFile.OpenRead(zipPath))
        {
            Assert.NotNull(verifyZip.GetEntry(DataTransferService.ManifestEntryName));
            Assert.Contains(verifyZip.Entries, entry => entry.FullName.StartsWith("files/images/"));
            Assert.Contains(verifyZip.Entries, entry => entry.FullName.StartsWith("files/videos/"));
            Assert.Contains(verifyZip.Entries, entry => entry.FullName.StartsWith("files/task-files/"));
            Assert.Contains(verifyZip.Entries, entry => entry.FullName.StartsWith("files/submission-files/"));
        }

        await using var destination = await CreateHostAsync();
        var report = await ImportFromFileAsync(destination, zipPath, TransferSelection.All(passwords: true));

        Assert.Equal(0, report.Errors);
        Assert.True(report.Created > 0);
        Assert.Collection(
            destination.Db.Groups.ToList(),
            group => Assert.Equal("10А", group.Name));
        Assert.Equal(3, await destination.Db.Users.CountAsync());
        Assert.Equal("Иванов Иван", (await destination.Db.Users.SingleAsync(user => user.Email == "teacher@test.local")).FullName);
        var importedTeacher = await destination.Users.FindByEmailAsync("teacher@test.local");
        Assert.NotNull(importedTeacher);
        Assert.Contains(ApplicationRoles.Teacher, await destination.Users.GetRolesAsync(importedTeacher));
        Assert.True(await destination.Users.CheckPasswordAsync(importedTeacher, "Passw0rd!"));
        Assert.Empty(report.Credentials);

        var importedStudent = await destination.Db.Users
            .Include(user => user.Group)
            .SingleAsync(user => user.Email == "student@test.local");
        Assert.Equal("10А", importedStudent.Group!.Name);

        var section = await destination.Db.Sections
            .Include(item => item.GroupVisibility)
            .Include(item => item.Owner)
            .SingleAsync();
        Assert.Equal("Математика", section.Title);
        Assert.Equal("Иванов Иван", section.Owner.FullName);
        Assert.False(section.VisibleToAllGroups);
        Assert.Single(section.GroupVisibility);

        var post = await destination.Db.Posts
            .Include(item => item.Steps)
            .ThenInclude(step => step.Images)
            .SingleAsync();
        Assert.Equal("Дроби", post.Title);
        var importedImage = post.Steps.Single().Images.Single();
        var storage = destination.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        Assert.True(File.Exists(storage.GetPostImagePath(importedImage.StoredName)));

        var video = await destination.Db.Videos.SingleAsync();
        Assert.Equal("Видеоурок", video.Title);
        Assert.Equal(post.Id, video.PostId);
        Assert.True(File.Exists(storage.GetVideoPath(video.StoredName)));

        var task = await destination.Db.CourseTasks
            .Include(item => item.TaskGroups)
            .Include(item => item.Attachments)
            .SingleAsync();
        Assert.Equal("Домашняя работа", task.Title);
        Assert.Equal(20, task.MaxScore);
        Assert.Single(task.TaskGroups);
        Assert.True(task.TaskGroups.Single().IsOpen);
        Assert.Single(task.Attachments);
        Assert.True(File.Exists(storage.GetTaskFilePath(task.Attachments.Single().StoredName)));

        var submission = await destination.Db.TaskSubmissions.SingleAsync();
        Assert.Equal(18, submission.Score);
        Assert.Equal("Хорошо", submission.Feedback);
        Assert.True(File.Exists(storage.GetSubmissionFilePath(submission.StoredName)));

        var settings = await destination.Db.SystemSettings.SingleAsync();
        Assert.Equal(30, settings.MaxUploadSizeMb);
        Assert.Equal(TerminologyMode.ClassesTeachers, settings.TerminologyMode);
        // Импорт настроек не завершает первичную настройку — это делает мастер.
        Assert.False(settings.SetupCompleted);

        // Повторный импорт в режиме «Дополнить» не должен создавать дубликаты.
        var repeat = await ImportFromFileAsync(destination, zipPath, TransferSelection.All(passwords: true));
        Assert.Equal(0, repeat.Created);
        Assert.Equal(1, await destination.Db.Posts.CountAsync());
        Assert.Equal(1, await destination.Db.TaskSubmissions.CountAsync());
    }

    private static Task<ImportReport> ImportFromFileAsync(TestHost host, string zipPath, TransferSelection selection) =>
        ImportFromFileAsync(host, zipPath, selection, TransferImportMode.Append, passwords: true);

    private static async Task<ImportReport> ImportFromFileAsync(
        TestHost host,
        string zipPath,
        TransferSelection selection,
        TransferImportMode mode,
        bool passwords)
    {
        await using var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await host.Transfer.ImportAsync(
            stream,
            selection,
            mode,
            importPasswords: passwords,
            actorId: "admin-1",
            actorName: "Администратор");
    }

    private static async Task<string> ExportToFileAsync(
        TestHost host,
        string fileName,
        TransferSelection selection)
    {
        var zipPath = Path.Combine(host.RootPath, fileName);
        await using var stream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        await host.Transfer.ExportAsync(stream, selection);
        return zipPath;
    }

    [Fact]
    public async Task ImportWithoutPasswords_GeneratesCredentialsForNewUsers()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);
        var zipPath = await ExportToFileAsync(source, "no-passwords.zip", TransferSelection.All(passwords: false));

        await using (var zip = ZipFile.OpenRead(zipPath))
        {
            var entry = zip.GetEntry(DataTransferService.ManifestEntryName)!;
            using var reader = new StreamReader(entry.Open());
            var json = await reader.ReadToEndAsync();
            Assert.DoesNotContain("passwordHash", json, StringComparison.OrdinalIgnoreCase);
        }

        await using var destination = await CreateHostAsync();
        var report = await ImportFromFileAsync(
            destination,
            zipPath,
            TransferSelection.All(passwords: false),
            TransferImportMode.Append,
            passwords: false);

        Assert.Equal(0, report.Errors);
        Assert.Equal(3, report.Credentials.Count);
        Assert.All(report.Credentials, credential => Assert.False(string.IsNullOrWhiteSpace(credential.Password)));
        Assert.Contains(report.Lines, line => line.Contains("временные пароли: 3", StringComparison.OrdinalIgnoreCase));

        foreach (var credential in report.Credentials)
        {
            var user = await destination.Users.FindByEmailAsync(credential.Email);
            Assert.NotNull(user);
            Assert.True(await destination.Users.CheckPasswordAsync(user, credential.Password));
        }
    }

    [Fact]
    public async Task ImportVideosOnly_SavesVideoAndFile()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);
        var selection = new TransferSelection
        {
            Groups = true,
            Users = true,
            Sections = true,
            Posts = true,
            Videos = true,
            Passwords = true
        };
        var zipPath = await ExportToFileAsync(source, "videos-only.zip", selection);

        await using var destination = await CreateHostAsync();
        var report = await ImportFromFileAsync(destination, zipPath, selection, TransferImportMode.Append, passwords: true);

        Assert.Equal(0, report.Errors);
        var video = await destination.Db.Videos.SingleAsync();
        Assert.Equal("Видеоурок", video.Title);
        var storage = destination.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        Assert.True(File.Exists(storage.GetVideoPath(video.StoredName)));
        Assert.Equal(1, await destination.Db.Posts.CountAsync());
    }

    [Fact]
    public async Task UpdateMode_UpdatesExistingContentWithoutDuplicates()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);
        var all = TransferSelection.All(passwords: true);
        var initialZip = await ExportToFileAsync(source, "initial.zip", all);

        await using var destination = await CreateHostAsync();
        var initialReport = await ImportFromFileAsync(destination, initialZip, all, TransferImportMode.Append, passwords: true);
        Assert.Equal(0, initialReport.Errors);
        var storage = destination.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        var oldImageStoredName = (await destination.Db.PostImages.AsNoTracking().SingleAsync()).StoredName;
        var oldAttachmentStoredName = (await destination.Db.TaskAttachments.AsNoTracking().SingleAsync()).StoredName;
        var oldSubmissionStoredName = (await destination.Db.TaskSubmissions.AsNoTracking().SingleAsync()).StoredName;

        // Меняем данные в источнике, сохраняя естественные ключи.
        var sourceStorage = source.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        var secondGroup = new Group { Name = "10Б" };
        source.Db.Groups.Add(secondGroup);
        await source.Db.SaveChangesAsync();
        var section = await source.Db.Sections.Include(item => item.GroupVisibility).SingleAsync();
        section.Description = "Обновлённое описание";
        section.GroupVisibility.Add(new SectionGroup { GroupId = secondGroup.Id });
        var post = await source.Db.Posts.Include(item => item.Steps).ThenInclude(step => step.Images).SingleAsync();
        post.Content = "Обновлённый текст темы";
        post.Steps.Single().Title = "Новый шаг";
        var oldSourceImage = post.Steps.Single().Images.Single();
        sourceStorage.DeletePostImage(oldSourceImage.StoredName);
        var newSourceImageStored = Guid.NewGuid().ToString("N") + ".png";
        await WriteFileAsync(sourceStorage.GetPostImagePath(newSourceImageStored), [21, 22, 23]);
        oldSourceImage.StoredName = newSourceImageStored;
        oldSourceImage.SizeBytes = 3;
        var task = await source.Db.CourseTasks.Include(item => item.TaskGroups).Include(item => item.Attachments).SingleAsync();
        task.Description = "Обновлённое задание";
        task.MaxScore = 50;
        task.TaskGroups.Single().IsOpen = false;
        var oldSourceAttachment = task.Attachments.Single();
        sourceStorage.DeleteTaskFile(oldSourceAttachment.StoredName);
        var newSourceAttachmentStored = Guid.NewGuid().ToString("N") + ".pdf";
        await WriteFileAsync(sourceStorage.GetTaskFilePath(newSourceAttachmentStored), [31, 32]);
        oldSourceAttachment.StoredName = newSourceAttachmentStored;
        oldSourceAttachment.SizeBytes = 2;
        var submission = await source.Db.TaskSubmissions.SingleAsync();
        submission.Score = 25;
        submission.Feedback = "Отличная доработка";
        await source.Db.SaveChangesAsync();

        var updatedZip = await ExportToFileAsync(source, "updated.zip", all);
        var report = await ImportFromFileAsync(destination, updatedZip, all, TransferImportMode.Update, passwords: true);

        Assert.True(report.Errors == 0, string.Join(" | ", report.Messages));
        // В источнике появилась вторая группа — она создаётся, остальные записи обновляются.
        Assert.Equal(1, report.Created);
        Assert.True(report.Updated > 0);
        Assert.Equal(2, await destination.Db.Groups.CountAsync());
        Assert.Equal(1, await destination.Db.Sections.CountAsync());
        var updatedSection = await destination.Db.Sections.Include(item => item.GroupVisibility).SingleAsync();
        Assert.Equal("Обновлённое описание", updatedSection.Description);
        Assert.Equal(2, updatedSection.GroupVisibility.Count);
        var updatedPost = await destination.Db.Posts.Include(item => item.Steps).ThenInclude(step => step.Images).SingleAsync();
        Assert.Equal("Обновлённый текст темы", updatedPost.Content);
        Assert.Equal("Новый шаг", updatedPost.Steps.Single().Title);
        Assert.False(File.Exists(storage.GetPostImagePath(oldImageStoredName)));
        Assert.True(File.Exists(storage.GetPostImagePath(updatedPost.Steps.Single().Images.Single().StoredName)));
        var updatedTask = await destination.Db.CourseTasks.Include(item => item.TaskGroups).Include(item => item.Attachments).SingleAsync();
        Assert.Equal("Обновлённое задание", updatedTask.Description);
        Assert.Equal(50, updatedTask.MaxScore);
        Assert.False(updatedTask.TaskGroups.Single().IsOpen);
        Assert.False(File.Exists(storage.GetTaskFilePath(oldAttachmentStoredName)));
        Assert.True(File.Exists(storage.GetTaskFilePath(updatedTask.Attachments.Single().StoredName)));
        var updatedSubmission = await destination.Db.TaskSubmissions.SingleAsync();
        Assert.Equal(25, updatedSubmission.Score);
        Assert.Equal("Отличная доработка", updatedSubmission.Feedback);
        Assert.False(File.Exists(storage.GetSubmissionFilePath(oldSubmissionStoredName)));
        Assert.True(File.Exists(storage.GetSubmissionFilePath(updatedSubmission.StoredName)));
    }

    [Fact]
    public async Task PreviewAsync_CountsOperationsWithoutChangingData()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);
        var all = TransferSelection.All(passwords: true);
        var zipPath = await ExportToFileAsync(source, "preview.zip", all);

        await using var destination = await CreateHostAsync();
        await using (var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var preview = await destination.Transfer.PreviewAsync(stream, all, TransferImportMode.Append, importPasswords: true);
            Assert.Equal(0, preview.Errors);
            Assert.True(preview.Created > 0);
            Assert.Equal(0, preview.Deleted);
            Assert.Contains(preview.Lines, line => line.StartsWith("Пользователи", StringComparison.Ordinal));
        }

        Assert.Equal(0, await destination.Db.Users.CountAsync());
        Assert.Equal(0, await destination.Db.Groups.CountAsync());
        Assert.Equal(0, await destination.Db.Posts.CountAsync());

        await ImportFromFileAsync(destination, zipPath, all, TransferImportMode.Append, passwords: true);
        await using (var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var preview = await destination.Transfer.PreviewAsync(stream, all, TransferImportMode.Append, importPasswords: true);
            Assert.Equal(0, preview.Errors);
            Assert.Equal(0, preview.Created);
            Assert.True(preview.Skipped > 0);
            Assert.True(preview.Updated > 0); // настройки
        }

        var postsBefore = await destination.Db.Posts.CountAsync();
        await using (var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var preview = await destination.Transfer.PreviewAsync(stream, all, TransferImportMode.Replace, importPasswords: true);
            Assert.Equal(0, preview.Errors);
            Assert.Equal(5, preview.Deleted);
            Assert.True(preview.Created > 0);
        }

        Assert.Equal(postsBefore, await destination.Db.Posts.CountAsync());
        Assert.Equal(1, await destination.Db.Videos.CountAsync());
    }

    [Fact]
    public async Task ReplaceMode_RemovesOldContentAndImportsArchive()
    {
        await using var source = await CreateHostAsync();
        await SeedSourceAsync(source);
        var all = TransferSelection.All(passwords: true);
        var zipPath = await ExportToFileAsync(source, "replace.zip", all);

        await using var destination = await CreateHostAsync();
        await ImportFromFileAsync(destination, zipPath, all, TransferImportMode.Append, passwords: true);
        var storage = destination.Scope.ServiceProvider.GetRequiredService<UploadedFileStorage>();
        var oldSubmissionStoredName = (await destination.Db.TaskSubmissions.AsNoTracking().SingleAsync()).StoredName;

        // Добавляем контент, которого нет в архиве, — режим замены должен его удалить.
        var section = await destination.Db.Sections.SingleAsync();
        var teacher = await destination.Db.Users.SingleAsync(user => user.Email == "teacher@test.local");
        var legacyPost = new Post
        {
            SectionId = section.Id,
            AuthorId = teacher.Id,
            Title = "Старая тема",
            Summary = string.Empty,
            Content = string.Empty,
            Status = PostStatus.Published,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var legacyImageStoredName = Guid.NewGuid().ToString("N") + ".png";
        await WriteFileAsync(storage.GetPostImagePath(legacyImageStoredName), [99, 98]);
        var legacyStep = new PostStep { Title = "Старый шаг", Content = "Текст", SortOrder = 1 };
        legacyStep.Images.Add(new PostImage
        {
            FileName = "legacy.png",
            StoredName = legacyImageStoredName,
            ContentType = "image/png",
            SizeBytes = 2,
            SortOrder = 1
        });
        legacyPost.Steps.Add(legacyStep);
        destination.Db.Posts.Add(legacyPost);
        var legacyVideoStoredName = Guid.NewGuid().ToString("N") + ".mp4";
        await WriteFileAsync(storage.GetVideoPath(legacyVideoStoredName), [97, 96]);
        destination.Db.Videos.Add(new Video
        {
            SectionId = section.Id,
            AuthorId = teacher.Id,
            Title = "Старое видео",
            Description = string.Empty,
            FileName = "legacy.mp4",
            StoredName = legacyVideoStoredName,
            ContentType = "video/mp4",
            SizeBytes = 2,
            UploadedAt = DateTimeOffset.UtcNow
        });
        await destination.Db.SaveChangesAsync();

        var report = await ImportFromFileAsync(destination, zipPath, all, TransferImportMode.Replace, passwords: true);

        Assert.Equal(0, report.Errors);
        Assert.Equal(1, await destination.Db.Sections.CountAsync());
        Assert.Equal(1, await destination.Db.Posts.CountAsync());
        Assert.Equal("Дроби", (await destination.Db.Posts.SingleAsync()).Title);
        Assert.Equal(1, await destination.Db.Videos.CountAsync());
        Assert.Equal("Видеоурок", (await destination.Db.Videos.SingleAsync()).Title);
        Assert.Equal(1, await destination.Db.TaskSubmissions.CountAsync());
        Assert.Equal(1, await destination.Db.CourseTasks.CountAsync());
        Assert.False(File.Exists(storage.GetPostImagePath(legacyImageStoredName)));
        Assert.False(File.Exists(storage.GetVideoPath(legacyVideoStoredName)));
        Assert.False(File.Exists(storage.GetSubmissionFilePath(oldSubmissionStoredName)));
        var importedImage = await destination.Db.PostImages.SingleAsync();
        Assert.True(File.Exists(storage.GetPostImagePath(importedImage.StoredName)));
        var importedSubmission = await destination.Db.TaskSubmissions.SingleAsync();
        Assert.True(File.Exists(storage.GetSubmissionFilePath(importedSubmission.StoredName)));
        Assert.Equal(1, await destination.Db.Groups.CountAsync());
        Assert.Equal(3, await destination.Db.Users.CountAsync());
    }

    [Fact]
    public async Task PreviewAsync_RejectsArchiveOverEntryLimit()
    {
        await using var host = await CreateHostAsync();
        await using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var index = 0; index <= TransferLimits.MaxEntries; index++)
            {
                archive.CreateEntry($"extra/{index}.txt");
            }
        }

        stream.Position = 0;
        var exception = await Assert.ThrowsAsync<TransferException>(() =>
            host.Transfer.PreviewAsync(stream, TransferSelection.All(), TransferImportMode.Append, importPasswords: false));

        Assert.Contains("слишком много файлов", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
