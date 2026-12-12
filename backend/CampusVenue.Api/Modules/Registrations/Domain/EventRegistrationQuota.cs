using CampusVenue.Api.Modules.Events.Domain;

namespace CampusVenue.Api.Modules.Registrations.Domain;

/// <summary>
/// Transactional capacity counter owned by the Registrations module for capacity-capped events.
/// Enforces active_count &lt;= max_capacity at the PostgreSQL database level alongside atomic conditional updates.
/// </summary>
public class EventRegistrationQuota
{
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public int MaxCapacity { get; set; }
    public int ActiveCount { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
