namespace CampusVenue.Api.Modules.Reservations.Services;

/// <summary>
/// Read-only projection of a confirmed venue reservation exposed across module boundaries.
/// Allows the Events module to bind events and sessions to confirmed reservations without direct cross-module writes.
/// </summary>
public sealed record ConfirmedReservationDescriptor(
    Guid ConfirmedReservationId,
    Guid BookingRequestId,
    string ReservationReference,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    bool VenueIsActive,
    int VenueCapacity,
    Guid? BuildingId,
    string? BuildingName,
    string? BuildingCode,
    Guid RequesterId,
    string RequesterEmail,
    string? RequesterName,
    string EventTitle,
    string? Description,
    int ExpectedAttendance,
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    int SetupMinutes,
    int CleanupMinutes,
    string BookingStatus,
    DateTime ConfirmedAtUtc
);

public interface IConfirmedReservationLookupService
{
    Task<ConfirmedReservationDescriptor?> GetByIdAsync(
        Guid confirmedReservationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, ConfirmedReservationDescriptor>> GetByIdsAsync(
        IEnumerable<Guid> confirmedReservationIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConfirmedReservationDescriptor>> ListConfirmedAsync(
        Guid? requesterIdFilter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> FindConfirmedReservationIdsAsync(
        Guid? venueId,
        Guid? buildingId,
        string? venueSearchTerm,
        CancellationToken cancellationToken = default);
}
