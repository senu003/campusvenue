using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Features.Tickets;

public enum TicketAccessStatus
{
    Success,
    Unauthorized,
    NotFound,
    Forbidden
}

public sealed record TicketDetailResult(
    TicketAccessStatus Status,
    TicketDetailDto? Ticket = null,
    string? ErrorDetail = null
);

/// <summary>
/// Strictly owner-scoped digital ticket and QR retrieval service.
/// Withholds active QR codes whenever a ticket has been revoked.
/// </summary>
public sealed class TicketService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService,
    ITicketQrCodeService qrCodeService)
{
    public async Task<IReadOnlyList<TicketSummaryDto>> ListMyTicketsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return [];
        }

        var tickets = await dbContext.EventTickets
            .AsNoTracking()
            .Where(t => t.OwnerUserId == currentUserId.Value)
            .OrderByDescending(t => t.IssuedAtUtc)
            .ThenByDescending(t => t.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        if (tickets.Count == 0)
        {
            return [];
        }

        var eventLookup = await eventLookupService.GetForRegistrationsAsync(
            tickets.Select(t => t.EventId).Distinct(),
            cancellationToken);

        return tickets.Select(t =>
        {
            eventLookup.TryGetValue(t.EventId, out var ev);
            var isValid = string.Equals(t.Status, TicketStatus.Valid, StringComparison.Ordinal);
            var qr = isValid
                ? qrCodeService.GenerateQrPass(t.TicketReference, t.QrNonce, t.IssuedAtUtc)
                : null;

            return new TicketSummaryDto(
                t.TicketReference,
                t.Status,
                ev?.AdmissionMode ?? EventAdmissionMode.GeneralAdmission,
                t.IssuedAtUtc,
                t.RevokedAtUtc,
                t.RevocationReason,
                t.EventId,
                ev?.Title ?? string.Empty,
                ev?.Category ?? EventCategory.General,
                ev?.OrganizingUnit,
                ev?.FirstSessionStartUtc,
                ev?.LastSessionEndUtc,
                qr?.QrCodeDataUrl);
        }).ToList();
    }

    public async Task<TicketDetailResult> GetTicketByReferenceAsync(
        string ticketReference,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return new TicketDetailResult(TicketAccessStatus.Unauthorized);
        }

        var normalizedRef = ticketReference?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedRef))
        {
            return new TicketDetailResult(
                TicketAccessStatus.NotFound,
                ErrorDetail: "Ticket reference is required.");
        }

        var ticket = await dbContext.EventTickets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TicketReference == normalizedRef, cancellationToken);

        if (ticket == null)
        {
            return new TicketDetailResult(
                TicketAccessStatus.NotFound,
                ErrorDetail: $"Digital ticket '{normalizedRef}' was not found.");
        }

        if (ticket.OwnerUserId != currentUserId.Value)
        {
            return new TicketDetailResult(
                TicketAccessStatus.Forbidden,
                ErrorDetail: "Only the ticket owner can retrieve this digital ticket.");
        }

        var ev = await eventLookupService.GetForRegistrationAsync(ticket.EventId, cancellationToken);
        var isValid = string.Equals(ticket.Status, TicketStatus.Valid, StringComparison.Ordinal);
        var qr = isValid
            ? qrCodeService.GenerateQrPass(ticket.TicketReference, ticket.QrNonce, ticket.IssuedAtUtc)
            : null;

        var dto = new TicketDetailDto(
            ticket.TicketReference,
            ticket.Status,
            ev?.AdmissionMode ?? EventAdmissionMode.GeneralAdmission,
            ticket.IssuedAtUtc,
            ticket.RevokedAtUtc,
            ticket.RevocationReason,
            ticket.EventId,
            ev?.Title ?? string.Empty,
            ev?.Category ?? EventCategory.General,
            ev?.OrganizingUnit,
            ev?.FirstSessionStartUtc,
            ev?.LastSessionEndUtc,
            ev?.Sessions ?? [],
            qr?.QrPayload,
            qr?.QrCodeSvg,
            qr?.QrCodeDataUrl);

        return new TicketDetailResult(TicketAccessStatus.Success, dto);
    }
}
