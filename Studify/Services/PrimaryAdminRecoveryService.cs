using Microsoft.AspNetCore.Identity;
using Studify.Data;

namespace Studify.Services;

public sealed record PrimaryAdminRecoveryResult(
    string UserId,
    string Email,
    string FullName,
    string Password,
    bool Created,
    bool Promoted);

/// <summary>
/// Восстановление доступа главного администратора с сервера (без почты):
/// сбрасывает пароль, снимает блокировку и гарантирует роль администратора.
/// </summary>
public sealed class PrimaryAdminRecoveryService(
    UserManager<ApplicationUser> userManager,
    AuditLogService audit,
    ILogger<PrimaryAdminRecoveryService> logger)
{
    public async Task<PrimaryAdminRecoveryResult> RecoverAsync(
        string? email = null,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        var targetEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        var admins = await userManager.GetUsersInRoleAsync(ApplicationRoles.Administrator);

        ApplicationUser? target;
        if (targetEmail is not null)
        {
            target = await userManager.FindByEmailAsync(targetEmail)
                ?? await userManager.FindByNameAsync(targetEmail);
        }
        else
        {
            target = admins.FirstOrDefault(user => user.IsPrimaryAdmin)
                ?? admins.OrderBy(user => user.Id, StringComparer.Ordinal).FirstOrDefault();
            if (target is null)
            {
                throw new InvalidOperationException(
                    "В базе нет администратора. Укажите --email, чтобы создать нового главного администратора.");
            }
        }

        var newPassword = string.IsNullOrWhiteSpace(password) ? PasswordGenerator.Generate() : password;
        var created = false;
        var promoted = false;
        ApplicationUser resultUser;

        if (target is null)
        {
            resultUser = new ApplicationUser
            {
                UserName = targetEmail,
                Email = targetEmail,
                FullName = "Главный администратор",
                EmailConfirmed = true,
                IsPrimaryAdmin = true
            };

            var createResult = await userManager.CreateAsync(resultUser, newPassword);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Не удалось создать администратора: " + string.Join("; ", createResult.Errors.Select(error => error.Description)));
            }

            var roleResult = await userManager.AddToRoleAsync(resultUser, ApplicationRoles.Administrator);
            if (!roleResult.Succeeded)
            {
                await userManager.DeleteAsync(resultUser);
                throw new InvalidOperationException(
                    "Не удалось назначить роль администратора: " + string.Join("; ", roleResult.Errors.Select(error => error.Description)));
            }

            created = true;
            promoted = true;
        }
        else
        {
            resultUser = target;
            if (!resultUser.IsPrimaryAdmin)
            {
                resultUser.IsPrimaryAdmin = true;
                promoted = true;
            }

            resultUser.EmailConfirmed = true;
            resultUser.LockoutEnd = null;
            resultUser.AccessFailedCount = 0;

            if (!await userManager.IsInRoleAsync(resultUser, ApplicationRoles.Administrator))
            {
                var roleResult = await userManager.AddToRoleAsync(resultUser, ApplicationRoles.Administrator);
                if (!roleResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        "Не удалось назначить роль администратора: " + string.Join("; ", roleResult.Errors.Select(error => error.Description)));
                }
            }

            var resetToken = await userManager.GeneratePasswordResetTokenAsync(resultUser);
            var resetResult = await userManager.ResetPasswordAsync(resultUser, resetToken, newPassword);
            if (!resetResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Не удалось изменить пароль: " + string.Join("; ", resetResult.Errors.Select(error => error.Description)));
            }
        }

        // Главный администратор должен быть один.
        foreach (var admin in admins.Where(user => user.Id != resultUser.Id && user.IsPrimaryAdmin))
        {
            admin.IsPrimaryAdmin = false;
            var updateResult = await userManager.UpdateAsync(admin);
            if (!updateResult.Succeeded)
            {
                logger.LogWarning(
                    "Не удалось снять признак главного администратора с {UserId}: {Errors}",
                    admin.Id,
                    string.Join("; ", updateResult.Errors.Select(error => error.Description)));
            }
        }

        await audit.RecordAsync(
            "cli",
            "Восстановление через CLI",
            "user.primary_admin_recovered",
            "user",
            resultUser.Id,
            $"Восстановлен доступ главного администратора {resultUser.Email} (создан: {created}, пароль изменён).",
            cancellationToken);

        return new PrimaryAdminRecoveryResult(
            resultUser.Id,
            resultUser.Email ?? resultUser.UserName ?? string.Empty,
            resultUser.FullName,
            newPassword,
            created,
            promoted);
    }
}
