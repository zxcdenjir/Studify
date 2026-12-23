namespace Studify.Services;

/// <summary>
/// Каталог данных приложения (загрузки, ключи Data Protection, миниатюры, временные файлы).
/// По умолчанию — App_Data рядом с приложением (ContentRoot), а переменная окружения
/// STUDIFY_DATA_DIR позволяет вынести данные за пределы каталога установки (например, /var/lib/studify).
/// </summary>
public static class StudifyDataDirectory
{
    public const string EnvironmentVariable = "STUDIFY_DATA_DIR";

    public static string Resolve(IWebHostEnvironment environment)
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Path.Combine(environment.ContentRootPath, "App_Data");
        }

        var value = configured.Trim();
        return Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, value));
    }
}
