using Microsoft.EntityFrameworkCore;
using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class ApplicationStateTests
{
    [Fact]
    public void Defaults_AssumeCompletedSetupAndAdministrator()
    {
        var state = new ApplicationState();

        Assert.True(state.SetupCompleted);
        Assert.True(state.HasAdministrator);
        Assert.Equal(TerminologyMode.GroupsTeachers, state.TerminologyMode);
        Assert.False(state.IsLoaded);
    }

    [Fact]
    public async Task LoadAsync_DetectsAdministratorAndReadsSettings()
    {
        await using var db = TestDb.Create();
        db.SystemSettings.Add(new SystemSetting
        {
            Id = SystemSetting.SingletonId,
            SetupCompleted = false,
            TerminologyMode = TerminologyMode.ClassesTeachers,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        var adminRole = await db.Roles.SingleAsync(role => role.Name == ApplicationRoles.Administrator);
        db.Users.Add(TestDb.User("admin-1", "Главный администратор"));
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string>
        {
            UserId = "admin-1",
            RoleId = adminRole.Id
        });
        await db.SaveChangesAsync();

        var state = new ApplicationState();
        await state.LoadAsync(db);

        Assert.True(state.IsLoaded);
        Assert.False(state.SetupCompleted);
        Assert.Equal(TerminologyMode.ClassesTeachers, state.TerminologyMode);
        Assert.True(state.HasAdministrator);
    }

    [Fact]
    public async Task LoadAsync_NoAdministratorFlagFalseWithoutAdminRole()
    {
        await using var db = TestDb.Create();
        db.Users.Add(TestDb.User("student-1", "Студент"));
        var studentRole = await db.Roles.SingleAsync(role => role.Name == ApplicationRoles.Student);
        db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string>
        {
            UserId = "student-1",
            RoleId = studentRole.Id
        });
        await db.SaveChangesAsync();

        var state = new ApplicationState();
        await state.LoadAsync(db);

        Assert.False(state.HasAdministrator);
        Assert.False(state.SetupCompleted);
    }

    [Fact]
    public void SetFlags_UpdateProperties()
    {
        var state = new ApplicationState();

        state.SetHasAdministrator(false);
        state.SetSetupCompleted(false);
        state.SetTerminologyMode(TerminologyMode.ClassesTeachers);

        Assert.False(state.HasAdministrator);
        Assert.False(state.SetupCompleted);
        Assert.Equal(TerminologyMode.ClassesTeachers, state.TerminologyMode);
    }
}
