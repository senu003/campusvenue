namespace CampusVenue.Api.Modules.Events.Domain;

/// <summary>
/// Publication lifecycle states for a campus event.
/// </summary>
public static class EventStatus
{
    public const string Draft = "Draft";
    public const string Published = "Published";

    public static readonly IReadOnlyList<string> All =
    [
        Draft,
        Published
    ];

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
/// Supported participant admission modes for campus events.
/// </summary>
public static class EventAdmissionMode
{
    public const string GeneralAdmission = "GeneralAdmission";
    public const string AssignedSeating = "AssignedSeating";
    public const string Open = "Open";

    public static readonly IReadOnlyList<string> All =
    [
        GeneralAdmission,
        AssignedSeating,
        Open
    ];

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
/// Canonical campus event categories for listing and calendar filtering.
/// </summary>
public static class EventCategory
{
    public const string Academic = "Academic";
    public const string Conference = "Conference";
    public const string Workshop = "Workshop";
    public const string Seminar = "Seminar";
    public const string Cultural = "Cultural";
    public const string StudentClub = "StudentClub";
    public const string Sports = "Sports";
    public const string General = "General";

    public static readonly IReadOnlyList<string> All =
    [
        Academic,
        Conference,
        Workshop,
        Seminar,
        Cultural,
        StudentClub,
        Sports,
        General
    ];

    public static bool TryNormalize(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = General;
            return true;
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
