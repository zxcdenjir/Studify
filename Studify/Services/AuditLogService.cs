using Studify.Data;

namespace Studify.Services;

/// <summary>
/// Пишет записи аудита в отдельном DbContext, чтобы действие не зависело от
/// состояния контекста страницы и не ломалось после удаления сущности.
/// </summary>
public sealed class AuditLogService(IServiceScopeFactory scopeFactory, ILogger<AuditLogService> logger)
{
    public Task RecordAsync(
        UserScope actor,
        string action,
        string entityType,
        string? entityId,
        string details,
        CancellationToken cancellationToken = default) =>
        RecordAsync(actor.UserId, actor.DisplayName, action, entityType, entityId, details, cancellationToken);

    public async Task RecordAsync(
        string? actorId,
        string? actorName,
        string action,
        string entityType,
        string? entityId,
        string details,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            dbContext.AuditLogs.Add(new AuditLogEntry
            {
                Timestamp = DateTimeOffset.UtcNow,
                ActorId = actorId,
                ActorName = string.IsNullOrWhiteSpace(actorName) ? "Система" : actorName.Trim(),
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                Details = details.Length > 2000 ? details[..2000] : details
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // Журнал не должен ломать основное действие пользователя.
            logger.LogError(exception, "Не удалось записать аудит: {Action} {EntityType} {EntityId}", action, entityType, entityId);
        }
    }
}
