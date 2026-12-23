using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Tests;

internal static class TestDb
{
    public static ApplicationDbContext Create(string? name = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            .Options;
        var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();
        // EnsureCreated применяет HasData (37 групп и настройки) — очищаем,
        // чтобы каждый тест начинал с пустой и предсказуемой базы.
        db.Groups.RemoveRange(db.Groups);
        db.SystemSettings.RemoveRange(db.SystemSettings);
        db.SaveChanges();
        return db;
    }

    public static ApplicationUser User(string id, string fullName, int? groupId = null) => new()
    {
        Id = id,
        FullName = fullName,
        UserName = id,
        NormalizedUserName = id.ToUpperInvariant(),
        Email = $"{id}@test.local",
        NormalizedEmail = $"{id}@test.local".ToUpperInvariant(),
        GroupId = groupId
    };
}
