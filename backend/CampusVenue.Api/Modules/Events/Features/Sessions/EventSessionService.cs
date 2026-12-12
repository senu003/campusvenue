using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Reservations.Domain;
using CampusVenue.Api.Modules.Reservations.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace CampusVenue.Api.Modules.Events.Features.Sessions;

/// <summary>
/// Manages multi-session schedules and reservation attachments for events without duplicating venue availability math.
/// </summary>
public sealed class EventSessionService(
    CampusVenueDbContext dbContext,
    IConfirmedReservationLookupService reservationLookup,
    EventsAuthorizationService eventsAuth,
    EventManagementService eventManagementService)
{
    public async Task<EventOperationResult> AddSessionAsync(
        Guid eventId,
        AddEventSessionRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var initialEvent = await dbContext.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (initialEvent == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, initialEvent.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to add sessions to this event.");
        }

        EventOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                cancellationToken);

            var eventEntity = await dbContext.Events
                .Include(e => e.Coordinator)
                .Include(e => e.Reservations)
                .Include(e => e.Sessions)
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (eventEntity == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (eventEntity.Sessions.Count >= EventValidationHelper.MaxSessionsPerEvent)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.ValidationError,
                    ErrorTitle: "Session Limit Reached",
                    ErrorDetail: $"An event cannot exceed {EventValidationHelper.MaxSessionsPerEvent} sessions.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            Guid targetReservationId;
            if (request.ConfirmedReservationId.HasValue && request.ConfirmedReservationId.Value != Guid.Empty)
            {
                targetReservationId = request.ConfirmedReservationId.Value;
            }
            else if (eventEntity.Reservations.Count == 1)
            {
                targetReservationId = eventEntity.Reservations.First().ConfirmedReservationId;
            }
            else
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.ValidationError,
                    ErrorTitle: "Reservation Required",
                    ErrorDetail: "Specify which confirmedReservationId should host this session.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var descriptor = await reservationLookup.GetByIdAsync(targetReservationId, cancellationToken);
            if (descriptor == null)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.NotFound,
                    ErrorTitle: "Reservation Not Found",
                    ErrorDetail: $"Confirmed reservation '{targetReservationId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var isAttached = eventEntity.Reservations.Any(r => r.ConfirmedReservationId == targetReservationId);
            if (!isAttached)
            {
                if (!await eventsAuth.CanUseReservationAsync(user, descriptor.RequesterId))
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Forbidden,
                        ErrorTitle: "Forbidden",
                        ErrorDetail: $"You do not own confirmed reservation '{descriptor.ReservationReference}'.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (descriptor.RequesterId != eventEntity.CoordinatorId)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Forbidden,
                        ErrorTitle: "Ownership Mismatch",
                        ErrorDetail: "Additional confirmed reservations attached to an event must belong to the same coordinator.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (!string.Equals(descriptor.BookingStatus, BookingRequestStatus.Confirmed, StringComparison.Ordinal) || !descriptor.VenueIsActive)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Reservation Unavailable",
                        ErrorDetail: $"Confirmed reservation '{descriptor.ReservationReference}' is not active/confirmed.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                var claimedElsewhere = await dbContext.EventReservations
                    .AsNoTracking()
                    .Include(er => er.Event)
                    .FirstOrDefaultAsync(er => er.ConfirmedReservationId == targetReservationId && er.EventId != eventId, cancellationToken);

                if (claimedElsewhere != null)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Reservation Already Linked",
                        ErrorDetail: $"Confirmed reservation '{descriptor.ReservationReference}' is already linked to event '{claimedElsewhere.Event.Title}'.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }
            }

            var existingOnReservation = eventEntity.Sessions
                .Where(s => s.ConfirmedReservationId == targetReservationId)
                .Select(s => (s.Id, s.Title, s.StartUtc, s.EndUtc))
                .ToList();

            var (validated, validationErr, isConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
                request.Title,
                request.Description,
                request.StartUtc,
                request.EndUtc,
                descriptor,
                existingOnReservation);

            if (validated == null)
            {
                outcome = new EventOperationResult(
                    isConflict ? EventOperationStatus.Conflict : EventOperationStatus.ValidationError,
                    ErrorTitle: isConflict ? "Session Overlap" : "Validation Error",
                    ErrorDetail: validationErr);
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var admissionSessionError = ValidateSessionAdmissionConstraints(eventEntity, descriptor, validated.StartUtc, excludeSessionId: null);
            if (admissionSessionError != null)
            {
                outcome = admissionSessionError;
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;

            if (!isAttached)
            {
                var link = new EventReservation
                {
                    Id = Guid.NewGuid(),
                    EventId = eventId,
                    ConfirmedReservationId = targetReservationId,
                    AttachedAtUtc = now
                };
                dbContext.EventReservations.Add(link);
            }

            var session = new EventSession
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                ConfirmedReservationId = targetReservationId,
                Title = validated.Title,
                Description = validated.Description,
                StartUtc = validated.StartUtc,
                EndUtc = validated.EndUtc,
                SessionRange = new NpgsqlRange<DateTime>(validated.StartUtc, true, validated.EndUtc, false),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.EventSessions.Add(session);
            eventEntity.UpdatedAtUtc = now;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx &&
                                               (pgEx.SqlState == PostgresErrorCodes.UniqueViolation ||
                                                pgEx.SqlState == PostgresErrorCodes.ExclusionViolation))
            {
                await transaction.RollbackAsync(cancellationToken);
                outcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Session Scheduling Conflict",
                    ErrorDetail: pgEx.SqlState == PostgresErrorCodes.ExclusionViolation
                        ? "Session time overlaps another session within the same confirmed reservation."
                        : "The target confirmed reservation is already linked to another event.");
                return;
            }

            var reloaded = await dbContext.Events
                .IncludeManagementDetails()
                .AsNoTracking()
                .FirstAsync(e => e.Id == eventId, cancellationToken);
            var dto = await eventManagementService.MapSingleAsync(reloaded, cancellationToken);
            outcome = new EventOperationResult(EventOperationStatus.Success, dto);
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to add session.");
    }

    public async Task<EventOperationResult> UpdateSessionAsync(
        Guid eventId,
        Guid sessionId,
        UpdateEventSessionRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var initialEvent = await dbContext.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (initialEvent == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, initialEvent.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to update sessions for this event.");
        }

        EventOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                cancellationToken);

            var eventEntity = await dbContext.Events
                .Include(e => e.Coordinator)
                .Include(e => e.Reservations)
                .Include(e => e.Sessions)
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (eventEntity == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var targetSession = eventEntity.Sessions.FirstOrDefault(s => s.Id == sessionId);
            if (targetSession == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Session Not Found", ErrorDetail: $"Session with ID '{sessionId}' was not found for this event.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var targetReservationId = request.ConfirmedReservationId.HasValue && request.ConfirmedReservationId.Value != Guid.Empty
                ? request.ConfirmedReservationId.Value
                : targetSession.ConfirmedReservationId;

            var descriptor = await reservationLookup.GetByIdAsync(targetReservationId, cancellationToken);
            if (descriptor == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Reservation Not Found", ErrorDetail: $"Confirmed reservation '{targetReservationId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var isAttached = eventEntity.Reservations.Any(r => r.ConfirmedReservationId == targetReservationId);
            if (!isAttached)
            {
                if (!await eventsAuth.CanUseReservationAsync(user, descriptor.RequesterId))
                {
                    outcome = new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: $"You do not own confirmed reservation '{descriptor.ReservationReference}'.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (descriptor.RequesterId != eventEntity.CoordinatorId)
                {
                    outcome = new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Ownership Mismatch", ErrorDetail: "Additional confirmed reservations must belong to the event's coordinator.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (!string.Equals(descriptor.BookingStatus, BookingRequestStatus.Confirmed, StringComparison.Ordinal) || !descriptor.VenueIsActive)
                {
                    outcome = new EventOperationResult(EventOperationStatus.Conflict, ErrorTitle: "Reservation Unavailable", ErrorDetail: $"Confirmed reservation '{descriptor.ReservationReference}' is not active/confirmed.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                var claimedElsewhere = await dbContext.EventReservations
                    .AsNoTracking()
                    .Include(er => er.Event)
                    .FirstOrDefaultAsync(er => er.ConfirmedReservationId == targetReservationId && er.EventId != eventId, cancellationToken);

                if (claimedElsewhere != null)
                {
                    outcome = new EventOperationResult(EventOperationStatus.Conflict, ErrorTitle: "Reservation Already Linked", ErrorDetail: $"Confirmed reservation '{descriptor.ReservationReference}' is already linked to event '{claimedElsewhere.Event.Title}'.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }
            }

            var existingOnReservation = eventEntity.Sessions
                .Where(s => s.ConfirmedReservationId == targetReservationId)
                .Select(s => (s.Id, s.Title, s.StartUtc, s.EndUtc))
                .ToList();

            var (validated, validationErr, isConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
                request.Title,
                request.Description,
                request.StartUtc,
                request.EndUtc,
                descriptor,
                existingOnReservation,
                excludeSessionId: sessionId);

            if (validated == null)
            {
                outcome = new EventOperationResult(
                    isConflict ? EventOperationStatus.Conflict : EventOperationStatus.ValidationError,
                    ErrorTitle: isConflict ? "Session Overlap" : "Validation Error",
                    ErrorDetail: validationErr);
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var admissionSessionError = ValidateSessionAdmissionConstraints(eventEntity, descriptor, validated.StartUtc, excludeSessionId: sessionId);
            if (admissionSessionError != null)
            {
                outcome = admissionSessionError;
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;

            if (!isAttached)
            {
                var link = new EventReservation
                {
                    Id = Guid.NewGuid(),
                    EventId = eventId,
                    ConfirmedReservationId = targetReservationId,
                    AttachedAtUtc = now
                };
                dbContext.EventReservations.Add(link);
            }

            targetSession.ConfirmedReservationId = targetReservationId;
            targetSession.Title = validated.Title;
            targetSession.Description = validated.Description;
            targetSession.StartUtc = validated.StartUtc;
            targetSession.EndUtc = validated.EndUtc;
            targetSession.SessionRange = new NpgsqlRange<DateTime>(validated.StartUtc, true, validated.EndUtc, false);
            targetSession.UpdatedAtUtc = now;
            eventEntity.UpdatedAtUtc = now;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx &&
                                               (pgEx.SqlState == PostgresErrorCodes.UniqueViolation ||
                                                pgEx.SqlState == PostgresErrorCodes.ExclusionViolation))
            {
                await transaction.RollbackAsync(cancellationToken);
                outcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Session Scheduling Conflict",
                    ErrorDetail: pgEx.SqlState == PostgresErrorCodes.ExclusionViolation
                        ? "Session time overlaps another session within the same confirmed reservation."
                        : "The target confirmed reservation is already linked to another event.");
                return;
            }

            var reloaded = await dbContext.Events
                .IncludeManagementDetails()
                .AsNoTracking()
                .FirstAsync(e => e.Id == eventId, cancellationToken);
            var dto = await eventManagementService.MapSingleAsync(reloaded, cancellationToken);
            outcome = new EventOperationResult(EventOperationStatus.Success, dto);
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to update session.");
    }

    public async Task<EventOperationResult> DeleteSessionAsync(
        Guid eventId,
        Guid sessionId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var initialEvent = await dbContext.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (initialEvent == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, initialEvent.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to remove sessions from this event.");
        }

        EventOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                cancellationToken);

            var eventEntity = await dbContext.Events
                .Include(e => e.Sessions)
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (eventEntity == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var targetSession = eventEntity.Sessions.FirstOrDefault(s => s.Id == sessionId);
            if (targetSession == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Session Not Found", ErrorDetail: $"Session with ID '{sessionId}' was not found for this event.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (string.Equals(eventEntity.Status, EventStatus.Published, StringComparison.Ordinal) &&
                eventEntity.Sessions.Count <= 1)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Cannot Remove Last Session",
                    ErrorDetail: "A published event must retain at least one session. Unpublish the event back to Draft or add another session before deleting this one.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            dbContext.EventSessions.Remove(targetSession);
            eventEntity.UpdatedAtUtc = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            outcome = new EventOperationResult(EventOperationStatus.Success);
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to delete session.");
    }

    public async Task<EventOperationResult> DetachReservationAsync(
        Guid eventId,
        Guid confirmedReservationId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var initialEvent = await dbContext.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (initialEvent == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, initialEvent.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to modify reservations for this event.");
        }

        EventOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                cancellationToken);

            var eventEntity = await dbContext.Events
                .Include(e => e.Reservations)
                .Include(e => e.Sessions)
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (eventEntity == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var link = eventEntity.Reservations.FirstOrDefault(r => r.ConfirmedReservationId == confirmedReservationId);
            if (link == null)
            {
                outcome = new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Reservation Link Not Found", ErrorDetail: "The specified confirmed reservation is not linked to this event.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (eventEntity.Reservations.Count <= 1)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Cannot Detach Primary Reservation",
                    ErrorDetail: "An event must remain backed by at least one confirmed reservation.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (eventEntity.Sessions.Any(s => s.ConfirmedReservationId == confirmedReservationId))
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Reservation In Use",
                    ErrorDetail: "Remove or reassign all sessions scheduled under this reservation before detaching it.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            dbContext.EventReservations.Remove(link);
            eventEntity.UpdatedAtUtc = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            outcome = new EventOperationResult(EventOperationStatus.Success);
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to detach reservation.");
    }

    private static EventOperationResult? ValidateSessionAdmissionConstraints(
        Event eventEntity,
        ConfirmedReservationDescriptor descriptor,
        DateTime candidateStartUtc,
        Guid? excludeSessionId)
    {
        var effectiveFirstSessionStart = eventEntity.Sessions
            .Where(s => !excludeSessionId.HasValue || s.Id != excludeSessionId.Value)
            .Select(s => DateTime.SpecifyKind(s.StartUtc, DateTimeKind.Utc))
            .Append(candidateStartUtc)
            .Min();

        if (eventEntity.RegistrationClosesAtUtc.HasValue &&
            DateTime.SpecifyKind(eventEntity.RegistrationClosesAtUtc.Value, DateTimeKind.Utc) >= effectiveFirstSessionStart)
        {
            return new EventOperationResult(
                EventOperationStatus.ValidationError,
                ErrorTitle: "Session Conflicts With Registration Window",
                ErrorDetail: $"Session start time ({candidateStartUtc:yyyy-MM-dd HH:mm} UTC) must be strictly after the event's registration closing time ({eventEntity.RegistrationClosesAtUtc.Value:yyyy-MM-dd HH:mm} UTC).");
        }

        if (eventEntity.MaxRegistrationCapacity.HasValue &&
            descriptor.VenueCapacity > 0 &&
            descriptor.VenueCapacity < eventEntity.MaxRegistrationCapacity.Value)
        {
            return new EventOperationResult(
                EventOperationStatus.ValidationError,
                ErrorTitle: "Venue Capacity Below Event Registration Cap",
                ErrorDetail: $"Venue '{descriptor.VenueName}' capacity ({descriptor.VenueCapacity}) is less than the event's configured registration capacity ({eventEntity.MaxRegistrationCapacity.Value}).");
        }

        return null;
    }
}
