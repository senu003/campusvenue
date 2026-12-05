namespace CampusVenue.Api.Modules.Facilities.Domain;

public static class VenueMediaCategories
{
    public const string General = "General";
    public const string Exterior = "Exterior";
    public const string Interior = "Interior";
    public const string Stage = "Stage";
    public const string Seating = "Seating";
    public const string Equipment = "Equipment";
    public const string Accessibility = "Accessibility";
    public const string FloorPlan = "FloorPlan";

    public static readonly IReadOnlyList<string> All =
    [
        General,
        Exterior,
        Interior,
        Stage,
        Seating,
        Equipment,
        Accessibility,
        FloorPlan
    ];

    public static bool TryNormalize(string? value, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = Interior;
            return true;
        }

        var trimmed = value.Trim();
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

public static class VenueMediaPublicationStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";

    public static readonly IReadOnlyList<string> All =
    [
        Draft,
        Published
    ];

    public static bool TryNormalize(string? value, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = Published;
            return true;
        }

        var trimmed = value.Trim();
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
