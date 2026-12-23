using Studify.Data;

namespace Studify.Services;

public static class TransferCategories
{
    public const string Groups = "groups";
    public const string Users = "users";
    public const string Sections = "sections";
    public const string Posts = "posts";
    public const string Videos = "videos";
    public const string Tasks = "tasks";
    public const string Submissions = "submissions";
    public const string Settings = "settings";
    public const string Passwords = "passwords";

    public static readonly (string Key, string Title, string Hint)[] All =
    [
        (Groups, "Группы / классы", "Названия групп или классов"),
        (Users, "Пользователи", "Учётные записи, роли и привязка к группам"),
        (Sections, "Предметы", "Название, описание, иконка, владелец и видимость"),
        (Posts, "Темы, шаги и изображения", "Теория по шагам вместе с файлами изображений"),
        (Videos, "Видеоролики", "Карточки видео и видеофайлы"),
        (Tasks, "Задания и вложения", "Задания, практические работы, сроки и файлы вложений"),
        (Submissions, "Сдачи и успеваемость", "Попытки, оценки, отзывы и файлы работ"),
        (Settings, "Настройки и терминология", "Лимиты загрузок и режим терминов")
    ];

    public static string Title(string key, bool school) => key switch
    {
        Groups => school ? "Классы" : "Учебные группы",
        _ => All.First(category => category.Key == key).Title
    };

    public static string Hint(string key, bool school) => key switch
    {
        Groups => school ? "Названия классов" : "Названия групп",
        _ => All.First(category => category.Key == key).Hint
    };
}

public enum TransferImportMode
{
    Append = 0,
    Update = 1,
    Replace = 2
}

public sealed class TransferSelection
{
    public bool Groups { get; set; }
    public bool Users { get; set; }
    public bool Sections { get; set; }
    public bool Posts { get; set; }
    public bool Videos { get; set; }
    public bool Tasks { get; set; }
    public bool Submissions { get; set; }
    public bool Settings { get; set; }
    public bool Passwords { get; set; }

    public static TransferSelection All(bool passwords = false) => new()
    {
        Groups = true,
        Users = true,
        Sections = true,
        Posts = true,
        Videos = true,
        Tasks = true,
        Submissions = true,
        Settings = true,
        Passwords = passwords
    };

    public IEnumerable<string> Keys()
    {
        if (Groups) yield return TransferCategories.Groups;
        if (Users) yield return TransferCategories.Users;
        if (Sections) yield return TransferCategories.Sections;
        if (Posts) yield return TransferCategories.Posts;
        if (Videos) yield return TransferCategories.Videos;
        if (Tasks) yield return TransferCategories.Tasks;
        if (Submissions) yield return TransferCategories.Submissions;
        if (Settings) yield return TransferCategories.Settings;
    }

    public bool Any => Groups || Users || Sections || Posts || Videos || Tasks || Submissions || Settings;
}

public sealed class TransferException(string message) : Exception(message);

