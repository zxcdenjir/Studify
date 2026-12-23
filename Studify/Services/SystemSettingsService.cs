using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Studify.Data;

namespace Studify.Services;

public sealed record SystemSettingsUpdate(
    int MaxUploadSizeMb,
    int MaxTaskFiles,
    int MaxTaskFilesTotalMb,
    int MaxVideoSizeMb,
    int MaxPostImageSizeMb,
    int MaxPostImagesPerStep,
    TerminologyMode TerminologyMode = TerminologyMode.GroupsTeachers,
    RegistrationMode RegistrationMode = RegistrationMode.Open,
    string? RegistrationInviteCode = null);

public sealed class SystemSettingsService(ApplicationDbContext dbContext, IMemoryCache? cache = null)
{
    private const string CacheKey = "studify:system-settings:v1";

    public async Task<SystemSetting> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cache is not null && cache.TryGetValue(CacheKey, out SystemSetting? cached) && cached is not null)
        {
            return Clone(cached);
        }

        var settings = await dbContext.SystemSettings
            .AsNoTracking()
            .Include(item => item.UpdatedBy)
            .FirstOrDefaultAsync(item => item.Id == SystemSetting.SingletonId, cancellationToken);

        settings ??= new SystemSetting();
        cache?.Set(CacheKey, Clone(settings), TimeSpan.FromMinutes(5));
        return settings;
    }

    public async Task<SystemSetting> UpdateAsync(
        SystemSettingsUpdate update,
        string? userId,
        CancellationToken cancellationToken = default)
    {
        var settings = await dbContext.SystemSettings
            .FirstOrDefaultAsync(item => item.Id == SystemSetting.SingletonId, cancellationToken);

        if (settings is null)
        {
            settings = new SystemSetting { Id = SystemSetting.SingletonId };
            dbContext.SystemSettings.Add(settings);
        }

        settings.MaxUploadSizeMb = Math.Clamp(
            update.MaxUploadSizeMb,
            SystemSetting.MinMaxUploadSizeMb,
            SystemSetting.MaxMaxUploadSizeMb);
        settings.MaxTaskFiles = Math.Clamp(
            update.MaxTaskFiles,
            SystemSetting.MinTaskFiles,
            SystemSetting.MaxTaskFilesLimit);
        settings.MaxTaskFilesTotalMb = Math.Clamp(
            update.MaxTaskFilesTotalMb,
            SystemSetting.MinTaskFilesTotalMb,
            SystemSetting.MaxTaskFilesTotalMbLimit);
        settings.MaxVideoSizeMb = Math.Clamp(
            update.MaxVideoSizeMb,
            SystemSetting.MinMaxVideoSizeMb,
            SystemSetting.MaxMaxVideoSizeMb);
        settings.MaxPostImageSizeMb = Math.Clamp(
            update.MaxPostImageSizeMb,
            SystemSetting.MinMaxPostImageSizeMb,
            SystemSetting.MaxMaxPostImageSizeMb);
        settings.MaxPostImagesPerStep = Math.Clamp(
            update.MaxPostImagesPerStep,
            SystemSetting.MinMaxPostImagesPerStep,
            SystemSetting.MaxMaxPostImagesPerStep);
        settings.TerminologyMode = Enum.IsDefined(update.TerminologyMode)
            ? update.TerminologyMode
            : TerminologyMode.GroupsTeachers;
        settings.RegistrationMode = Enum.IsDefined(update.RegistrationMode)
            ? update.RegistrationMode
            : RegistrationMode.Open;
        var inviteCode = (update.RegistrationInviteCode ?? settings.RegistrationInviteCode ?? string.Empty).Trim();
        if (inviteCode.Length > SystemSetting.MaxRegistrationInviteCodeLength)
        {
            inviteCode = inviteCode[..SystemSetting.MaxRegistrationInviteCodeLength];
        }

        if (settings.RegistrationMode == RegistrationMode.InviteOnly && inviteCode.Length == 0)
        {
            inviteCode = PasswordGenerator.Generate(SystemSetting.DefaultRegistrationInviteCodeLength);
        }

        settings.RegistrationInviteCode = inviteCode;

        settings.UpdatedAt = DateTimeOffset.UtcNow;
        settings.UpdatedById = userId;

        await dbContext.SaveChangesAsync(cancellationToken);
        cache?.Remove(CacheKey);
        return settings;
    }

    public async Task<SystemSetting> CompleteSetupAsync(
        string? userId,
        CancellationToken cancellationToken = default)
    {
        var settings = await dbContext.SystemSettings
            .FirstOrDefaultAsync(item => item.Id == SystemSetting.SingletonId, cancellationToken);

        if (settings is null)
        {
            settings = new SystemSetting { Id = SystemSetting.SingletonId };
            dbContext.SystemSettings.Add(settings);
        }

        settings.SetupCompleted = true;
        settings.UpdatedAt = DateTimeOffset.UtcNow;
        settings.UpdatedById = userId;
        await dbContext.SaveChangesAsync(cancellationToken);
        cache?.Remove(CacheKey);
        return settings;
    }

    private static SystemSetting Clone(SystemSetting settings) => new()
    {
        Id = settings.Id,
        MaxUploadSizeMb = settings.MaxUploadSizeMb,
        MaxTaskFiles = settings.MaxTaskFiles,
        MaxTaskFilesTotalMb = settings.MaxTaskFilesTotalMb,
        MaxVideoSizeMb = settings.MaxVideoSizeMb,
        MaxPostImageSizeMb = settings.MaxPostImageSizeMb,
        MaxPostImagesPerStep = settings.MaxPostImagesPerStep,
        TerminologyMode = settings.TerminologyMode,
        RegistrationMode = settings.RegistrationMode,
        RegistrationInviteCode = settings.RegistrationInviteCode,
        SetupCompleted = settings.SetupCompleted,
        UpdatedAt = settings.UpdatedAt,
        UpdatedById = settings.UpdatedById,
        UpdatedBy = settings.UpdatedBy
    };
}
