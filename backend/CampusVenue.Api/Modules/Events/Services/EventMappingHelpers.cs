using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Registrations.Services;
using CampusVenue.Api.Modules.Reservations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Events.Services;

internal static class EventMappingHelpers
{
    public static IQueryable<Event> IncludeManagementDetails(this IQueryable<Event> query)
    {
        return query
            .Include(e => e.Coordinator)
            .Include(e => e.Reservations)
            .Include(e => e.Sessions)
            .AsSplitQuery();
    }

    public static ManagedEventDto MapToManagedDto(
        Event entity,
        IReadOnlyDictionary<Guid, ConfirmedReservationDescriptor> reservationLookup,
        EventRegistrationCounts? counts = null)
    {
        var effectiveCounts = counts ?? EventRegistrationCounts.Empty;
        var orderedSessions = entity.Sessions
            .OrderBy(s => s.StartUtc)
            .ThenBy(s => s.EndUtc)
            .ThenBy(s => s.Id)
            .Select(s =>
            {
                reservationLookup.TryGetValue(s.ConfirmedReservationId, out var res);
                return new EventSessionDto(
                    s.Id,
                    s.EventId,
                    s.ConfirmedReservationId,
                    res?.ReservationReference ?? string.Empty,
                    res?.VenueId ?? Guid.Empty,
                    res?.VenueName ?? string.Empty,
                    res?.VenueCode ?? string.Empty,
                    res?.BuildingName,
                    res?.BuildingCode,
                    res?.VenueCapacity ?? 0,
                    s.Title,
                    s.Description,
                    s.StartUtc,
                    s.EndUtc,
                    s.CreatedAtUtc,
                    s.UpdatedAtUtc
                );
            })
            .ToList();

        var sessionCountsByReservation = entity.Sessions
            .GroupBy(s => s.ConfirmedReservationId)
            .ToDictionary(g => g.Key, g => g.Count());

        var linkedReservations = entity.Reservations
            .Select(er =>
            {
                reservationLookup.TryGetValue(er.ConfirmedReservationId, out var res);
                sessionCountsByReservation.TryGetValue(er.ConfirmedReservationId, out var sessionCount);
                return new LinkedReservationDto(
                    er.ConfirmedReservationId,
                    res?.ReservationReference ?? string.Empty,
                    res?.VenueId ?? Guid.Empty,
                    res?.VenueName ?? string.Empty,
                    res?.VenueCode ?? string.Empty,
                    res?.VenueIsActive ?? false,
                    res?.VenueCapacity ?? 0,
                    res?.BuildingName,
                    res?.BuildingCode,
                    res?.EventStartUtc ?? DateTime.MinValue,
                    res?.EventEndUtc ?? DateTime.MinValue,
                    er.AttachedAtUtc,
                    sessionCount
                );
            })
            .OrderBy(r => r.EventStartUtc)
            .ThenBy(r => r.ReservationReference)
            .ToList();

        var banner = MapBannerDto(entity);

        var sessionCapacities = orderedSessions
            .Where(s => s.VenueCapacity > 0)
            .Select(s => s.VenueCapacity)
            .ToList();
        var reservationCapacities = linkedReservations
            .Where(r => r.VenueCapacity > 0)
            .Select(r => r.VenueCapacity)
            .ToList();
        var availableVenueCapacity = sessionCapacities.Count > 0
            ? sessionCapacities.Min()
            : reservationCapacities.Count > 0
                ? reservationCapacities.Min()
                : 0;

        int? remainingCapacity = entity.MaxRegistrationCapacity.HasValue
            ? Math.Max(0, entity.MaxRegistrationCapacity.Value - effectiveCounts.ActiveCount)
            : null;

        return new ManagedEventDto(
            entity.Id,
            entity.Title,
            entity.Description,
            entity.Category,
            entity.OrganizingUnit,
            entity.Status,
            entity.AdmissionMode,
            entity.RegistrationOpensAtUtc,
            entity.RegistrationClosesAtUtc,
            entity.MaxRegistrationCapacity,
            availableVenueCapacity,
            effectiveCounts.ActiveCount,
            effectiveCounts.ConfirmedCount,
            effectiveCounts.AwaitingSeatSelectionCount,
            effectiveCounts.CancelledCount,
            remainingCapacity,
            entity.CoordinatorId,
            entity.Coordinator?.Email ?? string.Empty,
            banner != null,
            banner,
            entity.PublishedAtUtc,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc,
            orderedSessions.Count > 0 ? orderedSessions.Min(s => s.StartUtc) : null,
            orderedSessions.Count > 0 ? orderedSessions.Max(s => s.EndUtc) : null,
            linkedReservations,
            orderedSessions
        );
    }

    public static EventBannerDto? MapBannerDto(Event entity)
    {
        if (string.IsNullOrWhiteSpace(entity.BannerStorageKey))
        {
            return null;
        }

        return new EventBannerDto(
            entity.BannerOriginalFileName ?? "event-banner",
            entity.BannerContentType ?? "image/jpeg",
            entity.BannerSizeBytes ?? 0,
            entity.BannerWidth ?? 0,
            entity.BannerHeight ?? 0,
            entity.BannerAltText,
            $"/api/events/{entity.Id}/banner",
            entity.UpdatedAtUtc
        );
    }
}