public sealed class TransferBundle
{
    public string App { get; set; } = "Studify";
    public int FormatVersion { get; set; } = 1;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<string> Categories { get; set; } = [];
    public bool PasswordsIncluded { get; set; }
    public TerminologyMode TerminologyMode { get; set; }
    public TransferSettingsDto? Settings { get; set; }
    public List<TransferGroupDto> Groups { get; set; } = [];
    public List<TransferUserDto> Users { get; set; } = [];
    public List<TransferSectionDto> Sections { get; set; } = [];
    public List<TransferPostDto> Posts { get; set; } = [];
    public List<TransferVideoDto> Videos { get; set; } = [];
    public List<TransferTaskDto> Tasks { get; set; } = [];
    public List<TransferSubmissionDto> Submissions { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

public sealed class TransferSettingsDto
{
    public int MaxUploadSizeMb { get; set; }
    public int MaxTaskFiles { get; set; }
    public int MaxTaskFilesTotalMb { get; set; }
    public int MaxVideoSizeMb { get; set; }
    public int MaxPostImageSizeMb { get; set; }
    public int MaxPostImagesPerStep { get; set; }
    public TerminologyMode TerminologyMode { get; set; }
    public RegistrationMode RegistrationMode { get; set; }
    public string? RegistrationInviteCode { get; set; }
}

public sealed class TransferGroupDto
{
    public int ExportId { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class TransferUserDto
{
    public int ExportId { get; set; }
    public string? Email { get; set; }
    public string? UserName { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int? GroupExportId { get; set; }
    public List<string> Roles { get; set; } = [];
    public bool EmailConfirmed { get; set; } = true;
    public string? PhoneNumber { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; set; }
}

public sealed class TransferSectionDto
{
    public int ExportId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public int OwnerUserExportId { get; set; }
    public bool VisibleToAllGroups { get; set; } = true;
    public List<int> GroupExportIds { get; set; } = [];
}

public sealed class TransferPostDto
{
    public int ExportId { get; set; }
    public int SectionExportId { get; set; }
    public int AuthorUserExportId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public PostStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public List<TransferStepDto> Steps { get; set; } = [];
}

public sealed class TransferStepDto
{
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public List<TransferImageDto> Images { get; set; } = [];
}

public sealed class TransferImageDto
{
    public string FileName { get; set; } = string.Empty;
    public string? ExportPath { get; set; }
    public string ContentType { get; set; } = "image/jpeg";
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
}

public sealed class TransferVideoDto
{
    public int ExportId { get; set; }
    public int SectionExportId { get; set; }
    public int? PostExportId { get; set; }
    public int AuthorUserExportId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string? ExportPath { get; set; }
    public string ContentType { get; set; } = "video/mp4";
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class TransferTaskDto
{
    public int ExportId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int MaxScore { get; set; } = 100;
    public CourseTaskKind Kind { get; set; }
    public int TeacherUserExportId { get; set; }
    public int? PostExportId { get; set; }
    public List<TransferTaskGroupDto> Groups { get; set; } = [];
    public List<TransferAttachmentDto> Attachments { get; set; } = [];
}

public sealed class TransferTaskGroupDto
{
    public int GroupExportId { get; set; }
    public DateTimeOffset? Deadline { get; set; }
    public bool IsOpen { get; set; }
}

public sealed class TransferAttachmentDto
{
    public string FileName { get; set; } = string.Empty;
    public string? ExportPath { get; set; }
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class TransferSubmissionDto
{
    public int ExportId { get; set; }
    public int TaskExportId { get; set; }
    public int StudentUserExportId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? ExportPath { get; set; }
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string? Comment { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public SubmissionStatus Status { get; set; }
    public int? Score { get; set; }
    public string? Feedback { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public bool IsAfterRevision { get; set; }
}

public static class TransferLimits
{
    public const long MaxArchiveBytes = 2L * 1024 * 1024 * 1024;
    public const long MaxUncompressedBytes = 8L * 1024 * 1024 * 1024;
    public const int MaxEntries = 5000;
    public const long MaxManifestBytes = 50L * 1024 * 1024;
}

public sealed class ImportPreview
{
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Deleted { get; set; }
    public int Errors { get; set; }
    public bool PasswordsIncluded { get; set; }
    public List<string> Lines { get; set; } = [];
    public List<string> Messages { get; set; } = [];
}

public sealed record TransferPreviewEntry(
    string FilePath,
    ImportPreview Preview,
    TransferSelection Selection,
    TransferImportMode Mode,
    bool UsePasswords,
    bool ConfirmReplace);

public sealed record ImportCredential(string FullName, string Email, string Password);

public sealed class ImportReport
{
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public List<string> Lines { get; set; } = [];
    public List<string> Messages { get; set; } = [];
    public List<ImportCredential> Credentials { get; set; } = [];

    public void Error(string message)
    {
        Errors++;
        if (Messages.Count < 100)
        {
            Messages.Add(message);
        }
    }
}
