using Microsoft.EntityFrameworkCore;
using Studify.Data;

namespace Studify.Services;

/// <summary>
/// Небольшое состояние приложения, которое читается на каждый рендер:
/// режим терминов, завершённость первичной настройки и наличие администратора.
/// Загружается один раз при старте и обновляется при сохранении настроек/завершении мастера.
/// </summary>
public sealed class ApplicationState
{
    private int setupCompleted = 1;
    private int terminologyMode = (int)TerminologyMode.GroupsTeachers;
    private int hasAdministrator = 1;

    public bool IsLoaded { get; private set; }
    public bool SetupCompleted => Volatile.Read(ref setupCompleted) != 0;
    public bool HasAdministrator => Volatile.Read(ref hasAdministrator) != 0;
    public TerminologyMode TerminologyMode => (TerminologyMode)Volatile.Read(ref terminologyMode);

    public void Load(
        bool isSetupCompleted,
        TerminologyMode mode,
        bool administratorExists = true)
    {
        SetSetupCompleted(isSetupCompleted);
        SetTerminologyMode(mode);
        SetHasAdministrator(administratorExists);
        IsLoaded = true;
    }

    public void SetSetupCompleted(bool value) =>
        Volatile.Write(ref setupCompleted, value ? 1 : 0);

    public void SetTerminologyMode(TerminologyMode mode) =>
        Volatile.Write(ref terminologyMode, (int)mode);

    public void SetHasAdministrator(bool value) =>
        Volatile.Write(ref hasAdministrator, value ? 1 : 0);

    public async Task<SystemSetting> LoadAsync(ApplicationDbContext dbContext, CancellationToken cancellationToken = default)
    {
        var settings = await dbContext.SystemSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == SystemSetting.SingletonId, cancellationToken);
        var effective = settings ?? new SystemSetting();

        var adminRoleId = await dbContext.Roles
            .AsNoTracking()
            .Where(role => role.Name == ApplicationRoles.Administrator)
            .Select(role => role.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var administratorExists = adminRoleId is not null
            && await dbContext.UserRoles.AsNoTracking().AnyAsync(link => link.RoleId == adminRoleId, cancellationToken);

        Load(effective.SetupCompleted, effective.TerminologyMode, administratorExists);
        return effective;
    }
}
