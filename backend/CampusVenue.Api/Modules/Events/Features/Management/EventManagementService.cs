using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Services;
using CampusVenue.Api.Modules.Reservations.Domain;
using CampusVenue.Api.Modules.Reservations.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace CampusVenue.Api.Modules.Events.Features.Management;

public enum EventOperationStatus
{
    Success,
    NotFound,
    Forbidden,
    ValidationError,
    Conflict
}

public sealed record EventOperationResult(
    EventOperationStatus Status,
    ManagedEventDto? Event = null,
    string? ErrorTitle = null,
    string? ErrorDetail = null
);

/// <summary>
/// Orchestrates coordinator event creation from confirmed reservations, updates, Draft/Published lifecycle, and Draft deletion.
/// </summary>
public sealed class EventManagementService(
    CampusVenueDbContext dbContext,
    IConfirmedReservationLookupService reservationLookup,
    EventsAuthorizationService eventsAuth,
    IMediaDeletionService mediaDeletionService,
    IEventRegistrationQueryService registrationQueryService)
{
    public async Task<IReadOnlyList<EligibleReservationDto>> ListEligibleReservationsAsync(
        ClaimsPrincipal user,
        bool includeAll,
        CancellationToken cancellationToken = default)
    {
        var isAdminWithMfa = await eventsAuth.IsUniversityAdminWithMfaAsync(user);
        var currentUserId = EventsAuthorizationService.GetCurrentUserId(user);
        Guid? filterId = includeAll && isAdminWithMfa ? null : currentUserId;

        var reservations = await reservationLookup.ListConfirmedAsync(filterId, cancellationToken);
        if (reservations.Count == 0)
        {
            return [];
        }

        var reservationIds = reservations.Select(r => r.ConfirmedReservationId).ToList();
        var linkedEvents = await dbContext.EventReservations
            .AsNoTracking()
            .Where(er => reservationIds.Contains(er.ConfirmedReservationId))
            .Select(er => new
            {
                er.ConfirmedReservationId,
                er.EventId,
                er.Event.Title,
                er.Event.Status
            })
            .ToDictionaryAsync(x => x.ConfirmedReservationId, cancellationToken);

        return reservations.Select(r =>
        {
            linkedEvents.TryGetValue(r.ConfirmedReservationId, out var linked);
            return new EligibleReservationDto(
                r.ConfirmedReservationId,
                r.ReservationReference,
                r.VenueId,
                r.VenueName,
                r.VenueCode,
                r.VenueIsActive,
                r.VenueCapacity,
                r.BuildingName,
                r.BuildingCode,
                r.RequesterId,
                r.RequesterEmail,
                r.EventTitle,
                r.ExpectedAttendance,
                r.EventStartUtc,
                r.EventEndUtc,
                r.ConfirmedAtUtc,
                linked?.EventId,
                linked?.Title,
                linked?.Status
            );
        }).ToList();
    }

    public async Task<IReadOnlyList<ManagedEventDto>> ListManagedEventsAsync(
        ClaimsPrincipal user,
        bool includeAll,
        string? statusFilter,
        CancellationToken cancellationToken = default)
    {
        var isAdminWithMfa = await eventsAuth.IsUniversityAdminWithMfaAsync(user);
        var currentUserId = EventsAuthorizationService.GetCurrentUserId(user);

        var query = dbContext.Events
            .IncludeManagementDetails()
            .AsNoTracking();

        if (!(includeAll && isAdminWithMfa))
        {
            if (!currentUserId.HasValue)
            {
                return [];
            }

            query = query.Where(e => e.CoordinatorId == currentUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(statusFilter) && EventStatus.TryNormalize(statusFilter, out var normalizedStatus))
        {
            query = query.Where(e => e.Status == normalizedStatus);
        }

        var events = await query
            .OrderByDescending(e => e.UpdatedAtUtc)
            .ThenBy(e => e.Title)
            .ToListAsync(cancellationToken);

        if (events.Count == 0)
        {
            return [];
        }

        var allReservationIds = events
            .SelectMany(e => e.Reservations.Select(r => r.ConfirmedReservationId)
                .Concat(e.Sessions.Select(s => s.ConfirmedReservationId)))
            .Distinct()
            .ToList();

        var lookup = await reservationLookup.GetByIdsAsync(allReservationIds, cancellationToken);
        var countsLookup = await registrationQueryService.GetCountsForEventsAsync(events.Select(e => e.Id), cancellationToken);
        return events.Select(e =>
        {
            countsLookup.TryGetValue(e.Id, out var counts);
            return EventMappingHelpers.MapToManagedDto(e, lookup, counts);
        }).ToList();
    }

    public async Task<EventOperationResult> GetManagedEventAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var eventEntity = await dbContext.Events
            .IncludeManagementDetails()
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (eventEntity == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, eventEntity.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to view management details for this event.");
        }

        var dto = await MapSingleAsync(eventEntity, cancellationToken);
        return new EventOperationResult(EventOperationStatus.Success, dto);
    }

    public async Task<EventOperationResult> CreateEventAsync(
        CreateEventRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        if (!await eventsAuth.CanCreateEventsAsync(user))
        {
            return new EventOperationResult(
                EventOperationStatus.Forbidden,
                ErrorTitle: "Forbidden",
                ErrorDetail: "Only users with the EventCoordinator role or UniversityAdmin with completed MFA can create events.");
        }

        var currentUserId = EventsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "Authenticated user identifier is missing.");
        }

        if (request.ConfirmedReservationId == Guid.Empty)
        {
            return new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: "A valid confirmedReservationId is required.");
        }

        var (fields, fieldError) = EventValidationHelper.ValidateEventFields(
            request.Title,
            request.Description,
            request.Category,
            request.OrganizingUnit);

        if (fields == null)
        {
            return new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: fieldError);
        }

        if (request.Sessions is { Count: > EventValidationHelper.MaxSessionsPerEvent })
        {
            return new EventOperationResult(
                EventOperationStatus.ValidationError,
                ErrorTitle: "Validation Error",
                ErrorDetail: $"An event cannot exceed {EventValidationHelper.MaxSessionsPerEvent} sessions.");
        }

        var sessionInputs = request.Sessions != null && request.Sessions.Count > 0
            ? request.Sessions
            :
            [
                // Default to 1 session matching the confirmed reservation when sessions are omitted
                new CreateEventSessionInput(fields.Title, null, DateTime.MinValue, DateTime.MinValue, request.ConfirmedReservationId)
            ];

        var requestedReservationIds = new HashSet<Guid> { request.ConfirmedReservationId };
        foreach (var s in sessionInputs)
        {
            var resId = s.ConfirmedReservationId ?? request.ConfirmedReservationId;
            if (resId == Guid.Empty)
            {
                return new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: "Session confirmedReservationId cannot be empty.");
            }
            requestedReservationIds.Add(resId);
        }

        var reservations = await reservationLookup.GetByIdsAsync(requestedReservationIds, cancellationToken);
        if (!reservations.TryGetValue(request.ConfirmedReservationId, out var primaryReservation))
        {
            return new EventOperationResult(
                EventOperationStatus.NotFound,
                ErrorTitle: "Reservation Not Found",
                ErrorDetail: $"Confirmed reservation '{request.ConfirmedReservationId}' was not found.");
        }

        foreach (var resId in requestedReservationIds)
        {
            if (!reservations.TryGetValue(resId, out var res))
            {
                return new EventOperationResult(
                    EventOperationStatus.NotFound,
                    ErrorTitle: "Reservation Not Found",
                    ErrorDetail: $"Confirmed reservation '{resId}' was not found.");
            }

            if (!await eventsAuth.CanUseReservationAsync(user, res.RequesterId))
            {
                return new EventOperationResult(
                    EventOperationStatus.Forbidden,
                    ErrorTitle: "Forbidden",
                    ErrorDetail: $"You do not own confirmed reservation '{res.ReservationReference}' and cannot create an event from it.");
            }

            if (res.RequesterId != primaryReservation.RequesterId)
            {
                return new EventOperationResult(
                    EventOperationStatus.Forbidden,
                    ErrorTitle: "Ownership Mismatch",
                    ErrorDetail: $"All confirmed reservations attached to an event must belong to the same coordinator ('{primaryReservation.RequesterEmail}').");
            }

            if (!string.Equals(res.BookingStatus, BookingRequestStatus.Confirmed, StringComparison.Ordinal))
            {
                return new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Reservation Not Confirmed",
                    ErrorDetail: $"Booking request for reservation '{res.ReservationReference}' is not in Confirmed status.");
            }

            if (!res.VenueIsActive)
            {
                return new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Venue Inactive",
                    ErrorDetail: $"Venue '{res.VenueName}' ({res.VenueCode}) is currently inactive.");
            }
        }

        // Expand single auto-default session dates from primary reservation when Sessions was omitted
        var isDefaultSingleSession = request.Sessions == null || request.Sessions.Count == 0;
        var validatedSessions = new List<(Guid ConfirmedReservationId, ValidatedSessionFields Fields)>(sessionInputs.Count);
        var stagedByReservation = new Dictionary<Guid, List<(Guid SessionId, string Title, DateTime StartUtc, DateTime EndUtc)>>();

        foreach (var input in sessionInputs)
        {
            var resId = input.ConfirmedReservationId ?? request.ConfirmedReservationId;
            var res = reservations[resId];

            var startUtc = isDefaultSingleSession ? res.EventStartUtc : input.StartUtc;
            var endUtc = isDefaultSingleSession ? res.EventEndUtc : input.EndUtc;

            if (!stagedByReservation.TryGetValue(resId, out var existingList))
            {
                existingList = [];
                stagedByReservation[resId] = existingList;
            }

            var (validated, sessionErr, isConflict) = EventValidationHelper.ValidateSessionAgainstReservation(
                input.Title,
                input.Description,
                startUtc,
                endUtc,
                res,
                existingList);

            if (validated == null)
            {
                return new EventOperationResult(
                    isConflict ? EventOperationStatus.Conflict : EventOperationStatus.ValidationError,
                    ErrorTitle: isConflict ? "Session Overlap" : "Validation Error",
                    ErrorDetail: sessionErr);
            }

            existingList.Add((Guid.NewGuid(), validated.Title, validated.StartUtc, validated.EndUtc));
            validatedSessions.Add((resId, validated));
        }

        var firstSessionStartUtc = validatedSessions.Min(x => x.Fields.StartUtc);
        var availableVenueCapacity = validatedSessions.Select(x => reservations[x.ConfirmedReservationId].VenueCapacity).Min();

        var (admissionConfig, admissionError) = EventValidationHelper.ValidateAdmissionConfiguration(
            request.AdmissionMode,
            request.RegistrationOpensAtUtc,
            request.RegistrationClosesAtUtc,
            request.MaxRegistrationCapacity,
            firstSessionStartUtc,
            availableVenueCapacity,
            defaultNullModeToOpen: true);

        if (admissionConfig == null)
        {
            return new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: admissionError);
        }

        var now = DateTime.UtcNow;
        var eventEntity = new Event
        {
            Id = Guid.NewGuid(),
            CoordinatorId = primaryReservation.RequesterId,
            CreatedByUserId = currentUserId.Value,
            Title = fields.Title,
            Description = fields.Description,
            Category = fields.Category,
            OrganizingUnit = fields.OrganizingUnit,
            Status = EventStatus.Draft,
            AdmissionMode = admissionConfig.AdmissionMode,
            RegistrationOpensAtUtc = admissionConfig.RegistrationOpensAtUtc,
            RegistrationClosesAtUtc = admissionConfig.RegistrationClosesAtUtc,
            MaxRegistrationCapacity = admissionConfig.MaxRegistrationCapacity,
            PublishedAtUtc = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var conflictMessage = string.Empty;
        var hadConflict = false;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            hadConflict = false;
            conflictMessage = string.Empty;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            var alreadyClaimed = await dbContext.EventReservations
                .AsNoTracking()
                .Include(er => er.Event)
                .Where(er => requestedReservationIds.Contains(er.ConfirmedReservationId))
                .ToListAsync(cancellationToken);

            if (alreadyClaimed.Count > 0)
            {
                var first = alreadyClaimed[0];
                var resRef = reservations[first.ConfirmedReservationId].ReservationReference;
                hadConflict = true;
                conflictMessage = $"Confirmed reservation '{resRef}' is already linked to event '{first.Event.Title}'.";
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            dbContext.Events.Add(eventEntity);

            await registrationQueryService.SyncQuotaInCurrentTransactionAsync(
                eventEntity.Id,
                admissionConfig.AdmissionMode,
                admissionConfig.MaxRegistrationCapacity,
                cancellationToken);

            foreach (var resId in requestedReservationIds)
            {
                dbContext.EventReservations.Add(new EventReservation
                {
                    Id = Guid.NewGuid(),
                    EventId = eventEntity.Id,
                    ConfirmedReservationId = resId,
                    AttachedAtUtc = now
                });
            }

            foreach (var (resId, sessionFields) in validatedSessions)
            {
                dbContext.EventSessions.Add(new EventSession
                {
                    Id = Guid.NewGuid(),
                    EventId = eventEntity.Id,
                    ConfirmedReservationId = resId,
                    Title = sessionFields.Title,
                    Description = sessionFields.Description,
                    StartUtc = sessionFields.StartUtc,
                    EndUtc = sessionFields.EndUtc,
                    SessionRange = new NpgsqlRange<DateTime>(sessionFields.StartUtc, true, sessionFields.EndUtc, false),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            }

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
                hadConflict = true;
                conflictMessage = pgEx.SqlState == PostgresErrorCodes.ExclusionViolation
                    ? "One or more sessions overlap within the same confirmed reservation."
                    : "One or more confirmed reservations have already been linked to an event.";
            }
        });

        if (hadConflict)
        {
            return new EventOperationResult(EventOperationStatus.Conflict, ErrorTitle: "Reservation Conflict", ErrorDetail: conflictMessage);
        }

        var loaded = await dbContext.Events
            .IncludeManagementDetails()
            .AsNoTracking()
            .FirstAsync(e => e.Id == eventEntity.Id, cancellationToken);

        return new EventOperationResult(
            EventOperationStatus.Success,
            EventMappingHelpers.MapToManagedDto(loaded, reservations, EventRegistrationCounts.Empty));
    }

    public async Task<EventOperationResult> UpdateEventAsync(
        Guid eventId,
        UpdateEventRequest request,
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
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to update this event.");
        }

        var (fields, fieldError) = EventValidationHelper.ValidateEventFields(
            request.Title,
            request.Description,
            request.Category,
            request.OrganizingUnit);

        if (fields == null)
        {
            return new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: fieldError);
        }

        var wantsAdmissionUpdate =
            !string.IsNullOrWhiteSpace(request.AdmissionMode) ||
            request.RegistrationOpensAtUtc.HasValue ||
            request.RegistrationClosesAtUtc.HasValue ||
            request.MaxRegistrationCapacity.HasValue;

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

            if (!await eventsAuth.CanManageEventAsync(user, eventEntity.CoordinatorId))
            {
                outcome = new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to update this event.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (wantsAdmissionUpdate)
            {
                var reservationIds = eventEntity.Sessions.Count > 0
                    ? eventEntity.Sessions.Select(s => s.ConfirmedReservationId).Distinct().ToList()
                    : eventEntity.Reservations.Select(r => r.ConfirmedReservationId).Distinct().ToList();
                var lookup = await reservationLookup.GetByIdsAsync(reservationIds, cancellationToken);
                var capacities = lookup.Values.Where(v => v.VenueCapacity > 0).Select(v => v.VenueCapacity).ToList();
                var availableVenueCapacity = capacities.Count > 0 ? capacities.Min() : 0;
                DateTime? firstSessionStartUtc = eventEntity.Sessions.Count > 0
                    ? eventEntity.Sessions.Min(s => s.StartUtc)
                    : null;

                var (admissionConfig, admissionError) = EventValidationHelper.ValidateAdmissionConfiguration(
                    request.AdmissionMode,
                    request.RegistrationOpensAtUtc,
                    request.RegistrationClosesAtUtc,
                    request.MaxRegistrationCapacity,
                    firstSessionStartUtc,
                    availableVenueCapacity,
                    defaultNullModeToOpen: false);

                if (admissionConfig == null)
                {
                    outcome = new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Validation Error", ErrorDetail: admissionError);
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                var counts = await registrationQueryService.GetCountsForEventAsync(eventId, cancellationToken);
                if (!string.Equals(admissionConfig.AdmissionMode, eventEntity.AdmissionMode, StringComparison.Ordinal) &&
                    counts.ActiveCount > 0)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Admission Mode Locked",
                        ErrorDetail: $"Cannot change admission mode from '{eventEntity.AdmissionMode}' to '{admissionConfig.AdmissionMode}' while {counts.ActiveCount} active registration(s) exist.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (admissionConfig.MaxRegistrationCapacity.HasValue &&
                    admissionConfig.MaxRegistrationCapacity.Value < counts.ActiveCount)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Capacity Below Active Registrations",
                        ErrorDetail: $"Cannot reduce maximum registration capacity to {admissionConfig.MaxRegistrationCapacity.Value} because {counts.ActiveCount} active registration(s) already exist.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                eventEntity.AdmissionMode = admissionConfig.AdmissionMode;
                eventEntity.RegistrationOpensAtUtc = admissionConfig.RegistrationOpensAtUtc;
                eventEntity.RegistrationClosesAtUtc = admissionConfig.RegistrationClosesAtUtc;
                eventEntity.MaxRegistrationCapacity = admissionConfig.MaxRegistrationCapacity;

                await registrationQueryService.SyncQuotaInCurrentTransactionAsync(
                    eventEntity.Id,
                    admissionConfig.AdmissionMode,
                    admissionConfig.MaxRegistrationCapacity,
                    cancellationToken);
            }

            eventEntity.Title = fields.Title;
            eventEntity.Description = fields.Description;
            eventEntity.Category = fields.Category;
            eventEntity.OrganizingUnit = fields.OrganizingUnit;
            eventEntity.UpdatedAtUtc = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var dto = await MapSingleAsync(eventEntity, cancellationToken);
            outcome = new EventOperationResult(EventOperationStatus.Success, dto);
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to update event.");
    }

    public async Task<EventOperationResult> PublishEventAsync(
        Guid eventId,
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
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to publish this event.");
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

            if (eventEntity.Sessions.Count == 0)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.ValidationError,
                    ErrorTitle: "Cannot Publish Event",
                    ErrorDetail: "An event must have at least one scheduled session before it can be published.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var reservationIds = eventEntity.Reservations.Select(r => r.ConfirmedReservationId)
                .Concat(eventEntity.Sessions.Select(s => s.ConfirmedReservationId))
                .Distinct()
                .ToList();

            var lookup = await reservationLookup.GetByIdsAsync(reservationIds, cancellationToken);
            foreach (var session in eventEntity.Sessions)
            {
                if (!lookup.TryGetValue(session.ConfirmedReservationId, out var res))
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Missing Reservation",
                        ErrorDetail: "A confirmed reservation backing one of this event's sessions could not be found.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (!string.Equals(res.BookingStatus, BookingRequestStatus.Confirmed, StringComparison.Ordinal) || !res.VenueIsActive)
                {
                    outcome = new EventOperationResult(
                        EventOperationStatus.Conflict,
                        ErrorTitle: "Venue or Reservation Unavailable",
                        ErrorDetail: $"Venue '{res.VenueName}' ({res.VenueCode}) or reservation '{res.ReservationReference}' is no longer active/confirmed.");
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }
            }

            var sessionCapacities = eventEntity.Sessions
                .Select(s => lookup.TryGetValue(s.ConfirmedReservationId, out var r) ? r.VenueCapacity : 0)
                .Where(c => c > 0)
                .ToList();
            var availableVenueCapacity = sessionCapacities.Count > 0 ? sessionCapacities.Min() : 0;
            var firstSessionStartUtc = eventEntity.Sessions.Min(s => s.StartUtc);

            var (admissionConfig, admissionError) = EventValidationHelper.ValidateAdmissionConfiguration(
                eventEntity.AdmissionMode,
                eventEntity.RegistrationOpensAtUtc,
                eventEntity.RegistrationClosesAtUtc,
                eventEntity.MaxRegistrationCapacity,
                firstSessionStartUtc,
                availableVenueCapacity,
                defaultNullModeToOpen: false);

            if (admissionConfig == null)
            {
                outcome = new EventOperationResult(
                    EventOperationStatus.ValidationError,
                    ErrorTitle: "Invalid Admission Configuration",
                    ErrorDetail: admissionError);
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            await registrationQueryService.SyncQuotaInCurrentTransactionAsync(
                eventEntity.Id,
                admissionConfig.AdmissionMode,
                admissionConfig.MaxRegistrationCapacity,
                cancellationToken);

            if (!string.Equals(eventEntity.Status, EventStatus.Published, StringComparison.Ordinal))
            {
                var now = DateTime.UtcNow;
                eventEntity.Status = EventStatus.Published;
                eventEntity.PublishedAtUtc = now;
                eventEntity.UpdatedAtUtc = now;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var counts = await registrationQueryService.GetCountsForEventAsync(eventEntity.Id, cancellationToken);
            outcome = new EventOperationResult(EventOperationStatus.Success, EventMappingHelpers.MapToManagedDto(eventEntity, lookup, counts));
        });

        return outcome ?? new EventOperationResult(EventOperationStatus.ValidationError, ErrorTitle: "Error", ErrorDetail: "Unable to publish event.");
    }

    public async Task<EventOperationResult> UnpublishEventAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var eventEntity = await dbContext.Events
            .IncludeManagementDetails()
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (eventEntity == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, eventEntity.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to unpublish this event.");
        }

        if (!string.Equals(eventEntity.Status, EventStatus.Draft, StringComparison.Ordinal))
        {
            eventEntity.Status = EventStatus.Draft;
            eventEntity.PublishedAtUtc = null;
            eventEntity.UpdatedAtUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var dto = await MapSingleAsync(eventEntity, cancellationToken);
        return new EventOperationResult(EventOperationStatus.Success, dto);
    }

    public async Task<EventOperationResult> DeleteDraftEventAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var eventEntity = await dbContext.Events
            .Include(e => e.Reservations)
            .Include(e => e.Sessions)
            .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

        if (eventEntity == null)
        {
            return new EventOperationResult(EventOperationStatus.NotFound, ErrorTitle: "Event Not Found", ErrorDetail: $"Event with ID '{eventId}' was not found.");
        }

        if (!await eventsAuth.CanManageEventAsync(user, eventEntity.CoordinatorId))
        {
            return new EventOperationResult(EventOperationStatus.Forbidden, ErrorTitle: "Forbidden", ErrorDetail: "You are not authorized to delete this event.");
        }

        if (string.Equals(eventEntity.Status, EventStatus.Published, StringComparison.Ordinal))
        {
            return new EventOperationResult(
                EventOperationStatus.Conflict,
                ErrorTitle: "Cannot Delete Published Event",
                ErrorDetail: "Published events cannot be deleted directly. Unpublish the event back to Draft first.");
        }

        string? bannerStorageKey = null;
        Guid? pendingDeletionId = null;
        EventOperationResult? conflictOutcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            bannerStorageKey = null;
            pendingDeletionId = null;
            conflictOutcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                cancellationToken);

            var target = await dbContext.Events
                .Include(e => e.Sessions)
                .Include(e => e.Reservations)
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (target == null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (string.Equals(target.Status, EventStatus.Published, StringComparison.Ordinal))
            {
                conflictOutcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Cannot Delete Published Event",
                    ErrorDetail: "Published events cannot be deleted directly. Unpublish the event back to Draft first.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var regCounts = await registrationQueryService.GetCountsForEventAsync(eventId, cancellationToken);
            if (regCounts.TotalCount > 0)
            {
                conflictOutcome = new EventOperationResult(
                    EventOperationStatus.Conflict,
                    ErrorTitle: "Cannot Delete Event With Registrations",
                    ErrorDetail: "Cannot delete an event that already has participant registration records.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (!string.IsNullOrWhiteSpace(target.BannerStorageKey))
            {
                bannerStorageKey = target.BannerStorageKey;
                pendingDeletionId = await mediaDeletionService.QueueOutboxInCurrentTransactionAsync(
                    bannerStorageKey,
                    "EventDeleted",
                    cancellationToken);
            }

            dbContext.EventSessions.RemoveRange(target.Sessions);
            dbContext.EventReservations.RemoveRange(target.Reservations);
            dbContext.Events.Remove(target);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        if (conflictOutcome != null)
        {
            return conflictOutcome;
        }

        if (pendingDeletionId.HasValue && !string.IsNullOrEmpty(bannerStorageKey))
        {
            await mediaDeletionService.TryExecuteImmediateDeletionAsync(pendingDeletionId.Value, bannerStorageKey, cancellationToken);
        }

        return new EventOperationResult(EventOperationStatus.Success);
    }

    internal async Task<ManagedEventDto> MapSingleAsync(Event entity, CancellationToken cancellationToken)
    {
        var ids = entity.Reservations.Select(r => r.ConfirmedReservationId)
            .Concat(entity.Sessions.Select(s => s.ConfirmedReservationId))
            .Distinct()
            .ToList();

        var lookup = await reservationLookup.GetByIdsAsync(ids, cancellationToken);
        var counts = await registrationQueryService.GetCountsForEventAsync(entity.Id, cancellationToken);
        return EventMappingHelpers.MapToManagedDto(entity, lookup, counts);
    }

    internal static IResult ToErrorResult(EventOperationResult result) =>
        result.Status switch
        {
            EventOperationStatus.NotFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.ErrorTitle ?? "Not Found",
                detail: result.ErrorDetail),
            EventOperationStatus.Forbidden => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: result.ErrorTitle ?? "Forbidden",
                detail: result.ErrorDetail),
            EventOperationStatus.Conflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.ErrorTitle ?? "Conflict",
                detail: result.ErrorDetail),
            _ => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.ErrorTitle ?? "Validation Error",
                detail: result.ErrorDetail)
        };
}
