namespace CampusVenue.Api.Modules.Events.Services;

/// <summary>
/// Read-only session schedule projection exposed across module boundaries.
/// </summary>
public sealed record EventSessionSummaryDescriptor(
    Guid SessionId,
    Guid EventId,
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    string? BuildingName,
    string? BuildingCode,
    int VenueCapacity
);

/// <summary>
/// Read-only event projection exposed by the Events module to consuming modules such as Registrations.
/// </summary>
public sealed record EventRegistrationDescriptor(
    Guid EventId,
    string Title,
    string? Description,
    string Category,
    string? OrganizingUnit,
    string Status,
    Guid CoordinatorId,
    string AdmissionMode,
    DateTime? RegistrationOpensAtUtc,
    DateTime? RegistrationClosesAtUtc,
    int? MaxRegistrationCapacity,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    IReadOnlyList<EventSessionSummaryDescriptor> Sessions
);

/// <summary>
/// Explicit inter-module contract for querying Events and acquiring event-level row locks.
/// </summary>
public interface IEventLookupService
{
    Task<EventRegistrationDescriptor?> GetForRegistrationAsync(
        Guid eventId,
        CancellationToken cancellationToken = default);

    Task<EventRegistrationDescriptor?> LockAndGetForRegistrationAsync(
        Guid eventId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, EventRegistrationDescriptor>> GetForRegistrationsAsync(
        IEnumerable<Guid> eventIds,
        CancellationToken cancellationToken = default);
}
