using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Reservations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Events.Services;

/// <summary>
/// Authoritative event lookup service exposing event admission configuration and session schedules
/// to the Registrations module without permitting direct cross-module writes.
/// </summary>
public sealed class EventLookupService(
    CampusVenueDbContext dbContext,
    IConfirmedReservationLookupService reservationLookup)
    : IEventLookupService
{
    public async Task<EventRegistrationDescriptor?> GetForRegistrationAsync(
        Guid eventId,
        CancellationToken cancellationToken = default)
    {
        var map = await GetForRegistrationsAsync([eventId], cancellationToken);
        return map.TryGetValue(eventId, out var descriptor) ? descriptor : null;
    }

    public async Task<EventRegistrationDescriptor?> LockAndGetForRegistrationAsync(
        Guid eventId,
        CancellationToken cancellationToken = default)
    {
        // Acquire PostgreSQL row-level exclusive lock on events row to serialize concurrent registrations,
        // cancellations, and coordinator admission/capacity updates on this event.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
            cancellationToken);

        return await GetForRegistrationAsync(eventId, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, EventRegistrationDescriptor>> GetForRegistrationsAsync(
        IEnumerable<Guid> eventIds,
        CancellationToken cancellationToken = default)
    {
        var ids = eventIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, EventRegistrationDescriptor>();
        }

        var events = await dbContext.Events
            .AsNoTracking()
            .Include(e => e.Sessions)
            .Where(e => ids.Contains(e.Id))
            .ToListAsync(cancellationToken);

        if (events.Count == 0)
        {
            return new Dictionary<Guid, EventRegistrationDescriptor>();
        }

        var reservationIds = events
            .SelectMany(e => e.Sessions.Select(s => s.ConfirmedReservationId))
            .Distinct()
            .ToList();

        var reservationMap = await reservationLookup.GetByIdsAsync(reservationIds, cancellationToken);

        var result = new Dictionary<Guid, EventRegistrationDescriptor>(events.Count);
        foreach (var ev in events)
        {
            result[ev.Id] = Map(ev, reservationMap);
        }

        return result;
    }

    private static EventRegistrationDescriptor Map(
        Event ev,
        IReadOnlyDictionary<Guid, ConfirmedReservationDescriptor> reservationMap)
    {
        var sessions = ev.Sessions
            .OrderBy(s => s.StartUtc)
            .ThenBy(s => s.EndUtc)
            .ThenBy(s => s.Id)
            .Select(s =>
            {
                reservationMap.TryGetValue(s.ConfirmedReservationId, out var res);
                return new EventSessionSummaryDescriptor(
                    s.Id,
                    s.EventId,
                    s.Title,
                    s.Description,
                    s.StartUtc,
                    s.EndUtc,
                    res?.VenueId ?? Guid.Empty,
                    res?.VenueName ?? string.Empty,
                    res?.VenueCode ?? string.Empty,
                    res?.BuildingName,
                    res?.BuildingCode,
                    res?.VenueCapacity ?? 0);
            })
            .ToList();

        return new EventRegistrationDescriptor(
            ev.Id,
            ev.Title,
            ev.Description,
            ev.Category,
            ev.OrganizingUnit,
            ev.Status,
            ev.CoordinatorId,
            ev.AdmissionMode,
            ev.RegistrationOpensAtUtc,
            ev.RegistrationClosesAtUtc,
            ev.MaxRegistrationCapacity,
            sessions.Count > 0 ? sessions.Min(s => s.StartUtc) : null,
            sessions.Count > 0 ? sessions.Max(s => s.EndUtc) : null,
            sessions);
    }
}
