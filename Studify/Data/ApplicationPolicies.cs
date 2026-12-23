namespace Studify.Data;

/// <summary>Именованные политики авторизации по ролям платформы.</summary>
public static class ApplicationPolicies
{
    public const string StaffOnly = "StaffOnly";
    public const string AdminOnly = "AdminOnly";
}
