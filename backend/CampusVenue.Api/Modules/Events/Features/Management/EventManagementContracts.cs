namespace CampusVenue.Api.Modules.Events.Features.Management;

public record EventBannerDto(
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height,
    string? AltText,
    string ContentUrl,
    DateTime UpdatedAtUtc
);

public record LinkedReservationDto(
    Guid ConfirmedReservationId,
    string ReservationReference,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    bool VenueIsActive,
    int VenueCapacity,
    string? BuildingName,
    string? BuildingCode,
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    DateTime AttachedAtUtc,
    int SessionCount
);

public record EventSessionDto(
    Guid Id,
    Guid EventId,
    Guid ConfirmedReservationId,
    string ReservationReference,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    string? BuildingName,
    string? BuildingCode,
    int VenueCapacity,
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);

public record ManagedEventDto(
    Guid Id,
    string Title,
    string? Description,
    string Category,
    string? OrganizingUnit,
    string Status,
    string AdmissionMode,
    DateTime? RegistrationOpensAtUtc,
    DateTime? RegistrationClosesAtUtc,
    int? MaxRegistrationCapacity,
    int AvailableVenueCapacity,
    int ActiveRegistrationCount,
    int ConfirmedRegistrationCount,
    int AwaitingSeatSelectionCount,
    int CancelledRegistrationCount,
    int? RemainingCapacity,
    Guid CoordinatorId,
    string CoordinatorEmail,
    bool HasBanner,
    EventBannerDto? Banner,
    DateTime? PublishedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    IReadOnlyList<LinkedReservationDto> LinkedReservations,
    IReadOnlyList<EventSessionDto> Sessions
);

public record EligibleReservationDto(
    Guid ConfirmedReservationId,
    string ReservationReference,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    bool VenueIsActive,
    int VenueCapacity,
    string? BuildingName,
    string? BuildingCode,
    Guid CoordinatorId,
    string CoordinatorEmail,
    string SuggestedEventTitle,
    int ExpectedAttendance,
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    DateTime ConfirmedAtUtc,
    Guid? LinkedEventId,
    string? LinkedEventTitle,
    string? LinkedEventStatus
);

public record CreateEventSessionInput(
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid? ConfirmedReservationId = null
);

public record CreateEventRequest(
    Guid ConfirmedReservationId,
    string Title,
    string? Description,
    string? Category,
    string? OrganizingUnit,
    IReadOnlyList<CreateEventSessionInput>? Sessions = null,
    string? AdmissionMode = null,
    DateTime? RegistrationOpensAtUtc = null,
    DateTime? RegistrationClosesAtUtc = null,
    int? MaxRegistrationCapacity = null
);

public record UpdateEventRequest(
    string Title,
    string? Description,
    string? Category,
    string? OrganizingUnit,
    string? AdmissionMode = null,
    DateTime? RegistrationOpensAtUtc = null,
    DateTime? RegistrationClosesAtUtc = null,
    int? MaxRegistrationCapacity = null
);
