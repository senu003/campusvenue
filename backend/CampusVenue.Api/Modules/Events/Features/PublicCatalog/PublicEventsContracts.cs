using CampusVenue.Api.Modules.Events.Features.Management;

namespace CampusVenue.Api.Modules.Events.Features.PublicCatalog;

public record PublicEventSessionDto(
    Guid Id,
    Guid EventId,
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    string? BuildingName,
    string? BuildingCode,
    int VenueCapacity
);

public record PublicEventSummaryDto(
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
    int ActiveRegistrationCount,
    int? RemainingCapacity,
    bool HasBanner,
    EventBannerDto? Banner,
    DateTime? PublishedAtUtc,
    DateTime FirstSessionStartUtc,
    DateTime LastSessionEndUtc,
    int SessionCount,
    IReadOnlyList<string> VenueNames,
    IReadOnlyList<PublicEventSessionDto> Sessions
);

public record PublicEventDetailDto(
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
    int ActiveRegistrationCount,
    int? RemainingCapacity,
    bool HasBanner,
    EventBannerDto? Banner,
    DateTime? PublishedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? FirstSessionStartUtc,
    DateTime? LastSessionEndUtc,
    IReadOnlyList<PublicEventSessionDto> Sessions
);

public record PagedPublicEventsResponse(
    IReadOnlyList<PublicEventSummaryDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages
);

public record PublicCalendarSessionDto(
    Guid SessionId,
    Guid EventId,
    string EventTitle,
    string EventCategory,
    string? OrganizingUnit,
    bool HasBanner,
    EventBannerDto? Banner,
    string SessionTitle,
    string? SessionDescription,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid VenueId,
    string VenueName,
    string VenueCode,
    string? BuildingName,
    string? BuildingCode,
    int VenueCapacity
);

public record PublicCalendarResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    IReadOnlyList<PublicCalendarSessionDto> Sessions
);

public record PublicEventFilterVenueDto(
    Guid VenueId,
    string VenueName,
    string VenueCode,
    string? BuildingName,
    string? BuildingCode
);

public record PublicEventFiltersResponse(
    IReadOnlyList<string> Categories,
    IReadOnlyList<PublicEventFilterVenueDto> Venues
);
