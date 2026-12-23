using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class BulkOnboardingServiceTests
{
    private sealed class TestServices(
        ServiceProvider provider,
        IServiceScope scope,
        BulkOnboardingService service,
        ApplicationDbContext db) : IAsyncDisposable
    {
        public BulkOnboardingService Service => service;
        public ApplicationDbContext Db => db;
        public T Get<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
        }
    }

    private static async Task<TestServices> CreateServicesAsync()
    {
        var dbName = "bulk-" + Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Groups.RemoveRange(db.Groups);
        db.SystemSettings.RemoveRange(db.SystemSettings);
        await db.SaveChangesAsync();
        var service = new BulkOnboardingService(
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            db);
        return new TestServices(provider, scope, service, db);
    }

    [Fact]
    public async Task ParseTeachers_SupportsSemicolonTabAndHeader()
    {
        await using var services = await CreateServicesAsync();
        var service = services.Service;

        var rows = service.ParseTeachers("""
            ФИО; Email; Пароль
            Иванов Иван Иванович; ivanov@example.ru; Passw0rd!
            Петров Пётр	petrov@example.ru
            Сидорова Анна; sidorova@example.ru
            """);

        Assert.Equal(3, rows.Count);
        Assert.Equal("Иванов Иван Иванович", rows[0].FullName);
        Assert.Equal("ivanov@example.ru", rows[0].Email);
        Assert.Equal("Passw0rd!", rows[0].Password);
        Assert.Equal("Петров Пётр", rows[1].FullName);
        Assert.Null(rows[1].Password);
        Assert.Equal("Сидорова Анна", rows[2].FullName);
        Assert.All(rows, row => Assert.Null(row.Error));
    }

    [Fact]
    public async Task ParseTeachers_ReportsInvalidRows()
    {
        await using var services = await CreateServicesAsync();
        var service = services.Service;

        var rows = service.ParseTeachers("""
            Без почты
            Иванов; not-an-email
            """);

        Assert.Equal(2, rows.Count);
        Assert.NotNull(rows[0].Error);
        Assert.Equal("Некорректный Email.", rows[1].Error);
    }

    [Fact]
    public async Task CreateTeachers_CreatesUniqueUsersAndReturnsCredentials()
    {
        await using var services = await CreateServicesAsync();
        var service = services.Service;
        var roleManager = services.Get<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync(ApplicationRoles.Teacher))
        {
            await roleManager.CreateAsync(new IdentityRole(ApplicationRoles.Teacher));
        }

        var result = await service.CreateTeachersAsync("""
            Иванов Иван; ivanov@example.ru
            Петров Пётр; petrov@example.ru; MyPassw0rd!
            Иванов Дубль; ivanov@example.ru
            """);

        Assert.Equal(2, result.Created);
        Assert.Equal(1, result.Errors);
        Assert.Equal(2, result.Credentials.Count);
        Assert.All(result.Credentials, credential => Assert.False(string.IsNullOrWhiteSpace(credential.Password)));
        Assert.Contains(result.Credentials, credential => credential.Email == "petrov@example.ru" && credential.Password == "MyPassw0rd!");
        Assert.Equal(2, await services.Db.Users.CountAsync());
        Assert.Contains(result.Messages, message => message.Contains("уже встречался", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ParseAndCreateGroups_SkipsDuplicatesAndInvalid()
    {
        await using var services = await CreateServicesAsync();
        var service = services.Service;

        var names = service.ParseGroups("10А\n10Б; 10В\n10А");
        Assert.Equal(["10А", "10Б", "10В", "10А"], names);

        var first = await service.CreateGroupsAsync("10А\n10Б\n10А");
        Assert.Equal(["10А", "10Б"], first.Created);
        Assert.Equal(1, first.Skipped);

        var second = await service.CreateGroupsAsync("10Б\n11А");
        Assert.Equal(["11А"], second.Created);
        Assert.Equal(1, second.Skipped);
    }

    [Fact]
    public async Task CreateStudents_RequiresGroupAndAssignsStudentRole()
    {
        await using var services = await CreateServicesAsync();
        var service = services.Service;
        var roleManager = services.Get<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync(ApplicationRoles.Student))
        {
            await roleManager.CreateAsync(new IdentityRole(ApplicationRoles.Student));
        }

        var group = new Group { Name = "10А" };
        services.Db.Groups.Add(group);
        await services.Db.SaveChangesAsync();

        var missingGroup = await service.CreateStudentsAsync("Иванов Иван; ivanov@example.ru", 9999);
        Assert.Equal(1, missingGroup.Errors);
        Assert.Contains(missingGroup.Messages, message => message.Contains("Выберите группу", StringComparison.OrdinalIgnoreCase));

        var result = await service.CreateStudentsAsync("""
            Иванов Иван; ivanov@example.ru
            Петров Пётр; petrov@example.ru; MyPassw0rd!123
            Иванов Иван; ivanov@example.ru
            """, group.Id);

        Assert.Equal(2, result.Created);
        Assert.Equal(1, result.Errors);
        Assert.Equal(2, result.Credentials.Count);
        var userManager = services.Get<UserManager<ApplicationUser>>();
        foreach (var credential in result.Credentials)
        {
            var user = await userManager.FindByEmailAsync(credential.Email);
            Assert.NotNull(user);
            Assert.Equal(group.Id, user.GroupId);
            Assert.Contains(ApplicationRoles.Student, await userManager.GetRolesAsync(user));
            Assert.True(await userManager.CheckPasswordAsync(user, credential.Password));
        }
    }
}
