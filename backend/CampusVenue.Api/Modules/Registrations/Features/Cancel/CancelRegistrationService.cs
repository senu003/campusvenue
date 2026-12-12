using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Features.Register;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Features.Cancel;

/// <summary>
/// Handles atomic registration cancellation, ticket revocation, and capacity restoration.
/// </summary>
public sealed class CancelRegistrationService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService,
    RegistrationsAuthorizationService authService,
    ILogger<CancelRegistrationService> logger)
{
    public async Task<RegistrationOperationResult> CancelAsync(
        Guid registrationId,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return new RegistrationOperationResult(
                RegistrationOperationStatus.Unauthorized,
                ErrorTitle: "Unauthorized",
                ErrorDetail: "Authentication is required.");
        }

        var initialReg = await dbContext.EventRegistrations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == registrationId, cancellationToken);

        if (initialReg == null)
        {
            return new RegistrationOperationResult(
                RegistrationOperationStatus.NotFound,
                ErrorTitle: "Registration Not Found",
                ErrorDetail: $"Registration with ID '{registrationId}' was not found.");
        }

        if (!await authService.CanCancelRegistrationAsync(user, initialReg.ParticipantUserId))
        {
            return new RegistrationOperationResult(
                RegistrationOperationStatus.Forbidden,
                ErrorTitle: "Forbidden",
                ErrorDetail: "You are not authorized to cancel another participant's registration.");
        }

        RegistrationOperationResult? outcome = null;

        var strategy = dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            outcome = null;
            dbContext.ChangeTracker.Clear();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Lock events row first (consistent lock ordering with RegisterForEventService)
            var ev = await eventLookupService.LockAndGetForRegistrationAsync(initialReg.EventId, cancellationToken);
            if (ev == null)
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.NotFound,
                    ErrorTitle: "Event Not Found",
                    ErrorDetail: "The event associated with this registration no longer exists.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var registration = await dbContext.EventRegistrations
                .Include(r => r.Ticket)
                .FirstOrDefaultAsync(r => r.Id == registrationId, cancellationToken);

            if (registration == null)
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.NotFound,
                    ErrorTitle: "Registration Not Found",
                    ErrorDetail: $"Registration with ID '{registrationId}' was not found.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (!await authService.CanCancelRegistrationAsync(user, registration.ParticipantUserId))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Forbidden,
                    ErrorTitle: "Forbidden",
                    ErrorDetail: "You are not authorized to cancel another participant's registration.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            if (string.Equals(registration.Status, RegistrationStatus.Cancelled, StringComparison.Ordinal))
            {
                outcome = new RegistrationOperationResult(
                    RegistrationOperationStatus.Conflict,
                    ErrorTitle: "Already Cancelled",
                    ErrorDetail: "This registration has already been cancelled.");
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;
            registration.Status = RegistrationStatus.Cancelled;
            registration.CancelledAtUtc = now;
            registration.UpdatedAtUtc = now;

            if (registration.Ticket != null && !string.Equals(registration.Ticket.Status, TicketStatus.Revoked, StringComparison.Ordinal))
            {
                var isAdminOverride = registration.ParticipantUserId != currentUserId.Value;
                registration.Ticket.Status = TicketStatus.Revoked;
                registration.Ticket.RevokedAtUtc = now;
                registration.Ticket.RevocationReason = isAdminOverride
                    ? "Registration cancelled by university administrator."
                    : "Registration cancelled by participant.";
                registration.Ticket.UpdatedAtUtc = now;
            }

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE event_registration_quotas
                SET active_count = active_count - 1,
                    updated_at_utc = {now}
                WHERE event_id = {registration.EventId}
                  AND active_count > 0
                """,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Cancelled registration {RegistrationId} for event {EventId} by actor {ActorUserId}",
                registration.Id,
                registration.EventId,
                currentUserId.Value);

            outcome = new RegistrationOperationResult(
                RegistrationOperationStatus.Success,
                RegistrationMappingHelpers.MapRegistrationDetail(registration, ev));
        });

        return outcome ?? new RegistrationOperationResult(
            RegistrationOperationStatus.Conflict,
            ErrorTitle: "Cancellation Failed",
            ErrorDetail: "Unable to cancel registration.");
    }
}
