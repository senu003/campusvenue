namespace CampusVenue.Api.Modules.Registrations.Services;

/// <summary>
/// Read-only registration and ticket count summary exposed across module boundaries.
/// </summary>
public sealed record EventRegistrationCounts(
    int ActiveCount,
    int ConfirmedCount,
    int AwaitingSeatSelectionCount,
    int CancelledCount,
    int TotalCount,
    int ValidTicketsCount,
    int RevokedTicketsCount
)
{
    public static readonly EventRegistrationCounts Empty = new(0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Explicit inter-module contract exposed by Registrations to the Events module.
/// Prevents cross-module direct DbSet queries on registration and ticket tables.
/// </summary>
public interface IEventRegistrationQueryService
{
    Task<EventRegistrationCounts> GetCountsForEventAsync(
        Guid eventId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, EventRegistrationCounts>> GetCountsForEventsAsync(
        IEnumerable<Guid> eventIds,
        CancellationToken cancellationToken = default);

    Task SyncQuotaInCurrentTransactionAsync(
        Guid eventId,
        string admissionMode,
        int? maxCapacity,
        CancellationToken cancellationToken = default);
}
