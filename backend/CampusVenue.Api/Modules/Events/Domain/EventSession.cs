using CampusVenue.Api.Modules.Reservations.Domain;
using NpgsqlTypes;

namespace CampusVenue.Api.Modules.Events.Domain;

/// <summary>
/// Represents an individual scheduled session belonging to an Event and backed by a ConfirmedReservation.
/// Session timing must fall within the linked reservation's approved [EventStartUtc, EventEndUtc] window
/// and cannot overlap other sessions within the same confirmed reservation.
/// </summary>
public class EventSession
{
    public Guid Id { get; set; }

    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public Guid ConfirmedReservationId { get; set; }
    public ConfirmedReservation ConfirmedReservation { get; set; } = null!;
    public EventReservation EventReservation { get; set; } = null!;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }

    /// <summary>
    /// Half-open tstzrange [StartUtc, EndUtc) used in PostgreSQL GiST exclusion constraint.
    /// </summary>
    public NpgsqlRange<DateTime> SessionRange { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
