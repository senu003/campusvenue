namespace CampusVenue.Api.Modules.Registrations.Domain;

/// <summary>
/// Canonical participant registration statuses.
/// </summary>
public static class RegistrationStatus
{
    public const string Confirmed = "Confirmed";
    public const string AwaitingSeatSelection = "AwaitingSeatSelection";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All =
    [
        Confirmed,
        AwaitingSeatSelection,
        Cancelled
    ];

    public static readonly IReadOnlyList<string> ActiveStatuses =
    [
        Confirmed,
        AwaitingSeatSelection
    ];

    public static bool IsActive(string? status) =>
        string.Equals(status, Confirmed, StringComparison.Ordinal) ||
        string.Equals(status, AwaitingSeatSelection, StringComparison.Ordinal);

    public static bool TryNormalize(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = string.Empty;
            return false;
        }

        var trimmed = raw.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                normalized = candidate;
                return true;
            }
        }

        normalized = string.Empty;
        return false;
    }
}

/// <summary>
/// Digital ticket lifecycle statuses.
/// </summary>
public static class TicketStatus
{
    public const string Valid = "Valid";
    public const string Revoked = "Revoked";

    public static readonly IReadOnlyList<string> All =
    [
        Valid,
        Revoked
    ];
}

/// <summary>
/// Computed status of an event's registration window.
/// </summary>
public static class RegistrationWindowStatus
{
    public const string NotApplicable = "NotApplicable";
    public const string NotYetOpen = "NotYetOpen";
    public const string Open = "Open";
    public const string Closed = "Closed";
}
