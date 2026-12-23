using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class AuditLogServiceTests
{
    private static ServiceProvider BuildProvider(string databaseName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<InMemoryDatabaseRoot>();
        services.AddDbContext<ApplicationDbContext>((provider, options) =>
            options.UseInMemoryDatabase(databaseName, provider.GetRequiredService<InMemoryDatabaseRoot>()));
        services.AddScoped<AuditLogService>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task RecordAsync_WritesActorActionAndDetails()
    {
        await using var provider = BuildProvider("audit-" + Guid.NewGuid());

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        var actor = new UserScope("admin-1", "Администратор", null, null, true, false, false);
        using (var scope = provider.CreateScope())
        {
            var audit = scope.ServiceProvider.GetRequiredService<AuditLogService>();
            await audit.RecordAsync(actor, "group.created", "group", "5", "Создана группа «Тест».");
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var entry = Assert.Single(await db.AuditLogs.ToListAsync());
            Assert.Equal("admin-1", entry.ActorId);
            Assert.Equal("Администратор", entry.ActorName);
            Assert.Equal("group.created", entry.Action);
            Assert.Equal("group", entry.EntityType);
            Assert.Equal("5", entry.EntityId);
            Assert.Equal("Создана группа «Тест».", entry.Details);
            Assert.Equal(TimeSpan.Zero, entry.Timestamp.Offset);
        }
    }

    [Fact]
    public async Task RecordAsync_TruncatesVeryLongDetails()
    {
        await using var provider = BuildProvider("audit-" + Guid.NewGuid());

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        using (var scope = provider.CreateScope())
        {
            var audit = scope.ServiceProvider.GetRequiredService<AuditLogService>();
            await audit.RecordAsync("u1", "Тестер", "settings.updated", "settings", "1", new string('я', 2500));
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var entry = Assert.Single(await db.AuditLogs.ToListAsync());
            Assert.Equal(2000, entry.Details.Length);
        }
    }
}
