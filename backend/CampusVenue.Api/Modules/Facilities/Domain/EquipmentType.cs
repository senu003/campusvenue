namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Represents a reusable equipment catalog item (e.g., 4K Projector, Wireless Microphone)
/// that can be assigned to venues with a positive quantity.
/// </summary>
public class EquipmentType
{
    public Guid Id { get; set; }

    /// <summary>
    /// Human-readable equipment name (e.g., "4K Laser Projector", "Wireless Handheld Microphone").
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Normalized unique institutional catalog code (e.g., "PROJ-4K", "MIC-WL").
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Optional operational notes or technical specification summary.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Indicates whether this catalog item is active for new venue assignments.
    /// </summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation collection
    public ICollection<VenueEquipment> VenueEquipments { get; set; } = new List<VenueEquipment>();
}
