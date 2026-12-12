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

internal sealed record ValidatedAdmissionConfig(
    string AdmissionMode,
    DateTime? RegistrationOpensAtUtc,
    DateTime? RegistrationClosesAtUtc,
    int? MaxRegistrationCapacity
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

    public static (ValidatedAdmissionConfig? Value, string? ErrorMessage) ValidateAdmissionConfiguration(
        string? rawAdmissionMode,
        DateTime? rawOpensAtUtc,
        DateTime? rawClosesAtUtc,
        int? rawMaxCapacity,
        DateTime? firstSessionStartUtc,
        int availableVenueCapacity,
        bool defaultNullModeToOpen = false)
    {
        string admissionMode;
        if (string.IsNullOrWhiteSpace(rawAdmissionMode))
        {
            if (!defaultNullModeToOpen)
            {
                return (null, $"Admission mode is required. Supported modes: {string.Join(", ", EventAdmissionMode.All)}.");
            }

            if (rawOpensAtUtc.HasValue || rawClosesAtUtc.HasValue || rawMaxCapacity.HasValue)
            {
                return (null, $"Specify admissionMode explicitly when configuring registration window or capacity. Supported modes: {string.Join(", ", EventAdmissionMode.All)}.");
            }

            admissionMode = EventAdmissionMode.Open;
        }
        else if (!EventAdmissionMode.TryNormalize(rawAdmissionMode, out admissionMode))
        {
            return (null, $"Invalid admission mode '{rawAdmissionMode}'. Supported modes: {string.Join(", ", EventAdmissionMode.All)}.");
        }

        if (string.Equals(admissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
        {
            if (rawOpensAtUtc.HasValue || rawClosesAtUtc.HasValue || rawMaxCapacity.HasValue)
            {
                return (null, "Registration opening/closing times and maximum registration capacity are not applicable for Open admission events.");
            }

            return (new ValidatedAdmissionConfig(EventAdmissionMode.Open, null, null, null), null);
        }

        if (!rawOpensAtUtc.HasValue || !rawClosesAtUtc.HasValue)
        {
            return (null, $"Both registrationOpensAtUtc and registrationClosesAtUtc are required for {admissionMode} events.");
        }

        var opensAtUtc = DateTime.SpecifyKind(rawOpensAtUtc.Value, DateTimeKind.Utc);
        var closesAtUtc = DateTime.SpecifyKind(rawClosesAtUtc.Value, DateTimeKind.Utc);

        if (closesAtUtc <= opensAtUtc)
        {
            return (null, "Registration closing time must be strictly after registration opening time.");
        }

        if (firstSessionStartUtc.HasValue)
        {
            var firstStartUtc = DateTime.SpecifyKind(firstSessionStartUtc.Value, DateTimeKind.Utc);
            if (closesAtUtc >= firstStartUtc)
            {
                return (null, $"Registration must close strictly before the first scheduled session begins ({firstStartUtc:yyyy-MM-dd HH:mm} UTC).");
            }
        }

        if (!rawMaxCapacity.HasValue || rawMaxCapacity.Value <= 0)
        {
            return (null, $"Maximum registration capacity must be a positive integer for {admissionMode} events.");
        }

        if (availableVenueCapacity > 0 && rawMaxCapacity.Value > availableVenueCapacity)
        {
            return (null, $"Configured registration capacity ({rawMaxCapacity.Value}) cannot exceed the available venue capacity ({availableVenueCapacity}).");
        }

        return (new ValidatedAdmissionConfig(admissionMode, opensAtUtc, closesAtUtc, rawMaxCapacity.Value), null);
    }
}
