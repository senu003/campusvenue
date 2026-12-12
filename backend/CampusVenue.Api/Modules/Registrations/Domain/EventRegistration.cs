using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Identity.Domain;

namespace CampusVenue.Api.Modules.Registrations.Domain;

/// <summary>
/// Represents an authenticated participant's registration (or pending-seat place reservation) for a published event.
/// </summary>
public class EventRegistration
{
    public Guid Id { get; set; }

    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public Guid ParticipantUserId { get; set; }
    public ApplicationUser ParticipantUser { get; set; } = null!;

    public string AdmissionModeSnapshot { get; set; } = EventAdmissionMode.GeneralAdmission;
    public string Status { get; set; } = RegistrationStatus.Confirmed;

    public DateTime RegisteredAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CancelledAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public EventTicket? Ticket { get; set; }
}
