namespace Studify.Data;

/// <summary>Запись журнала действий: кто, что и когда изменил.</summary>
public class AuditLogEntry
{
    public int Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string? ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Details { get; set; } = string.Empty;
}
