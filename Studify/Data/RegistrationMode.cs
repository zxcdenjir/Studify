namespace Studify.Data;

/// <summary>Правила самостоятельной регистрации новых студентов.</summary>
public enum RegistrationMode
{
    /// <summary>Регистрация открыта для всех.</summary>
    Open = 0,

    /// <summary>Регистрация только по коду приглашения.</summary>
    InviteOnly = 1,

    /// <summary>Самостоятельная регистрация закрыта; пользователей создаёт администратор.</summary>
    Closed = 2
}
