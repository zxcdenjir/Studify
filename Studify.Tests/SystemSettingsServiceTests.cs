using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class SystemSettingsServiceTests
{
    [Fact]
    public async Task GetAsync_ReturnsDefaultsWhenRowIsMissing()
    {
        await using var db = TestDb.Create();
        var service = new SystemSettingsService(db);

        var settings = await service.GetAsync();

        Assert.Equal(SystemSetting.DefaultMaxUploadSizeMb, settings.MaxUploadSizeMb);
        Assert.Equal(SystemSetting.DefaultTaskFiles, settings.MaxTaskFiles);
        Assert.Equal(SystemSetting.DefaultMaxVideoSizeMb, settings.MaxVideoSizeMb);
    }

    [Fact]
    public async Task UpdateAsync_ClampsValuesAndPersistsUtc()
    {
        await using var db = TestDb.Create();
        var service = new SystemSettingsService(db);

        var saved = await service.UpdateAsync(
            new SystemSettingsUpdate(
                MaxUploadSizeMb: 99999,
                MaxTaskFiles: -10,
                MaxTaskFilesTotalMb: 0,
                MaxVideoSizeMb: 99999,
                MaxPostImageSizeMb: 0,
                MaxPostImagesPerStep: 999),
            "admin-1");

        Assert.Equal(SystemSetting.MaxMaxUploadSizeMb, saved.MaxUploadSizeMb);
        Assert.Equal(SystemSetting.MinTaskFiles, saved.MaxTaskFiles);
        Assert.Equal(SystemSetting.MinTaskFilesTotalMb, saved.MaxTaskFilesTotalMb);
        Assert.Equal(SystemSetting.MaxMaxVideoSizeMb, saved.MaxVideoSizeMb);
        Assert.Equal(SystemSetting.MinMaxPostImageSizeMb, saved.MaxPostImageSizeMb);
        Assert.Equal(SystemSetting.MaxMaxPostImagesPerStep, saved.MaxPostImagesPerStep);
        Assert.Equal("admin-1", saved.UpdatedById);
        Assert.Equal(TimeSpan.Zero, saved.UpdatedAt.Offset);

        var reloaded = await service.GetAsync();
        Assert.Equal(SystemSetting.MaxMaxUploadSizeMb, reloaded.MaxUploadSizeMb);
        Assert.Equal(SystemSetting.MinTaskFiles, reloaded.MaxTaskFiles);
        Assert.Equal("admin-1", reloaded.UpdatedById);
    }

    [Fact]
    public async Task GetAsync_UsesCacheAndInvalidatesAfterUpdate()
    {
        await using var db = TestDb.Create();
        db.SystemSettings.Add(new SystemSetting
        {
            Id = SystemSetting.SingletonId,
            MaxUploadSizeMb = 50,
            UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        });
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new SystemSettingsService(db, cache);

        var first = await service.GetAsync();
        Assert.Equal(50, first.MaxUploadSizeMb);

        // Меняем строку в обход сервиса — кэш ещё держит старое значение.
        var row = await db.SystemSettings.FirstAsync();
        row.MaxUploadSizeMb = 77;
        await db.SaveChangesAsync();
        Assert.Equal(50, (await service.GetAsync()).MaxUploadSizeMb);

        await service.UpdateAsync(new SystemSettingsUpdate(30, 10, 1024, 1024, 10, 6), "admin");
        Assert.Equal(30, (await service.GetAsync()).MaxUploadSizeMb);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesTerminologyModeAndCompleteSetup()
    {
        await using var db = TestDb.Create();
        var service = new SystemSettingsService(db);

        var saved = await service.UpdateAsync(
            new SystemSettingsUpdate(25, 10, 1024, 1024, 10, 6, TerminologyMode.ClassesTeachers),
            "admin-1");
        Assert.Equal(TerminologyMode.ClassesTeachers, saved.TerminologyMode);
        Assert.False(saved.SetupCompleted);

        var completed = await service.CompleteSetupAsync("admin-1");
        Assert.True(completed.SetupCompleted);
        Assert.Equal(TerminologyMode.ClassesTeachers, (await service.GetAsync()).TerminologyMode);
        Assert.True((await service.GetAsync()).SetupCompleted);
    }

    [Fact]
    public async Task UpdateAsync_PersistsRegistrationModeAndGeneratesInviteCode()
    {
        await using var db = TestDb.Create();
        var service = new SystemSettingsService(db);

        var invite = await service.UpdateAsync(
            new SystemSettingsUpdate(25, 10, 1024, 1024, 10, 6,
                RegistrationMode: RegistrationMode.InviteOnly,
                RegistrationInviteCode: "  my-invite  "),
            "admin");
        Assert.Equal(RegistrationMode.InviteOnly, invite.RegistrationMode);
        Assert.Equal("my-invite", invite.RegistrationInviteCode);

        var generated = await service.UpdateAsync(
            new SystemSettingsUpdate(25, 10, 1024, 1024, 10, 6,
                RegistrationMode: RegistrationMode.InviteOnly,
                RegistrationInviteCode: "   "),
            "admin");
        Assert.Equal(RegistrationMode.InviteOnly, generated.RegistrationMode);
        Assert.False(string.IsNullOrWhiteSpace(generated.RegistrationInviteCode));
        Assert.Equal(SystemSetting.DefaultRegistrationInviteCodeLength, generated.RegistrationInviteCode.Length);

        var closed = await service.UpdateAsync(
            new SystemSettingsUpdate(25, 10, 1024, 1024, 10, 6,
                RegistrationMode: RegistrationMode.Closed),
            "admin");
        Assert.Equal(RegistrationMode.Closed, closed.RegistrationMode);
        Assert.Equal(generated.RegistrationInviteCode, closed.RegistrationInviteCode);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesExistingSingletonRow()
    {
        await using var db = TestDb.Create();
        db.SystemSettings.Add(new SystemSetting
        {
            Id = SystemSetting.SingletonId,
            MaxUploadSizeMb = 50,
            UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        });
        await db.SaveChangesAsync();
        var service = new SystemSettingsService(db);

        var saved = await service.UpdateAsync(
            new SystemSettingsUpdate(25, 10, 1024, 1024, 10, 6),
            "admin-2");

        Assert.Equal(1, await db.SystemSettings.CountAsync());
        Assert.Equal(25, saved.MaxUploadSizeMb);
        Assert.Equal("admin-2", saved.UpdatedById);
        Assert.True(saved.UpdatedAt > new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }
}
