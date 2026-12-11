using System.Text.RegularExpressions;

namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Shared object-key hygiene validator enforcing predictable, path-traversal-safe storage keys
/// across local and cloud object storage providers.
/// </summary>
internal static partial class MediaStorageKeyValidator
{
    public static string[] ValidateAndSplitSegments(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new ArgumentException("Storage key cannot be empty.", nameof(storageKey));
        }

        if (storageKey.Contains('\\') || storageKey.Contains(':') || storageKey.Contains('\0'))
        {
            throw new ArgumentException("Storage key contains forbidden path characters.", nameof(storageKey));
        }

        if (storageKey.StartsWith('/') || storageKey.EndsWith('/'))
        {
            throw new ArgumentException("Storage key cannot start or end with '/'.", nameof(storageKey));
        }

        var segments = storageKey.Split('/');
        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment) || segment is "." or ".." || !SafeSegmentRegex().IsMatch(segment))
            {
                throw new ArgumentException("Storage key contains invalid path segments.", nameof(storageKey));
            }
        }

        return segments;
    }

    [GeneratedRegex("^[a-zA-Z0-9._-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeSegmentRegex();
}
