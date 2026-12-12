using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Venues;

namespace CampusVenue.Api.Modules.Facilities.Features.Recommendations;

public static class RecommendationRejectionCategories
{
    public const string InsufficientCapacity = "InsufficientCapacity";
    public const string SlotUnavailable = "SlotUnavailable";
    public const string BufferConflict = "BufferConflict";
    public const string AvailabilityUnverified = "AvailabilityUnverified";
    public const string MissingEquipment = "MissingEquipment";
    public const string InsufficientEquipmentQuantity = "InsufficientEquipmentQuantity";
    public const string MissingAccessibilityFeature = "MissingAccessibilityFeature";
}

public record RequiredEquipmentItem(
    Guid EquipmentTypeId,
    int MinQuantity = 1
);

public record RecommendVenuesRequest(
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    int ExpectedAttendance,
    int? SetupMinutes = null,
    int? CleanupMinutes = null,
    IReadOnlyList<RequiredEquipmentItem>? RequiredEquipment = null,
    IReadOnlyList<Guid>? RequiredAccessibilityFeatureIds = null,
    Guid? PreferredBuildingId = null,
    string? PreferredVenueType = null,
    bool IncludeRejected = true,
    int? MaxResults = null
);

public record RecommendationScoreComponentDto(
    string Key,
    string Label,
    decimal Score,
    decimal MaxScore,
    string Summary
);

public record EquipmentMatchDetailDto(
    Guid EquipmentTypeId,
    string Name,
    string Code,
    int RequiredQuantity,
    int AvailableQuantity,
    bool IsSatisfied
);

public record AccessibilityMatchDetailDto(
    Guid AccessibilityFeatureId,
    string Name,
    string Code,
    bool IsSatisfied
);

public record VenueRejectionReasonDto(
    string Category,
    string Title,
    string Detail
);

public record RecommendedVenueDto(
    int Rank,
    decimal TotalScore,
    decimal MaxPossibleScore,
    decimal CapacityUtilizationPercent,
    VenueDto Venue,
    CheckAvailabilityResponse Availability,
    bool HasAssignedManagers,
    bool CanRequestBooking,
    bool PreferredBuildingMatched,
    bool PreferredVenueTypeMatched,
    IReadOnlyList<RecommendationScoreComponentDto> ScoreBreakdown,
    IReadOnlyList<EquipmentMatchDetailDto> EquipmentMatches,
    IReadOnlyList<AccessibilityMatchDetailDto> AccessibilityMatches,
    IReadOnlyList<string> Explanations,
    IReadOnlyList<string> Warnings
);

public record RejectedVenueDto(
    VenueDto Venue,
    CheckAvailabilityResponse Availability,
    IReadOnlyList<VenueRejectionReasonDto> RejectionReasons,
    IReadOnlyList<EquipmentMatchDetailDto> EquipmentMatches,
    IReadOnlyList<AccessibilityMatchDetailDto> AccessibilityMatches
);

public record RecommendVenuesResponse(
    DateTime EventStartUtc,
    DateTime EventEndUtc,
    int ExpectedAttendance,
    int? RequestedSetupMinutes,
    int? RequestedCleanupMinutes,
    int TotalEvaluatedVenues,
    int EligibleCount,
    int RejectedCount,
    IReadOnlyList<RecommendedVenueDto> RecommendedVenues,
    IReadOnlyList<RejectedVenueDto> RejectedVenues
);
