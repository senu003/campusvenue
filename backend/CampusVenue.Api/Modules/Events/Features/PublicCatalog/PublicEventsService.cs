using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Services;
using CampusVenue.Api.Modules.Reservations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Events.Features.PublicCatalog;

public enum PublicEventAccessStatus
{
    Success,
    NotFound,
    Unauthorized,
    Forbidden,
    ValidationError
}

public sealed record PublicEventDetailResult(
    PublicEventAccessStatus Status,
    PublicEventDetailDto? Event = null,
    string? ErrorDetail = null
);

/// <summary>
/// Read-only query service powering public event discovery, detail viewing, and session calendar aggregation.
/// Strictly isolates Draft events and never leaks coordinator PII or internal reservation references.
/// </summary>
public sealed class PublicEventsService(
    CampusVenueDbContext dbContext,
    IConfirmedReservationLookupService reservationLookup,
    EventsAuthorizationService eventsAuth,
    IEventRegistrationQueryService registrationQueryService)
{
    public const int MaxCalendarRangeDays = 93;

    public async Task<(PagedPublicEventsResponse? Response, string? ValidationError)> ListPublicEventsAsync(
        string? search,
        string? category,
        Guid? venueId,
        Guid? buildingId,
        DateTime? fromUtc,
        DateTime? toUtc,
        bool upcomingOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        string? normalizedCategory = null;
        if (!string.IsNullOrWhiteSpace(category))
        {
            if (!EventCategory.TryNormalize(category, out var cat))
            {
                return (null, $"Invalid category '{category}'. Supported categories: {string.Join(", ", EventCategory.All)}.");
            }
            normalizedCategory = cat;
        }

        if (fromUtc.HasValue && toUtc.HasValue && toUtc.Value <= fromUtc.Value)
        {
            return (null, "Filter end time (toUtc) must be strictly after start time (fromUtc).");
        }

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 50);

        var query = dbContext.Events
            .AsNoTracking()
            .Where(e => e.Status == EventStatus.Published && e.Sessions.Any());

        if (normalizedCategory != null)
        {
            query = query.Where(e => e.Category == normalizedCategory);
        }

        if (venueId.HasValue || buildingId.HasValue)
        {
            var matchingReservationIds = await reservationLookup.FindConfirmedReservationIdsAsync(
                venueId,
                buildingId,
                null,
                cancellationToken);

            if (matchingReservationIds.Count == 0)
            {
                return (new PagedPublicEventsResponse([], safePage, safePageSize, 0, 0), null);
            }

            query = query.Where(e => e.Sessions.Any(s => matchingReservationIds.Contains(s.ConfirmedReservationId)));
        }

        if (fromUtc.HasValue)
        {
            var from = DateTime.SpecifyKind(fromUtc.Value, DateTimeKind.Utc);
            query = query.Where(e => e.Sessions.Any(s => s.EndUtc > from));
        }

        if (toUtc.HasValue)
        {
            var to = DateTime.SpecifyKind(toUtc.Value, DateTimeKind.Utc);
            query = query.Where(e => e.Sessions.Any(s => s.StartUtc < to));
        }

        if (upcomingOnly)
        {
            var now = DateTime.UtcNow;
            query = query.Where(e => e.Sessions.Max(s => s.EndUtc) >= now);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            var venueMatchingReservationIds = await reservationLookup.FindConfirmedReservationIdsAsync(
                null,
                null,
                term,
                cancellationToken);

            query = query.Where(e =>
                e.Title.ToLower().Contains(term) ||
                (e.Description != null && e.Description.ToLower().Contains(term)) ||
                (e.OrganizingUnit != null && e.OrganizingUnit.ToLower().Contains(term)) ||
                e.Sessions.Any(s =>
                    s.Title.ToLower().Contains(term) ||
                    venueMatchingReservationIds.Contains(s.ConfirmedReservationId)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)safePageSize);

        var items = await query
            .Include(e => e.Sessions)
            .OrderBy(e => e.Sessions.Min(s => s.StartUtc))
            .ThenByDescending(e => e.PublishedAtUtc)
            .ThenBy(e => e.Id)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        if (items.Count == 0)
        {
            return (new PagedPublicEventsResponse([], safePage, safePageSize, totalCount, totalPages), null);
        }

        var reservationIds = items
            .SelectMany(e => e.Sessions.Select(s => s.ConfirmedReservationId))
            .Distinct()
            .ToList();

        var lookup = await reservationLookup.GetByIdsAsync(reservationIds, cancellationToken);
        var countsLookup = await registrationQueryService.GetCountsForEventsAsync(items.Select(e => e.Id), cancellationToken);

        var dtos = items.Select(e =>
        {
            var sessions = e.Sessions
                .OrderBy(s => s.StartUtc)
                .ThenBy(s => s.EndUtc)
                .ThenBy(s => s.Id)
                .Select(s => MapPublicSession(s, lookup))
                .ToList();

            var venueNames = sessions
                .Select(s => string.IsNullOrWhiteSpace(s.VenueName) ? s.VenueCode : s.VenueName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var banner = EventMappingHelpers.MapBannerDto(e);
            countsLookup.TryGetValue(e.Id, out var counts);
            var activeCount = counts?.ActiveCount ?? 0;
            int? remaining = e.MaxRegistrationCapacity.HasValue
                ? Math.Max(0, e.MaxRegistrationCapacity.Value - activeCount)
                : null;

            return new PublicEventSummaryDto(
                e.Id,
                e.Title,
                e.Description,
                e.Category,
                e.OrganizingUnit,
                e.Status,
                e.AdmissionMode,
                e.RegistrationOpensAtUtc,
                e.RegistrationClosesAtUtc,
                e.MaxRegistrationCapacity,
                activeCount,
                remaining,
                banner != null,
                banner,
                e.PublishedAtUtc,
                sessions.Min(s => s.StartUtc),
                sessions.Max(s => s.EndUtc),
                sessions.Count,
                venueNames,
                sessions);
        }).ToList();

        return (new PagedPublicEventsResponse(dtos, safePage, safePageSize, totalCount, totalPages), null);
    }

    public async Task<(PublicCalendarResponse? Response, string? ValidationError)> GetPublicCalendarAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        string? category,
        Guid? venueId,
        Guid? buildingId,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var effectiveFrom = fromUtc.HasValue
            ? DateTime.SpecifyKind(fromUtc.Value, DateTimeKind.Utc)
            : new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var effectiveTo = toUtc.HasValue
            ? DateTime.SpecifyKind(toUtc.Value, DateTimeKind.Utc)
            : effectiveFrom.AddMonths(1);

        if (effectiveTo <= effectiveFrom)
        {
            return (null, "Calendar end date (toUtc) must be strictly after start date (fromUtc).");
        }

        if (effectiveTo - effectiveFrom > TimeSpan.FromDays(MaxCalendarRangeDays))
        {
            return (null, $"Calendar queries cannot exceed {MaxCalendarRangeDays} days per request.");
        }

        string? normalizedCategory = null;
        if (!string.IsNullOrWhiteSpace(category))
        {
            if (!EventCategory.TryNormalize(category, out var cat))
            {
                return (null, $"Invalid category '{category}'. Supported categories: {string.Join(", ", EventCategory.All)}.");
            }
            normalizedCategory = cat;
        }

        var query = dbContext.EventSessions
            .AsNoTracking()
            .Include(s => s.Event)
            .Where(s =>
                s.Event.Status == EventStatus.Published &&
                s.StartUtc < effectiveTo &&
                s.EndUtc > effectiveFrom);

        if (normalizedCategory != null)
        {
            query = query.Where(s => s.Event.Category == normalizedCategory);
        }

        if (venueId.HasValue || buildingId.HasValue)
        {
            var matchingReservationIds = await reservationLookup.FindConfirmedReservationIdsAsync(
                venueId,
                buildingId,
                null,
                cancellationToken);

            if (matchingReservationIds.Count == 0)
            {
                return (new PublicCalendarResponse(effectiveFrom, effectiveTo, []), null);
            }

            query = query.Where(s => matchingReservationIds.Contains(s.ConfirmedReservationId));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            var venueMatchingReservationIds = await reservationLookup.FindConfirmedReservationIdsAsync(
                null,
                null,
                term,
                cancellationToken);

            query = query.Where(s =>
                s.Title.ToLower().Contains(term) ||
                (s.Description != null && s.Description.ToLower().Contains(term)) ||
                s.Event.Title.ToLower().Contains(term) ||
                (s.Event.OrganizingUnit != null && s.Event.OrganizingUnit.ToLower().Contains(term)) ||
                venueMatchingReservationIds.Contains(s.ConfirmedReservationId));
        }

        var sessions = await query
            .OrderBy(s => s.StartUtc)
            .ThenBy(s => s.EndUtc)
            .ThenBy(s => s.Event.Title)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        if (sessions.Count == 0)
        {
            return (new PublicCalendarResponse(effectiveFrom, effectiveTo, []), null);
        }

        var lookup = await reservationLookup.GetByIdsAsync(
            sessions.Select(s => s.ConfirmedReservationId).Distinct(),
            cancellationToken);

        var calendarItems = sessions.Select(s =>
        {
            lookup.TryGetValue(s.ConfirmedReservationId, out var res);
            var banner = EventMappingHelpers.MapBannerDto(s.Event);

            return new PublicCalendarSessionDto(
                s.Id,
                s.EventId,
                s.Event.Title,
                s.Event.Category,
                s.Event.OrganizingUnit,
                banner != null,
                banner,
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
        }).ToList();

        return (new PublicCalendarResponse(effectiveFrom, effectiveTo, calendarItems), null);
    }

    public async Task<PublicEventFiltersResponse> GetPublicFiltersAsync(CancellationToken cancellationToken = default)
    {
        var publishedReservationIds = await dbContext.EventSessions
            .AsNoTracking()
            .Where(s => s.Event.Status == EventStatus.Published)
            .Select(s => s.ConfirmedReservationId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (publishedReservationIds.Count == 0)
        {
            return new PublicEventFiltersResponse(EventCategory.All, []);
        }

        var lookup = await reservationLookup.GetByIdsAsync(publishedReservationIds, cancellationToken);
        var venues = lookup.Values
            .GroupBy(r => r.VenueId)
            .Select(g =>
            {
                var first = g.First();
                return new PublicEventFilterVenueDto(
                    first.VenueId,
                    first.VenueName,
                    first.VenueCode,
                    first.BuildingName,
                    first.BuildingCode);
            })
            .OrderBy(v => v.VenueName)
            .ThenBy(v => v.VenueCode)
            .ToList();

        return new PublicEventFiltersResponse(EventCategory.All, venues);
    }

    public async Task<PublicEventDetailResult> GetPublicEventDetailAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var eventEntity = await dbContext.Events
            .AsNoTracking()
            .Include(e => e.Sessions)
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (eventEntity == null)
        {
            return new PublicEventDetailResult(
                PublicEventAccessStatus.NotFound,
                ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        var isPublished = string.Equals(eventEntity.Status, EventStatus.Published, StringComparison.Ordinal);
        if (!isPublished)
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return new PublicEventDetailResult(PublicEventAccessStatus.Unauthorized);
            }

            if (!await eventsAuth.CanManageEventAsync(user, eventEntity.CoordinatorId))
            {
                return new PublicEventDetailResult(
                    PublicEventAccessStatus.Forbidden,
                    ErrorDetail: "You are not authorized to view an unpublished Draft event.");
            }
        }

        var lookup = await reservationLookup.GetByIdsAsync(
            eventEntity.Sessions.Select(s => s.ConfirmedReservationId).Distinct(),
            cancellationToken);

        var sessions = eventEntity.Sessions
            .OrderBy(s => s.StartUtc)
            .ThenBy(s => s.EndUtc)
            .ThenBy(s => s.Id)
            .Select(s => MapPublicSession(s, lookup))
            .ToList();

        var banner = EventMappingHelpers.MapBannerDto(eventEntity);
        var counts = await registrationQueryService.GetCountsForEventAsync(eventEntity.Id, cancellationToken);
        int? remaining = eventEntity.MaxRegistrationCapacity.HasValue
            ? Math.Max(0, eventEntity.MaxRegistrationCapacity.Value - counts.ActiveCount)
            : null;

        var dto = new PublicEventDetailDto(
            eventEntity.Id,
            eventEntity.Title,
            eventEntity.Description,
            eventEntity.Category,
            eventEntity.OrganizingUnit,
            eventEntity.Status,
            eventEntity.AdmissionMode,
            eventEntity.RegistrationOpensAtUtc,
            eventEntity.RegistrationClosesAtUtc,
            eventEntity.MaxRegistrationCapacity,
            counts.ActiveCount,
            remaining,
            banner != null,
            banner,
            eventEntity.PublishedAtUtc,
            eventEntity.CreatedAtUtc,
            eventEntity.UpdatedAtUtc,
            sessions.Count > 0 ? sessions.Min(s => s.StartUtc) : null,
            sessions.Count > 0 ? sessions.Max(s => s.EndUtc) : null,
            sessions);

        return new PublicEventDetailResult(PublicEventAccessStatus.Success, dto);
    }

    private static PublicEventSessionDto MapPublicSession(
        EventSession s,
        IReadOnlyDictionary<Guid, ConfirmedReservationDescriptor> lookup)
    {
        lookup.TryGetValue(s.ConfirmedReservationId, out var res);
        return new PublicEventSessionDto(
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
    }
}
