using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Features.CoordinatorManagement;

public enum CoordinatorQueryStatus
{
    Success,
    Unauthorized,
    NotFound,
    Forbidden,
    ValidationError
}

public sealed record EventSummaryResult(
    CoordinatorQueryStatus Status,
    EventRegistrationSummaryDto? Summary = null,
    string? ErrorDetail = null
);

public sealed record EventAttendeesResult(
    CoordinatorQueryStatus Status,
    EventAttendeesResponse? Response = null,
    string? ErrorDetail = null
);

/// <summary>
/// Coordinator and MFA-admin registration summary and attendee list queries.
/// Never exposed through public endpoints.
/// </summary>
public sealed class CoordinatorRegistrationsService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService,
    IEventRegistrationQueryService registrationQueryService,
    RegistrationsAuthorizationService authService)
{
    public async Task<EventSummaryResult> GetSummaryAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        if (RegistrationsAuthorizationService.GetCurrentUserId(user) == null)
        {
            return new EventSummaryResult(CoordinatorQueryStatus.Unauthorized);
        }

        var ev = await eventLookupService.GetForRegistrationAsync(eventId, cancellationToken);
        if (ev == null)
        {
            return new EventSummaryResult(
                CoordinatorQueryStatus.NotFound,
                ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await authService.CanManageEventRegistrationsAsync(user, ev.CoordinatorId))
        {
            return new EventSummaryResult(
                CoordinatorQueryStatus.Forbidden,
                ErrorDetail: "Only the event coordinator owner or an MFA-verified university administrator can view registration summaries.");
        }

        var counts = await registrationQueryService.GetCountsForEventAsync(eventId, cancellationToken);
        var summary = BuildSummaryDto(ev, counts);
        return new EventSummaryResult(CoordinatorQueryStatus.Success, summary);
    }

    public async Task<EventAttendeesResult> GetAttendeesAsync(
        Guid eventId,
        string? statusFilter,
        string? search,
        int page,
        int pageSize,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        if (RegistrationsAuthorizationService.GetCurrentUserId(user) == null)
        {
            return new EventAttendeesResult(CoordinatorQueryStatus.Unauthorized);
        }

        var ev = await eventLookupService.GetForRegistrationAsync(eventId, cancellationToken);
        if (ev == null)
        {
            return new EventAttendeesResult(
                CoordinatorQueryStatus.NotFound,
                ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await authService.CanManageEventRegistrationsAsync(user, ev.CoordinatorId))
        {
            return new EventAttendeesResult(
                CoordinatorQueryStatus.Forbidden,
                ErrorDetail: "Only the event coordinator owner or an MFA-verified university administrator can view attendee lists.");
        }

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(statusFilter))
        {
            if (!RegistrationStatus.TryNormalize(statusFilter, out var st))
            {
                return new EventAttendeesResult(
                    CoordinatorQueryStatus.ValidationError,
                    ErrorDetail: $"Invalid registration status '{statusFilter}'. Supported values: {string.Join(", ", RegistrationStatus.All)}.");
            }
            normalizedStatus = st;
        }

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var query = dbContext.EventRegistrations
            .AsNoTracking()
            .Include(r => r.ParticipantUser)
            .Include(r => r.Ticket)
            .Where(r => r.EventId == eventId);

        if (normalizedStatus != null)
        {
            query = query.Where(r => r.Status == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(r =>
                (r.ParticipantUser.Email != null && r.ParticipantUser.Email.ToLower().Contains(term)) ||
                (r.Ticket != null && r.Ticket.TicketReference.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)safePageSize);

        var rows = await query
            .OrderByDescending(r => r.RegisteredAtUtc)
            .ThenBy(r => r.Id)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .Select(r => new EventAttendeeDto(
                r.Id,
                r.ParticipantUser.Email ?? string.Empty,
                r.AdmissionModeSnapshot,
                r.Status,
                r.RegisteredAtUtc,
                r.CancelledAtUtc,
                r.Ticket != null ? r.Ticket.TicketReference : null,
                r.Ticket != null ? r.Ticket.Status : null))
            .ToListAsync(cancellationToken);

        var counts = await registrationQueryService.GetCountsForEventAsync(eventId, cancellationToken);
        var summary = BuildSummaryDto(ev, counts);

        return new EventAttendeesResult(
            CoordinatorQueryStatus.Success,
            new EventAttendeesResponse(summary, rows, safePage, safePageSize, totalCount, totalPages));
    }

    private static EventRegistrationSummaryDto BuildSummaryDto(
        EventRegistrationDescriptor ev,
        EventRegistrationCounts counts)
    {
        int? remaining = ev.MaxRegistrationCapacity.HasValue
            ? Math.Max(0, ev.MaxRegistrationCapacity.Value - counts.ActiveCount)
            : null;

        return new EventRegistrationSummaryDto(
            ev.EventId,
            ev.Title,
            ev.Status,
            ev.AdmissionMode,
            ev.RegistrationOpensAtUtc,
            ev.RegistrationClosesAtUtc,
            ev.MaxRegistrationCapacity,
            counts.ActiveCount,
            remaining,
            counts.ConfirmedCount,
            counts.AwaitingSeatSelectionCount,
            counts.CancelledCount,
            counts.TotalCount,
            counts.ValidTicketsCount,
            counts.RevokedTicketsCount);
    }
}
