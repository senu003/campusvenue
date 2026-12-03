namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Represents a reusable accessibility catalog feature (e.g., Wheelchair Ramp, Hearing Loop)
/// that can be associated with venues.
/// </summary>
public class AccessibilityFeature
{
    public Guid Id { get; set; }

    /// <summary>
    /// Human-readable accessibility feature name (e.g., "Wheelchair Step-Free Access", "Hearing Induction Loop").
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Normalized unique institutional catalog code (e.g., "ACC-STEPFREE", "ACC-HEARING-LOOP").
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Optional description of accessibility compliance or coverage details.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Indicates whether this catalog item is active for new venue assignments.
    /// </summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation collection
    public ICollection<VenueAccessibilityFeature> VenueAccessibilityFeatures { get; set; } = new List<VenueAccessibilityFeature>();
}
