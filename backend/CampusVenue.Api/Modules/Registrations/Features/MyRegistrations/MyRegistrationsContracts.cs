using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Features.Register;

namespace CampusVenue.Api.Modules.Registrations.Features.MyRegistrations;

public record MyRegistrationDto(
    Guid Id,
    Guid EventId,
    string EventTitle,
    string EventCategory,
    string? OrganizingUnit,
    string EventStatus,
    string AdmissionMode,
    string Status,
    bool SeatSelectionPending,
    string? AdmissionNotice,
    DateTime RegisteredAtUtc,
    DateTime? CancelledAtUtc,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    IReadOnlyList<EventSessionSummaryDescriptor> Sessions,
    RegistrationTicketSummaryDto? Ticket
);
