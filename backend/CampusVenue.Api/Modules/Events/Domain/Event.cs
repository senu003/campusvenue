using CampusVenue.Api.Modules.Identity.Domain;

namespace CampusVenue.Api.Modules.Events.Domain;

/// <summary>
/// Represents a university event created from one or more confirmed venue reservations.
/// Tracks Draft/Published lifecycle, coordinator ownership, banner media metadata, and sessions.
/// </summary>
public class Event
{
    public Guid Id { get; set; }

    /// <summary>
    /// Authoritative coordinator owner (derived from the confirmed reservation requester).
    /// </summary>
    public Guid CoordinatorId { get; set; }
    public ApplicationUser Coordinator { get; set; } = null!;

    /// <summary>
    /// Actor who initially created the event record (coordinator or MFA-verified university admin).
    /// </summary>
    public Guid CreatedByUserId { get; set; }
    public ApplicationUser CreatedByUser { get; set; } = null!;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Category { get; set; } = EventCategory.General;
    public string? OrganizingUnit { get; set; }

    public string Status { get; set; } = EventStatus.Draft;

    // Admission configuration (Phase 7)
    public string AdmissionMode { get; set; } = EventAdmissionMode.Open;
    public DateTime? RegistrationOpensAtUtc { get; set; }
    public DateTime? RegistrationClosesAtUtc { get; set; }
    public int? MaxRegistrationCapacity { get; set; }

    // Banner storage metadata (persisted via IMediaStorage; internal key never exposed publicly)
    public string? BannerStorageKey { get; set; }
    public string? BannerOriginalFileName { get; set; }
    public string? BannerContentType { get; set; }
    public long? BannerSizeBytes { get; set; }
    public int? BannerWidth { get; set; }
    public int? BannerHeight { get; set; }
    public string? BannerAltText { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<EventReservation> Reservations { get; set; } = new List<EventReservation>();
    public ICollection<EventSession> Sessions { get; set; } = new List<EventSession>();
}
