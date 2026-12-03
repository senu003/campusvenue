namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Associates an <see cref="EquipmentType"/> with a <see cref="Venue"/> along with a positive quantity.
/// </summary>
public class VenueEquipment
{
    public Guid Id { get; set; }

    public Guid VenueId { get; set; }
    public Venue Venue { get; set; } = null!;

    public Guid EquipmentTypeId { get; set; }
    public EquipmentType EquipmentType { get; set; } = null!;

    /// <summary>
    /// Number of units available in the venue. Must be strictly greater than zero.
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// Optional venue-specific installation or usage notes (e.g., "Ceiling mounted").
    /// </summary>
    public string? Notes { get; set; }

    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
