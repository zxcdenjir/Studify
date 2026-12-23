using Microsoft.AspNetCore.Identity;

namespace Studify.Data;

public sealed class RussianIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DefaultError() => Error(nameof(DefaultError), "Произошла ошибка.");
    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure), "Данные изменились. Повторите попытку.");
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "Неверный пароль.");
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "Недействительный токен.");
    public override IdentityError RecoveryCodeRedemptionFailed() => Error(nameof(RecoveryCodeRedemptionFailed), "Недействительный код восстановления.");
    public override IdentityError LoginAlreadyAssociated() => Error(nameof(LoginAlreadyAssociated), "Для этой учётной записи уже привязан внешний вход.");
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), $"Имя пользователя «{userName}» содержит недопустимые символы.");
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), $"Адрес электронной почты «{email}» имеет неверный формат.");
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), $"Имя пользователя «{userName}» уже занято.");
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), $"Адрес электронной почты «{email}» уже зарегистрирован.");
    public override IdentityError InvalidRoleName(string? role) => Error(nameof(InvalidRoleName), $"Название роли «{role}» недопустимо.");
    public override IdentityError DuplicateRoleName(string role) => Error(nameof(DuplicateRoleName), $"Роль «{role}» уже существует.");
    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword), "У пользователя уже установлен пароль.");
    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled), "Для этой учётной записи блокировка входа не включена.");
    public override IdentityError UserAlreadyInRole(string role) => Error(nameof(UserAlreadyInRole), $"Пользователь уже состоит в роли «{role}».");
    public override IdentityError UserNotInRole(string role) => Error(nameof(UserNotInRole), $"Пользователь не состоит в роли «{role}».");
    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), $"Пароль должен содержать не менее {length} символов.");
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), $"Пароль должен содержать не менее {uniqueChars} разных символов.");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "Пароль должен содержать хотя бы один специальный символ.");
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "Пароль должен содержать хотя бы одну цифру.");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "Пароль должен содержать хотя бы одну строчную букву.");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "Пароль должен содержать хотя бы одну заглавную букву.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
