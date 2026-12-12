using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Reservations.Services;

namespace CampusVenue.Api.Modules.Events.Services;

internal sealed record ValidatedEventFields(
    string Title,
    string? Description,
    string Category,
    string? OrganizingUnit
);

internal sealed record ValidatedSessionFields(
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc
);

/// <summary>
/// Pure validation and temporal invariant checks for events and multi-session schedules.
/// Relies on ConfirmedReservation [EventStartUtc, EventEndUtc] bounds without duplicating venue availability logic.
/// </summary>
internal static class EventValidationHelper
{
    public const int MaxEventTitleLength = 200;
    public const int MaxEventDescriptionLength = 4000;
    public const int MaxOrganizingUnitLength = 200;
    public const int MaxSessionTitleLength = 200;
    public const int MaxSessionDescriptionLength = 2000;
    public const int MaxBannerAltTextLength = 300;
    public const int MaxSessionsPerEvent = 50;

    public static (ValidatedEventFields? Value, string? ErrorMessage) ValidateEventFields(
        string? rawTitle,
        string? rawDescription,
        string? rawCategory,
        string? rawOrganizingUnit)
    {
        var title = rawTitle?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            return (null, "Event title is required.");
        }

        if (title.Length > MaxEventTitleLength)
        {
            return (null, $"Event title cannot exceed {MaxEventTitleLength} characters.");
        }

        var description = string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription.Trim();
        if (description is { Length: > MaxEventDescriptionLength })
        {
            return (null, $"Event description cannot exceed {MaxEventDescriptionLength} characters.");
        }

        if (!EventCategory.TryNormalize(rawCategory, out var category))
        {
            return (null, $"Invalid event category '{rawCategory}'. Supported categories: {string.Join(", ", EventCategory.All)}.");
        }

        var organizingUnit = string.IsNullOrWhiteSpace(rawOrganizingUnit) ? null : rawOrganizingUnit.Trim();
        if (organizingUnit is { Length: > MaxOrganizingUnitLength })
        {
            return (null, $"Organizing unit cannot exceed {MaxOrganizingUnitLength} characters.");
        }

        return (new ValidatedEventFields(title, description, category, organizingUnit), null);
    }

    public static (ValidatedSessionFields? Value, string? ErrorMessage, bool IsConflict) ValidateSessionAgainstReservation(
        string? rawTitle,
        string? rawDescription,
        DateTime rawStartUtc,
        DateTime rawEndUtc,
        ConfirmedReservationDescriptor reservation,
        IEnumerable<(Guid SessionId, string Title, DateTime StartUtc, DateTime EndUtc)> existingSessionsOnReservation,
        Guid? excludeSessionId = null)
    {
        var title = rawTitle?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            return (null, "Session title is required.", false);
        }

        if (title.Length > MaxSessionTitleLength)
        {
            return (null, $"Session title cannot exceed {MaxSessionTitleLength} characters.", false);
        }

        var description = string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription.Trim();
        if (description is { Length: > MaxSessionDescriptionLength })
        {
            return (null, $"Session description cannot exceed {MaxSessionDescriptionLength} characters.", false);
        }

        var startUtc = DateTime.SpecifyKind(rawStartUtc, DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(rawEndUtc, DateTimeKind.Utc);

        if (endUtc <= startUtc)
        {
            return (null, "Session end time must be strictly after session start time.", false);
        }

        var resStartUtc = DateTime.SpecifyKind(reservation.EventStartUtc, DateTimeKind.Utc);
        var resEndUtc = DateTime.SpecifyKind(reservation.EventEndUtc, DateTimeKind.Utc);

        if (startUtc < resStartUtc || endUtc > resEndUtc)
        {
            return (
                null,
                $"Session '{title}' ({startUtc:yyyy-MM-dd HH:mm} - {endUtc:yyyy-MM-dd HH:mm} UTC) falls outside confirmed reservation {reservation.ReservationReference}'s approved event window ({resStartUtc:yyyy-MM-dd HH:mm} - {resEndUtc:yyyy-MM-dd HH:mm} UTC).",
                false);
        }

        foreach (var existing in existingSessionsOnReservation)
        {
            if (excludeSessionId.HasValue && existing.SessionId == excludeSessionId.Value)
            {
                continue;
            }

            if (existing.StartUtc < endUtc && existing.EndUtc > startUtc)
            {
                return (
                    null,
                    $"Session '{title}' overlaps existing session '{existing.Title}' ({existing.StartUtc:yyyy-MM-dd HH:mm} - {existing.EndUtc:yyyy-MM-dd HH:mm} UTC) on reservation {reservation.ReservationReference}.",
                    true);
            }
        }

        return (new ValidatedSessionFields(title, description, startUtc, endUtc), null, false);
    }
}
