using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class PrimaryAdminRecoveryServiceTests
{
    private static ServiceProvider BuildServices(string databaseName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
        services.AddScoped<AuditLogService>();
        services.AddScoped<PrimaryAdminRecoveryService>();
        return services.BuildServiceProvider();
    }

    private static async Task EnsureRolesAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync(ApplicationRoles.Administrator))
        {
            await roleManager.CreateAsync(new IdentityRole(ApplicationRoles.Administrator));
        }
    }

    [Fact]
    public async Task RecoverAsync_ResetsPrimaryAdminPasswordAndUnlocks()
    {
        var databaseName = Guid.NewGuid().ToString();
        await using var services = BuildServices(databaseName);
        await EnsureRolesAsync(services);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var recovery = scope.ServiceProvider.GetRequiredService<PrimaryAdminRecoveryService>();

        var admin = new ApplicationUser
        {
            UserName = "admin@test.local",
            Email = "admin@test.local",
            FullName = "Главный администратор",
            EmailConfirmed = true,
            IsPrimaryAdmin = true
        };
        Assert.True((await userManager.CreateAsync(admin, "OldPass!12345")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(admin, ApplicationRoles.Administrator)).Succeeded);
        admin.LockoutEnd = DateTimeOffset.UtcNow.AddDays(1);
        Assert.True((await userManager.UpdateAsync(admin)).Succeeded);

        var result = await recovery.RecoverAsync(password: "NewPass!12345");

        Assert.Equal("admin@test.local", result.Email);
        Assert.False(result.Created);
        Assert.False(result.Promoted);
        var reloaded = await userManager.FindByEmailAsync("admin@test.local");
        Assert.NotNull(reloaded);
        Assert.Null(reloaded!.LockoutEnd);
        Assert.True(await userManager.IsInRoleAsync(reloaded, ApplicationRoles.Administrator));
        Assert.True(await userManager.CheckPasswordAsync(reloaded, "NewPass!12345"));
        Assert.False(await userManager.CheckPasswordAsync(reloaded, "OldPass!12345"));
    }

    [Fact]
    public async Task RecoverAsync_WithNewEmailCreatesNewPrimaryAndDemotesOld()
    {
        var databaseName = Guid.NewGuid().ToString();
        await using var services = BuildServices(databaseName);
        await EnsureRolesAsync(services);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var recovery = scope.ServiceProvider.GetRequiredService<PrimaryAdminRecoveryService>();

        var oldAdmin = new ApplicationUser
        {
            UserName = "old@test.local",
            Email = "old@test.local",
            FullName = "Старый администратор",
            EmailConfirmed = true,
            IsPrimaryAdmin = true
        };
        Assert.True((await userManager.CreateAsync(oldAdmin, "OldPass!12345")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(oldAdmin, ApplicationRoles.Administrator)).Succeeded);

        var result = await recovery.RecoverAsync("new@test.local", "NewPass!12345");

        Assert.True(result.Created);
        Assert.True(result.Promoted);
        Assert.Equal("new@test.local", result.Email);
        var created = await userManager.FindByEmailAsync("new@test.local");
        Assert.NotNull(created);
        Assert.True(created!.IsPrimaryAdmin);
        Assert.True(await userManager.IsInRoleAsync(created, ApplicationRoles.Administrator));
        Assert.True(await userManager.CheckPasswordAsync(created, "NewPass!12345"));

        var oldReloaded = await userManager.FindByEmailAsync("old@test.local");
        Assert.NotNull(oldReloaded);
        Assert.False(oldReloaded!.IsPrimaryAdmin);
        Assert.True(await userManager.IsInRoleAsync(oldReloaded, ApplicationRoles.Administrator));

        await using var verifyDb = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(databaseName).Options);
        Assert.True(await verifyDb.AuditLogs.AnyAsync(entry => entry.Action == "user.primary_admin_recovered"));
    }
}
