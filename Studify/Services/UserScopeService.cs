using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

/// <summary>Сведения о текущем пользователе и его роли, нужные для фильтрации данных.</summary>
public sealed record UserScope(
    string? UserId,
    string? DisplayName,
    string? GroupName,
    int? GroupId,
    bool IsAdmin,
    bool IsTeacher,
    bool IsStudent)
{
    public static readonly UserScope Anonymous = new(null, null, null, null, false, false, false);

    /// <summary>Преподаватель или администратор (сотрудник).</summary>
    public bool IsStaff => IsAdmin || IsTeacher;
}

/// <summary>Определяет роль и учебную группу вошедшего пользователя.</summary>
// Статические SSR-компоненты (меню и страница) могут запрашивать сведения одновременно,
// поэтому сервис создаёт отдельный контекст БД на каждый вызов и не делит его с другими.
public sealed class UserScopeService(
    AuthenticationStateProvider authStateProvider,
    DbContextOptions<ApplicationDbContext> dbOptions)
{
    public async Task<UserScope> GetAsync()
    {
        var state = await authStateProvider.GetAuthenticationStateAsync();
        return await GetAsync(state.User);
    }

    public async Task<UserScope> GetAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            return UserScope.Anonymous;
        }

        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return UserScope.Anonymous;
        }

        await using var dbContext = new ApplicationDbContext(dbOptions);

        var user = await dbContext.Users
            .AsNoTracking()
            .Where(item => item.Id == userId)
            .Select(item => new
            {
                item.Id,
                item.FullName,
                item.GroupId,
                GroupName = item.Group != null ? item.Group.Name : null
            })
            .FirstOrDefaultAsync();

        if (user is null)
        {
            return UserScope.Anonymous;
        }

        var roles = await (
                from userRole in dbContext.UserRoles.AsNoTracking()
                join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                select role.Name)
            .Where(name => name != null)
            .ToListAsync();

        var isAdmin = roles.Contains(ApplicationRoles.Administrator);
        var isTeacher = roles.Contains(ApplicationRoles.Teacher);
        var isStudent = roles.Contains(ApplicationRoles.Student);

        return new UserScope(
            user.Id,
            user.FullName,
            user.GroupName,
            user.GroupId,
            isAdmin,
            isTeacher,
            isStudent);
    }
}
