using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

public sealed record BulkTeacherPreviewRow(
    int LineNumber,
    string FullName,
    string Email,
    string? Password,
    string? Error);

public sealed record BulkTeacherCredential(string FullName, string Email, string Password);

public sealed class BulkTeacherCreationResult
{
    public int Created { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public List<BulkTeacherCredential> Credentials { get; set; } = [];
    public List<string> Messages { get; set; } = [];
}

public sealed class BulkGroupCreationResult
{
    public List<string> Created { get; set; } = [];
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public List<string> Messages { get; set; } = [];
}

/// <summary>Массовое создание преподавателей/учителей и групп/классов.</summary>
public sealed class BulkOnboardingService(
    UserManager<ApplicationUser> userManager,
    ApplicationDbContext dbContext)
{
    public List<BulkTeacherPreviewRow> ParseTeachers(string? rawText)
    {
        var rows = new List<BulkTeacherPreviewRow>();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return rows;
        }

        var lineNumber = 0;
        var firstDataLine = true;
        foreach (var rawLine in rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (firstDataLine && LooksLikeHeader(line))
            {
                firstDataLine = false;
                continue;
            }

            firstDataLine = false;
            var fields = SplitRow(line);
            string fullName;
            string email;
            string? password = null;

            if (fields.Count == 0)
            {
                rows.Add(new BulkTeacherPreviewRow(lineNumber, "", "", null, "Пустая строка."));
                continue;
            }

            if (fields.Count == 1)
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    line,
                    @"^(?<name>.*?)[\s<]*(?<email>[^\s<>@]+@[^\s<>@]+\.[^\s<>@]+)>?$");
                if (!match.Success)
                {
                    rows.Add(new BulkTeacherPreviewRow(lineNumber, line, "", null, "Укажите Email через «;» или табуляцию."));
                    continue;
                }

                fullName = match.Groups["name"].Value.Trim();
                email = match.Groups["email"].Value.Trim();
            }
            else
            {
                if (fields[0].Contains('@') && !fields[1].Contains('@'))
                {
                    email = fields[0].Trim();
                    fullName = fields[1].Trim();
                }
                else
                {
                    fullName = fields[0].Trim();
                    email = fields[1].Trim();
                }

                if (fields.Count >= 3)
                {
                    password = fields[2].Trim();
                }
            }

            string? error = null;
            if (fullName.Length == 0)
            {
                error = "Не указано ФИО.";
            }
            else if (fullName.Length > 150)
            {
                error = "ФИО длиннее 150 символов.";
            }
            else if (email.Length == 0)
            {
                error = "Не указан Email.";
            }
            else if (!MailAddress.TryCreate(email, out _))
            {
                error = "Некорректный Email.";
            }
            else if (password is { Length: > 100 })
            {
                error = "Пароль слишком длинный.";
            }

