namespace Studify.Data;

// Настройки платформы хранятся одной строкой (Id = 1).
public sealed class SystemSetting
{
    public const int SingletonId = 1;

    public const int DefaultMaxUploadSizeMb = 25;
    public const int MinMaxUploadSizeMb = 1;
    public const int MaxMaxUploadSizeMb = 1024;

    public const int DefaultTaskFiles = 10;
    public const int MinTaskFiles = 1;
    public const int MaxTaskFilesLimit = 50;

    public const int DefaultTaskFilesTotalMb = 1024;
    public const int MinTaskFilesTotalMb = 1;
    public const int MaxTaskFilesTotalMbLimit = 4096;

    public const int DefaultMaxVideoSizeMb = 1024;
    public const int MinMaxVideoSizeMb = 1;
    public const int MaxMaxVideoSizeMb = 4096;

    public const int DefaultMaxPostImageSizeMb = 10;
    public const int MinMaxPostImageSizeMb = 1;
    public const int MaxMaxPostImageSizeMb = 100;

    public const int DefaultMaxPostImagesPerStep = 6;
    public const int MinMaxPostImagesPerStep = 1;
    public const int MaxMaxPostImagesPerStep = 20;

    public const int MaxRegistrationInviteCodeLength = 64;
    public const int DefaultRegistrationInviteCodeLength = 16;

    // Верхняя граница тела запроса для Program.cs: самый большой загружаемый объект —
    // видео или суммарные вложения задания до 4096 МБ плюс запас на multipart-обёртку.
    public const int MaxServerPayloadMb = 4200;
    public const int MaxKestrelRequestBodyMb = MaxServerPayloadMb + 32;

    public int Id { get; set; } = SingletonId;
    public int MaxUploadSizeMb { get; set; } = DefaultMaxUploadSizeMb;
    public int MaxTaskFiles { get; set; } = DefaultTaskFiles;
    public int MaxTaskFilesTotalMb { get; set; } = DefaultTaskFilesTotalMb;
    public int MaxVideoSizeMb { get; set; } = DefaultMaxVideoSizeMb;
    public int MaxPostImageSizeMb { get; set; } = DefaultMaxPostImageSizeMb;
    public int MaxPostImagesPerStep { get; set; } = DefaultMaxPostImagesPerStep;
    public TerminologyMode TerminologyMode { get; set; } = TerminologyMode.GroupsTeachers;
    public RegistrationMode RegistrationMode { get; set; } = RegistrationMode.Open;
    public string RegistrationInviteCode { get; set; } = string.Empty;
    public bool SetupCompleted { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedById { get; set; }
    public ApplicationUser? UpdatedBy { get; set; }

    public static long MegabytesToBytes(int megabytes) => megabytes * 1024L * 1024L;

    public static long UploadBytes(int megabytes) =>
        MegabytesToBytes(Math.Clamp(megabytes, MinMaxUploadSizeMb, MaxMaxUploadSizeMb));

    public static string UploadLabel(int megabytes) =>
        FormatMegabytes(Math.Clamp(megabytes, MinMaxUploadSizeMb, MaxMaxUploadSizeMb));

    public static string FormatMegabytes(int megabytes) =>
        megabytes >= 1024 && megabytes % 1024 == 0
            ? $"{megabytes / 1024} ГБ"
            : $"{megabytes} МБ";
}
