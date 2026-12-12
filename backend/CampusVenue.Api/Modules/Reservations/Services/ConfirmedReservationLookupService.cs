using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Reservations.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Reservations.Services;

/// <summary>
/// Authoritative query service exposing confirmed reservation details to consuming modules such as Events.
/// </summary>
public sealed class ConfirmedReservationLookupService(CampusVenueDbContext dbContext)
    : IConfirmedReservationLookupService
{
    public async Task<ConfirmedReservationDescriptor?> GetByIdAsync(
        Guid confirmedReservationId,
        CancellationToken cancellationToken = default)
    {
        return await BaseQuery()
            .Where(r => r.Id == confirmedReservationId)
            .Select(r => Project(r))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, ConfirmedReservationDescriptor>> GetByIdsAsync(
        IEnumerable<Guid> confirmedReservationIds,
        CancellationToken cancellationToken = default)
    {
        var idList = confirmedReservationIds.Distinct().ToList();
        if (idList.Count == 0)
        {
            return new Dictionary<Guid, ConfirmedReservationDescriptor>();
        }

        var items = await BaseQuery()
            .Where(r => idList.Contains(r.Id))
            .Select(r => Project(r))
            .ToListAsync(cancellationToken);

        return items.ToDictionary(x => x.ConfirmedReservationId);
    }

    public async Task<IReadOnlyList<ConfirmedReservationDescriptor>> ListConfirmedAsync(
        Guid? requesterIdFilter,
        CancellationToken cancellationToken = default)
    {
        var query = BaseQuery()
            .Where(r => r.BookingRequest.Status == BookingRequestStatus.Confirmed);

        if (requesterIdFilter.HasValue)
        {
            query = query.Where(r => r.BookingRequest.RequesterId == requesterIdFilter.Value);
        }

        return await query
            .OrderBy(r => r.EventStartUtc)
            .ThenBy(r => r.ReservationReference)
            .Select(r => Project(r))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> FindConfirmedReservationIdsAsync(
        Guid? venueId,
        Guid? buildingId,
        string? venueSearchTerm,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.ConfirmedReservations
            .AsNoTracking()
            .Where(r => r.BookingRequest.Status == BookingRequestStatus.Confirmed);

        if (venueId.HasValue)
        {
            query = query.Where(r => r.VenueId == venueId.Value);
        }

        if (buildingId.HasValue)
        {
            query = query.Where(r => r.Venue.BuildingId == buildingId.Value);
        }

        if (!string.IsNullOrWhiteSpace(venueSearchTerm))
        {
            var term = venueSearchTerm.Trim().ToLowerInvariant();
            query = query.Where(r =>
                r.Venue.Name.ToLower().Contains(term) ||
                r.Venue.Code.ToLower().Contains(term) ||
                (r.Venue.Building != null &&
                 (r.Venue.Building.Name.ToLower().Contains(term) ||
                  r.Venue.Building.Code.ToLower().Contains(term))));
        }

        return await query
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<ConfirmedReservation> BaseQuery() =>
        dbContext.ConfirmedReservations
            .AsNoTracking()
            .Include(r => r.BookingRequest)
                .ThenInclude(br => br.Requester)
            .Include(r => r.Venue)
                .ThenInclude(v => v.Building);

    private static ConfirmedReservationDescriptor Project(ConfirmedReservation r) =>
        new(
            r.Id,
            r.BookingRequestId,
            r.ReservationReference,
            r.VenueId,
            r.Venue.Name,
            r.Venue.Code,
            r.Venue.IsActive,
            r.Venue.Capacity,
            r.Venue.BuildingId,
            r.Venue.Building != null ? r.Venue.Building.Name : null,
            r.Venue.Building != null ? r.Venue.Building.Code : null,
            r.BookingRequest.RequesterId,
            r.BookingRequest.Requester.Email ?? string.Empty,
            r.BookingRequest.Requester.UserName,
            r.EventTitle,
            r.BookingRequest.Description,
            r.BookingRequest.ExpectedAttendance,
            r.EventStartUtc,
            r.EventEndUtc,
            r.SetupMinutes,
            r.CleanupMinutes,
            r.BookingRequest.Status,
            r.ConfirmedAtUtc
        );
}
