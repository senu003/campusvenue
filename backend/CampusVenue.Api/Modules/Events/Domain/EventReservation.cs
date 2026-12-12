using CampusVenue.Api.Modules.Reservations.Domain;

namespace CampusVenue.Api.Modules.Events.Domain;

/// <summary>
/// Associates an Event with an authoritative ConfirmedReservation.
/// A ConfirmedReservation may belong to at most one Event (enforced by unique index).
/// </summary>
public class EventReservation
{
    public Guid Id { get; set; }

    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public Guid ConfirmedReservationId { get; set; }
    public ConfirmedReservation ConfirmedReservation { get; set; } = null!;

    public DateTime AttachedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<EventSession> Sessions { get; set; } = new List<EventSession>();
}
