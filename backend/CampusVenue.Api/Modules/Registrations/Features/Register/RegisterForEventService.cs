using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CampusVenue.Api.Modules.Registrations.Features.Register;

public enum RegistrationOperationStatus
{
    Success,
    Unauthorized,
    NotFound,
    Forbidden,
    ValidationError,
    Conflict
}

public sealed record RegistrationOperationResult(
    RegistrationOperationStatus Status,
    RegistrationDetailDto? Registration = null,
    string? ErrorTitle = null,
    string? ErrorDetail = null
);

/// <summary>
/// Handles transactional participant registration with PostgreSQL row-level locking,
/// atomic quota consumption, duplicate active registration prevention, and ticket issuance.
/// </summary>
public sealed class RegisterForEventService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService,
    ILogger<RegisterForEventService> logger)
{
    public async Task<RegistrationOperationResult> RegisterAsync(
        Guid eventId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return new RegistrationOperationResult(
                RegistrationOperationStatus.Unauthorized,
                ErrorTitle: "Unauthorized",
                ErrorDetail: "Authentication is required to register for an event.");
        }

        if (eventId == Guid.Empty)
        {
            return new RegistrationOperationResult(
                RegistrationOperationStatus.ValidationError,
                ErrorTitle: "Validation Error",
                ErrorDetail: "A valid event identifier is required.");
        }

        RegistrationOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            var ev = await eventLookupService.LockAndGetForRegistrationAsync(eventId, cancellationToken);
            if (ev == null)
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.NotFound,
                    ErrorTitle: "Event Not Found",
                    ErrorDetail: $"Event with ID '{eventId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (!string.Equals(ev.Status, EventStatus.Published, StringComparison.Ordinal))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Event Not Published",
                    ErrorDetail: "Registrations are only accepted once an event has been published.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (string.Equals(ev.AdmissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Registration Not Required",
                    ErrorDetail: "This event uses Open admission. No registration or ticket is required.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;
            var windowStatus = RegistrationMappingHelpers.ComputeWindowStatus(ev, now);
            if (string.Equals(windowStatus, RegistrationWindowStatus.NotYetOpen, StringComparison.Ordinal))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Registration Not Open Yet",
                    ErrorDetail: ev.RegistrationOpensAtUtc.HasValue
                        ? $"Registration opens on {ev.RegistrationOpensAtUtc.Value:yyyy-MM-dd HH:mm} UTC."
                        : "Registration has not opened yet.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (string.Equals(windowStatus, RegistrationWindowStatus.Closed, StringComparison.Ordinal))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Registration Closed",
                    ErrorDetail: ev.RegistrationClosesAtUtc.HasValue
                        ? $"Registration closed on {ev.RegistrationClosesAtUtc.Value:yyyy-MM-dd HH:mm} UTC."
                        : "Registration for this event is closed.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var hasActiveDuplicate = await dbContext.EventRegistrations
                .AsNoTracking()
                .AnyAsync(
                    r => r.EventId == eventId &&
                         r.ParticipantUserId == currentUserId.Value &&
                         r.Status != RegistrationStatus.Cancelled,
                    cancellationToken);

            if (hasActiveDuplicate)
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Already Registered",
                    ErrorDetail: "You already have an active registration for this event.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            // Atomic conditional quota update: prevents exceeding MaxRegistrationCapacity under concurrency
            var quotaRowsUpdated = await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE event_registration_quotas
                SET active_count = active_count + 1,
                    updated_at_utc = {now}
                WHERE event_id = {eventId}
                  AND active_count < max_capacity
                """,
                cancellationToken);

            if (quotaRowsUpdated == 0)
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Event Full",
                    ErrorDetail: "This event has reached its maximum registration capacity.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var isGeneralAdmission = string.Equals(ev.AdmissionMode, EventAdmissionMode.GeneralAdmission, StringComparison.Ordinal);
            var registration = new EventRegistration
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                ParticipantUserId = currentUserId.Value,
                AdmissionModeSnapshot = ev.AdmissionMode,
                Status = isGeneralAdmission
                    ? RegistrationStatus.Confirmed
                    : RegistrationStatus.AwaitingSeatSelection,
                RegisteredAtUtc = now,
                CancelledAtUtc = null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            EventTicket? ticket = null;
            if (isGeneralAdmission)
            {
                ticket = new EventTicket
                {
                    Id = Guid.NewGuid(),
                    RegistrationId = registration.Id,
                    EventId = eventId,
                    OwnerUserId = currentUserId.Value,
                    TicketReference = RegistrationMappingHelpers.GenerateTicketReference(now),
                    QrNonce = RegistrationMappingHelpers.GenerateQrNonce(),
                    Status = TicketStatus.Valid,
                    IssuedAtUtc = now,
                    RevokedAtUtc = null,
                    RevocationReason = null,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                registration.Ticket = ticket;
                dbContext.EventTickets.Add(ticket);
            }

            dbContext.EventRegistrations.Add(registration);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx &&
                                               (pgEx.SqlState == PostgresErrorCodes.UniqueViolation ||
                                                pgEx.SqlState == PostgresErrorCodes.CheckViolation ||
                                                pgEx.SqlState == PostgresErrorCodes.SerializationFailure ||
                                                pgEx.SqlState == PostgresErrorCodes.DeadlockDetected))
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning(
                    "Registration concurrency conflict for event {EventId} and user {UserId}: {SqlState} ({Constraint})",
                    eventId,
                    currentUserId.Value,
                    pgEx.SqlState,
                    pgEx.ConstraintName);

                var detail = pgEx.SqlState == PostgresErrorCodes.UniqueViolation &&
                             string.Equals(pgEx.ConstraintName, "ux_event_registrations_event_participant_active", StringComparison.Ordinal)
                    ? "You already have an active registration for this event."
                    : pgEx.SqlState == PostgresErrorCodes.CheckViolation
                        ? "This event has reached its maximum registration capacity."
                        : "A concurrent registration conflict occurred. Please retry.";

                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Registration Conflict",
                    ErrorDetail: detail);
                return;
            }

            logger.LogInformation(
                "Registered user {UserId} for event {EventId} with mode {AdmissionMode} and status {Status}",
                currentUserId.Value,
                eventId,
                ev.AdmissionMode,
                registration.Status);

            outcome = new RegistrationOperationResult(
                RegistrationOperationStatus.Success,
                RegistrationMappingHelpers.MapRegistrationDetail(registration, ev));
        });

        return outcome ?? new RegistrationOperationResult(
            RegistrationOperationStatus.Conflict,
            ErrorTitle: "Registration Failed",
            ErrorDetail: "Unable to complete event registration.");
    }

    internal static IResult ToErrorResult(RegistrationOperationResult result) =>
        result.Status switch
        {
            RegistrationOperationStatus.Unauthorized => Results.Unauthorized(),
            RegistrationOperationStatus.NotFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.ErrorTitle ?? "Not Found",
                detail: result.ErrorDetail),
            RegistrationOperationStatus.Forbidden => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: result.ErrorTitle ?? "Forbidden",
                detail: result.ErrorDetail),
            RegistrationOperationStatus.Conflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.ErrorTitle ?? "Conflict",
                detail: result.ErrorDetail),
            _ => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.ErrorTitle ?? "Validation Error",
                detail: result.ErrorDetail)
        };
}
