using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Identity.Domain;

namespace CampusVenue.Api.Modules.Registrations.Domain;

/// <summary>
/// Digital admission pass issued for confirmed GeneralAdmission participant registrations.
/// Tracks unique non-sequential ticket reference, cryptographic QR nonce, and revocation state.
/// </summary>
public class EventTicket
{
    public Guid Id { get; set; }

    public Guid RegistrationId { get; set; }
    public EventRegistration Registration { get; set; } = null!;

    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;

    public Guid OwnerUserId { get; set; }
    public ApplicationUser OwnerUser { get; set; } = null!;

    public string TicketReference { get; set; } = string.Empty;
    public string QrNonce { get; set; } = string.Empty;
    public string Status { get; set; } = TicketStatus.Valid;

    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAtUtc { get; set; }
    public string? RevocationReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