            rows.Add(new BulkTeacherPreviewRow(
                lineNumber,
                fullName,
                email,
                string.IsNullOrEmpty(password) ? null : password,
                error));
        }

        return rows;
    }

    public async Task<BulkTeacherCreationResult> CreateTeachersAsync(
        string? rawText,
        CancellationToken cancellationToken = default)
    {
        var result = new BulkTeacherCreationResult();
        var rows = ParseTeachers(rawText);
        if (rows.Count == 0)
        {
            result.Errors++;
            result.Messages.Add("Добавьте хотя бы одного преподавателя: ФИО; Email; пароль.");
            return result;
        }

        if (!await RoleExistsAsync(ApplicationRoles.Teacher, cancellationToken))
        {
            result.Errors++;
            result.Messages.Add("В системе нет роли «Преподаватель». Проверьте миграции базы данных.");
            return result;
        }

        return await CreateUsersAsync(rows, ApplicationRoles.Teacher, null, result, cancellationToken);
    }

    public List<BulkTeacherPreviewRow> ParseStudents(string? rawText) => ParseTeachers(rawText);

    public async Task<BulkTeacherCreationResult> CreateStudentsAsync(
        string? rawText,
        int groupId,
        CancellationToken cancellationToken = default)
    {
        var result = new BulkTeacherCreationResult();
        var rows = ParseStudents(rawText);
        if (rows.Count == 0)
        {
            result.Errors++;
            result.Messages.Add("Добавьте хотя бы одного студента: ФИО; Email; пароль.");
            return result;
        }

        if (groupId <= 0 || !await dbContext.Groups.AsNoTracking().AnyAsync(group => group.Id == groupId, cancellationToken))
        {
            result.Errors++;
            result.Messages.Add("Выберите группу из списка.");
            return result;
        }

        if (!await RoleExistsAsync(ApplicationRoles.Student, cancellationToken))
        {
            result.Errors++;
            result.Messages.Add("В системе нет роли «Студент». Проверьте миграции базы данных.");
            return result;
        }

        return await CreateUsersAsync(rows, ApplicationRoles.Student, groupId, result, cancellationToken);
    }

    private async Task<BulkTeacherCreationResult> CreateUsersAsync(
        List<BulkTeacherPreviewRow> rows,
        string roleName,
        int? groupId,
        BulkTeacherCreationResult result,
        CancellationToken cancellationToken)
    {
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (row.Error is not null)
            {
                result.Errors++;
                result.Messages.Add($"Строка {row.LineNumber}: {row.Error}");
                continue;
            }

            if (!seenEmails.Add(row.Email))
            {
                result.Errors++;
                result.Messages.Add($"Строка {row.LineNumber}: Email {row.Email} уже встречался в списке.");
                continue;
            }

            var existingByEmail = await userManager.FindByEmailAsync(row.Email);
            var existingByName = existingByEmail is null
                ? await userManager.FindByNameAsync(row.Email)
                : null;
            if (existingByEmail is not null || existingByName is not null)
            {
                result.Skipped++;
                result.Messages.Add($"Строка {row.LineNumber}: пользователь {row.Email} уже существует — пропущен.");
                continue;
            }

            var password = string.IsNullOrWhiteSpace(row.Password)
                ? PasswordGenerator.Generate()
                : row.Password!;
            var user = new ApplicationUser
            {
                UserName = row.Email,
                Email = row.Email,
                FullName = row.FullName,
                EmailConfirmed = true,
                GroupId = groupId
            };

            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                result.Errors++;
                result.Messages.Add(
                    $"Строка {row.LineNumber} ({row.Email}): {string.Join(" ", createResult.Errors.Select(error => error.Description))}");
                continue;
            }

            var roleResult = await userManager.AddToRoleAsync(user, roleName);
            if (!roleResult.Succeeded)
            {
                // Не оставляем пользователя без роли: откатываем создание.
                await userManager.DeleteAsync(user);
                result.Errors++;
                result.Messages.Add(
                    $"Строка {row.LineNumber} ({row.Email}): роль не назначена — {string.Join(" ", roleResult.Errors.Select(error => error.Description))}");
                continue;
            }

            result.Created++;
            result.Credentials.Add(new BulkTeacherCredential(row.FullName, row.Email, password));
        }

        return result;
    }

    public List<string> ParseGroups(string? rawText)
    {
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return names;
        }

        foreach (var rawLine in rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            foreach (var part in rawLine.Split([';', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                var name = part.Trim().Trim('"').Trim();
                if (name.Length > 0)
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    public async Task<BulkGroupCreationResult> CreateGroupsAsync(
        string? rawText,
        CancellationToken cancellationToken = default)
    {
        var result = new BulkGroupCreationResult();
        var names = ParseGroups(rawText);
        if (names.Count == 0)
        {
            result.Errors++;
            result.Messages.Add("Список пуст: добавьте названия по одному в строке.");
            return result;
        }

        var existingNames = await dbContext.Groups
            .AsNoTracking()
            .Select(group => group.Name)
            .ToListAsync(cancellationToken);
        var existingSet = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toAdd = new List<Group>();

        foreach (var name in names)
        {
            if (name.Length > 100)
            {
                result.Errors++;
                result.Messages.Add($"«{name[..Math.Min(30, name.Length)]}…»: название длиннее 100 символов.");
                continue;
            }

            if (!seen.Add(name))
            {
                result.Skipped++;
                continue;
            }

            if (existingSet.Contains(name))
            {
                result.Skipped++;
                result.Messages.Add($"«{name}» уже существует — пропущено.");
                continue;
            }

            toAdd.Add(new Group { Name = name });
        }

        if (toAdd.Count > 0)
        {
            try
            {
                dbContext.Groups.AddRange(toAdd);
                await dbContext.SaveChangesAsync(cancellationToken);
                result.Created.AddRange(toAdd.Select(group => group.Name));
            }
            catch (DbUpdateException exception)
            {
                result.Errors += toAdd.Count;
                result.Messages.Add($"Не удалось сохранить группы: {exception.InnerException?.Message ?? exception.Message}");
            }
        }

        return result;
    }

    private async Task<bool> RoleExistsAsync(string role, CancellationToken cancellationToken) =>
        await dbContext.Roles.AsNoTracking().AnyAsync(item => item.Name == role, cancellationToken);

    private static bool LooksLikeHeader(string line)
    {
        var lower = line.ToLowerInvariant();
        return (lower.Contains("фио") || lower.Contains("имя"))
            && (lower.Contains("email") || lower.Contains("почта") || lower.Contains("пароль"));
    }

    private static List<string> SplitRow(string line)
    {
        var delimiter = line.Contains('\t') ? '\t' : line.Contains(';') ? ';' : line.Contains(',') ? ',' : '\0';
        if (delimiter == '\0')
        {
            return [line];
        }

        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '"')
            {
                if (inQuotes && index + 1 < line.Length && line[index + 1] == '"')
                {
                    current.Append('"');
                    index++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }

                continue;
            }

            if (character == delimiter && !inQuotes)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(character);
        }

        fields.Add(current.ToString().Trim());
        return fields;
    }

}
