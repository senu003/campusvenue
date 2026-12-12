using CampusVenue.Api.Modules.Events.Services;

namespace CampusVenue.Api.Modules.Registrations.Features.Tickets;

public record TicketSummaryDto(
    string TicketReference,
    string Status,
    string AdmissionMode,
    DateTime IssuedAtUtc,
    DateTime? RevokedAtUtc,
    string? RevocationReason,
    Guid EventId,
    string EventTitle,
    string EventCategory,
    string? OrganizingUnit,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    string? QrCodeDataUrl
);

public record TicketDetailDto(
    string TicketReference,
    string Status,
    string AdmissionMode,
    DateTime IssuedAtUtc,
    DateTime? RevokedAtUtc,
    string? RevocationReason,
    Guid EventId,
    string EventTitle,
    string EventCategory,
    string? OrganizingUnit,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    IReadOnlyList<EventSessionSummaryDescriptor> Sessions,
    string? QrPayload,
    string? QrCodeSvg,
    string? QrCodeDataUrl
);
