namespace CampusVenue.Api.Modules.Events.Features.Sessions;

public record AddEventSessionRequest(
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid? ConfirmedReservationId = null
);

public record UpdateEventSessionRequest(
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid? ConfirmedReservationId = null
);
