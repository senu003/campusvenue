using CampusVenue.Api.Modules.Identity.Domain;

namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Metadata record for a photograph associated with a university venue.
/// Binary image content is stored via <see cref="Infrastructure.Storage.IMediaStorage"/> using <see cref="StorageKey"/>.
/// </summary>
public class VenueMedia
{
    public Guid Id { get; set; }

    public Guid VenueId { get; set; }
    public Venue Venue { get; set; } = null!;

    public string OriginalFileName { get; set; } = string.Empty;

    public string StorageKey { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public int SortOrder { get; set; }

    public bool IsCover { get; set; }

    public string? Caption { get; set; }

    public string? AltText { get; set; }

    public string Category { get; set; } = VenueMediaCategories.Interior;

    public string PublicationStatus { get; set; } = VenueMediaPublicationStatuses.Published;

    public Guid UploadedByUserId { get; set; }
    public ApplicationUser UploadedByUser { get; set; } = null!;

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
