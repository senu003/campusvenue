namespace CampusVenue.Api.Modules.Registrations.Features.Register;

public record RegistrationTicketSummaryDto(
    string TicketReference,
    string Status,
    DateTime IssuedAtUtc,
    DateTime? RevokedAtUtc,
    string? RevocationReason
);

public record RegistrationDetailDto(
    Guid Id,
    Guid EventId,
    string EventTitle,
    string EventCategory,
    string? OrganizingUnit,
    string AdmissionMode,
    string Status,
    bool SeatSelectionPending,
    string? AdmissionNotice,
    DateTime RegisteredAtUtc,
    DateTime? CancelledAtUtc,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    RegistrationTicketSummaryDto? Ticket
);
