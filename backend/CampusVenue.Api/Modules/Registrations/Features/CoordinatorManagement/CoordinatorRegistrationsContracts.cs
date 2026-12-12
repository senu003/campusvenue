namespace CampusVenue.Api.Modules.Registrations.Features.CoordinatorManagement;

public record EventRegistrationSummaryDto(
    Guid EventId,
    string EventTitle,
    string EventStatus,
    string AdmissionMode,
    DateTime? RegistrationOpensAtUtc,
    DateTime? RegistrationClosesAtUtc,
    int? MaxRegistrationCapacity,
    int ActiveRegistrationCount,
    int? RemainingCapacity,
    int ConfirmedCount,
    int AwaitingSeatSelectionCount,
    int CancelledCount,
    int TotalRegistrationCount,
    int ValidTicketsCount,
    int RevokedTicketsCount
);

public record EventAttendeeDto(
    Guid RegistrationId,
    string ParticipantEmail,
    string AdmissionMode,
    string Status,
    DateTime RegisteredAtUtc,
    DateTime? CancelledAtUtc,
    string? TicketReference,
    string? TicketStatus
);

public record EventAttendeesResponse(
    EventRegistrationSummaryDto Summary,
    IReadOnlyList<EventAttendeeDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages
);
