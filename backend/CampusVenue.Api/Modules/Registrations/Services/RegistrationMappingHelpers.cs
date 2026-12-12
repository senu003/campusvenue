using System.Security.Cryptography;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Features.Register;

namespace CampusVenue.Api.Modules.Registrations.Services;

internal static class RegistrationMappingHelpers
{
    public static string ComputeWindowStatus(EventRegistrationDescriptor ev, DateTime nowUtc)
    {
        if (string.Equals(ev.AdmissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
        {
            return RegistrationWindowStatus.NotApplicable;
        }

        if (!ev.RegistrationOpensAtUtc.HasValue || !ev.RegistrationClosesAtUtc.HasValue)
        {
            return RegistrationWindowStatus.Closed;
        }

        var opens = DateTime.SpecifyKind(ev.RegistrationOpensAtUtc.Value, DateTimeKind.Utc);
        var closes = DateTime.SpecifyKind(ev.RegistrationClosesAtUtc.Value, DateTimeKind.Utc);

        if (nowUtc < opens)
        {
            return RegistrationWindowStatus.NotYetOpen;
        }

        if (nowUtc >= closes)
        {
            return RegistrationWindowStatus.Closed;
        }

        return RegistrationWindowStatus.Open;
    }

    public static string GenerateTicketReference(DateTime issuedAtUtc)
    {
        var randomBytes = RandomNumberGenerator.GetBytes(5);
        var suffix = Convert.ToHexString(randomBytes);
        return $"TKT-{issuedAtUtc:yyyyMMdd}-{suffix}";
    }

    public static string GenerateQrNonce()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(16);
        return Convert.ToHexString(randomBytes);
    }

    public static RegistrationTicketSummaryDto? MapTicketSummary(EventTicket? ticket)
    {
        if (ticket == null)
        {
            return null;
        }

        return new RegistrationTicketSummaryDto(
            ticket.TicketReference,
            ticket.Status,
            ticket.IssuedAtUtc,
            ticket.RevokedAtUtc,
            ticket.RevocationReason);
    }

    public static RegistrationDetailDto MapRegistrationDetail(
        EventRegistration registration,
        EventRegistrationDescriptor ev)
    {
        var seatSelectionPending = string.Equals(
            registration.Status,
            RegistrationStatus.AwaitingSeatSelection,
            StringComparison.Ordinal);

        return new RegistrationDetailDto(
            registration.Id,
            registration.EventId,
            ev.Title,
            ev.Category,
            ev.OrganizingUnit,
            ev.AdmissionMode,
            registration.Status,
            seatSelectionPending,
            seatSelectionPending
                ? "Your place is reserved against event capacity. Interactive 2D seat selection and digital pass issuance will become available in a later phase."
                : null,
            registration.RegisteredAtUtc,
            registration.CancelledAtUtc,
            ev.FirstSessionStartUtc,
            ev.LastSessionEndUtc,
            MapTicketSummary(registration.Ticket));
    }
}
