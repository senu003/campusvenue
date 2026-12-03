namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Associates an <see cref="AccessibilityFeature"/> with a <see cref="Venue"/>.
/// </summary>
public class VenueAccessibilityFeature
{
    public Guid Id { get; set; }

    public Guid VenueId { get; set; }
    public Venue Venue { get; set; } = null!;

    public Guid AccessibilityFeatureId { get; set; }
    public AccessibilityFeature AccessibilityFeature { get; set; } = null!;

    /// <summary>
    /// Optional venue-specific accessibility notes (e.g., "East entrance elevator").
    /// </summary>
    public string? Notes { get; set; }

    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
