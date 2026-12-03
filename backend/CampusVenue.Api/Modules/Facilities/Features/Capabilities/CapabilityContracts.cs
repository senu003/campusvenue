namespace CampusVenue.Api.Modules.Facilities.Features.Capabilities;

public record EquipmentTypeDto(
    Guid Id,
    string Name,
    string Code,
    string? Description,
    bool IsActive,
    int AssignedVenueCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);

public record CreateEquipmentTypeRequest(
    string Name,
    string Code,
    string? Description = null
);

public record UpdateEquipmentTypeRequest(
    string Name,
    string Code,
    string? Description,
    bool IsActive
);

public record AccessibilityFeatureDto(
    Guid Id,
    string Name,
    string Code,
    string? Description,
    bool IsActive,
    int AssignedVenueCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);

public record CreateAccessibilityFeatureRequest(
    string Name,
    string Code,
    string? Description = null
);

public record UpdateAccessibilityFeatureRequest(
    string Name,
    string Code,
    string? Description,
    bool IsActive
);

public record VenueEquipmentDto(
    Guid Id,
    Guid EquipmentTypeId,
    string Name,
    string Code,
    string? Description,
    bool IsActive,
    int Quantity,
    string? Notes,
    DateTime AssignedAtUtc,
    DateTime UpdatedAtUtc
);

public record VenueAccessibilityFeatureDto(
    Guid Id,
    Guid AccessibilityFeatureId,
    string Name,
    string Code,
    string? Description,
    bool IsActive,
    string? Notes,
    DateTime AssignedAtUtc,
    DateTime UpdatedAtUtc
);

public record VenueCapabilitiesDto(
    Guid VenueId,
    IReadOnlyList<VenueEquipmentDto> Equipment,
    IReadOnlyList<VenueAccessibilityFeatureDto> AccessibilityFeatures
);

public record AssignVenueEquipmentRequest(
    Guid EquipmentTypeId,
    int Quantity,
    string? Notes = null
);

public record UpdateVenueEquipmentRequest(
    int Quantity,
    string? Notes = null
);

public record AssignVenueAccessibilityFeatureRequest(
    Guid AccessibilityFeatureId,
    string? Notes = null
);

public record VenueEquipmentAssignmentItem(
    Guid EquipmentTypeId,
    int Quantity,
    string? Notes = null
);

public record VenueAccessibilityAssignmentItem(
    Guid AccessibilityFeatureId,
    string? Notes = null
);

public record ReplaceVenueCapabilitiesRequest(
    IReadOnlyList<VenueEquipmentAssignmentItem> Equipment,
    IReadOnlyList<VenueAccessibilityAssignmentItem> AccessibilityFeatures
);
