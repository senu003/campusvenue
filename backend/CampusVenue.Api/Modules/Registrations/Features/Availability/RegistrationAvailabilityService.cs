using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Features.Availability;

public enum AvailabilityAccessStatus
{
    Success,
    NotFound,
    Unauthorized,
    Forbidden
}

public sealed record RegistrationAvailabilityResult(
    AvailabilityAccessStatus Status,
    EventRegistrationAvailabilityDto? Availability = null,
    string? ErrorDetail = null
);

public sealed class RegistrationAvailabilityService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService,
    IEventRegistrationQueryService registrationQueryService,
    RegistrationsAuthorizationService authService)
{
    public async Task<RegistrationAvailabilityResult> GetAvailabilityAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var ev = await eventLookupService.GetForRegistrationAsync(eventId, cancellationToken);
        if (ev == null)
        {
            return new RegistrationAvailabilityResult(
                AvailabilityAccessStatus.NotFound,
                ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        var isPublished = string.Equals(ev.Status, EventStatus.Published, StringComparison.Ordinal);
        if (!isPublished)
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return new RegistrationAvailabilityResult(AvailabilityAccessStatus.Unauthorized);
            }

            if (!await authService.CanManageEventRegistrationsAsync(user, ev.CoordinatorId))
            {
                return new RegistrationAvailabilityResult(
                    AvailabilityAccessStatus.Forbidden,
                    ErrorDetail: "You are not authorized to inspect registration availability for an unpublished Draft event.");
            }
        }

        var counts = await registrationQueryService.GetCountsForEventAsync(eventId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        var windowStatus = RegistrationMappingHelpers.ComputeWindowStatus(ev, nowUtc);
        var registrationRequired = !string.Equals(ev.AdmissionMode, EventAdmissionMode.Open, StringComparison.Ordinal);
        int? remainingCapacity = ev.MaxRegistrationCapacity.HasValue
            ? Math.Max(0, ev.MaxRegistrationCapacity.Value - counts.ActiveCount)
            : null;
        var isFull = registrationRequired && remainingCapacity.HasValue && remainingCapacity.Value <= 0;

        MyEventRegistrationSummaryDto? myRegistration = null;
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (currentUserId.HasValue)
        {
            var latestReg = await dbContext.EventRegistrations
                .AsNoTracking()
                .Include(r => r.Ticket)
                .Where(r => r.EventId == eventId && r.ParticipantUserId == currentUserId.Value)
                .OrderBy(r => r.Status == RegistrationStatus.Cancelled ? 1 : 0)
                .ThenByDescending(r => r.RegisteredAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

            if (latestReg != null)
            {
                myRegistration = new MyEventRegistrationSummaryDto(
                    latestReg.Id,
                    latestReg.Status,
                    latestReg.AdmissionModeSnapshot,
                    latestReg.RegisteredAtUtc,
                    latestReg.CancelledAtUtc,
                    latestReg.Ticket?.TicketReference,
                    latestReg.Ticket?.Status);
            }
        }

        var hasActiveRegistration = myRegistration != null &&
                                    RegistrationStatus.IsActive(myRegistration.Status);

        var (canRegister, unavailableReason) = EvaluateEligibility(
            isPublished,
            ev,
            windowStatus,
            isFull,
            hasActiveRegistration);

        var dto = new EventRegistrationAvailabilityDto(
            ev.EventId,
            ev.Status,
            ev.AdmissionMode,
            registrationRequired,
            ev.RegistrationOpensAtUtc,
            ev.RegistrationClosesAtUtc,
            ev.MaxRegistrationCapacity,
            counts.ActiveCount,
            remainingCapacity,
            windowStatus,
            isFull,
            canRegister,
            unavailableReason,
            myRegistration);

        return new RegistrationAvailabilityResult(AvailabilityAccessStatus.Success, dto);
    }

    private static (bool CanRegister, string? Reason) EvaluateEligibility(
        bool isPublished,
        EventRegistrationDescriptor ev,
        string windowStatus,
        bool isFull,
        bool hasActiveRegistration)
    {
        if (!isPublished)
        {
            return (false, "This event is currently in Draft status and is not open for registration.");
        }

        if (string.Equals(ev.AdmissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
        {
            return (false, "No registration required for open admission events.");
        }

        if (hasActiveRegistration)
        {
            return (false, "You already have an active registration for this event.");
        }

        if (string.Equals(windowStatus, RegistrationWindowStatus.NotYetOpen, StringComparison.Ordinal))
        {
            return (false, ev.RegistrationOpensAtUtc.HasValue
                ? $"Registration opens on {ev.RegistrationOpensAtUtc.Value:yyyy-MM-dd HH:mm} UTC."
                : "Registration has not opened yet.");
        }

        if (string.Equals(windowStatus, RegistrationWindowStatus.Closed, StringComparison.Ordinal))
        {
            return (false, ev.RegistrationClosesAtUtc.HasValue
                ? $"Registration closed on {ev.RegistrationClosesAtUtc.Value:yyyy-MM-dd HH:mm} UTC."
                : "Registration is closed.");
        }

        if (isFull)
        {
            return (false, "This event has reached full capacity.");
        }

        return (true, null);
    }
}
