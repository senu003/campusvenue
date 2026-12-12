namespace CampusVenue.Api.Modules.Registrations.Features.Availability;

public record MyEventRegistrationSummaryDto(
    Guid RegistrationId,
    string Status,
    string AdmissionMode,
    DateTime RegisteredAtUtc,
    DateTime? CancelledAtUtc,
    string? TicketReference,
    string? TicketStatus
);

public record EventRegistrationAvailabilityDto(
    Guid EventId,
    string EventStatus,
    string AdmissionMode,
    bool RegistrationRequired,
    DateTime? RegistrationOpensAtUtc,
    DateTime? RegistrationClosesAtUtc,
    int? MaxRegistrationCapacity,
    int ActiveRegistrationCount,
    int? RemainingCapacity,
    string WindowStatus,
    bool IsFull,
    bool CanRegister,
    string? UnavailableReason,
    MyEventRegistrationSummaryDto? MyRegistration
);
