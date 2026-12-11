using Microsoft.Extensions.Options;

namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Configurable storage and validation constraints for uploaded media files.
/// </summary>
public sealed class MediaStorageOptions
{
    public const string SectionName = "VenueMediaStorage";
    public const string LocalProvider = "Local";
    public const string CloudflareR2Provider = "CloudflareR2";

    /// <summary>
    /// Active storage provider ("Local" for development/testing, "CloudflareR2" for production object storage).
    /// </summary>
    public string Provider { get; set; } = LocalProvider;

    /// <summary>
    /// Root directory for local filesystem media storage in development.
    /// Relative paths are resolved against the application content root.
    /// </summary>
    public string RootPath { get; set; } = "storage/venue-media";

    /// <summary>
    /// Maximum allowed file size per uploaded image in bytes (default: 5 MB).
    /// </summary>
    public long MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>
    /// Maximum number of files permitted in a single upload request.
    /// </summary>
    public int MaxFilesPerUpload { get; set; } = 10;

    /// <summary>
    /// Maximum total media items permitted per venue.
    /// </summary>
    public int MaxMediaPerVenue { get; set; } = 20;

    /// <summary>
    /// Minimum allowed image width in pixels.
    /// </summary>
    public int MinWidth { get; set; } = 16;

    /// <summary>
    /// Minimum allowed image height in pixels.
    /// </summary>
    public int MinHeight { get; set; } = 16;

    /// <summary>
    /// Maximum allowed image width in pixels.
    /// </summary>
    public int MaxWidth { get; set; } = 8192;

    /// <summary>
    /// Maximum allowed image height in pixels.
    /// </summary>
    public int MaxHeight { get; set; } = 8192;

    /// <summary>
    /// Configuration section for Cloudflare R2 S3-compatible object storage.
    /// </summary>
    public CloudflareR2Options R2 { get; set; } = new();
}

/// <summary>
/// Cloudflare R2 configuration settings. Secrets must be supplied via User Secrets or environment variables.
/// </summary>
public sealed class CloudflareR2Options
{
    public string Endpoint { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string Region { get; set; } = "auto";
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
}

/// <summary>
/// Startup validator ensuring media limits and selected storage provider settings are valid.
/// </summary>
public sealed class MediaStorageOptionsValidator : IValidateOptions<MediaStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, MediaStorageOptions options)
    {
        var errors = new List<string>();

        if (options.MaxFileSizeBytes <= 0)
        {
            errors.Add("VenueMediaStorage:MaxFileSizeBytes must be greater than zero.");
        }

        if (options.MaxFilesPerUpload <= 0)
        {
            errors.Add("VenueMediaStorage:MaxFilesPerUpload must be greater than zero.");
        }

        if (options.MaxMediaPerVenue <= 0)
        {
            errors.Add("VenueMediaStorage:MaxMediaPerVenue must be greater than zero.");
        }

        if (options.MinWidth <= 0 || options.MinHeight <= 0)
        {
            errors.Add("VenueMediaStorage:MinWidth and MinHeight must be positive.");
        }

        if (options.MaxWidth < options.MinWidth || options.MaxHeight < options.MinHeight)
        {
            errors.Add("VenueMediaStorage:MaxWidth and MaxHeight must be greater than or equal to MinWidth and MinHeight.");
        }

        var provider = options.Provider?.Trim() ?? string.Empty;
        if (string.Equals(provider, MediaStorageOptions.LocalProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(options.RootPath))
            {
                errors.Add("VenueMediaStorage:RootPath is required when Provider is 'Local'.");
            }
        }
        else if (string.Equals(provider, MediaStorageOptions.CloudflareR2Provider, StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = options.R2.Endpoint?.Trim();
            if (string.IsNullOrWhiteSpace(endpoint) ||
                !Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri) ||
                !string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("VenueMediaStorage:R2:Endpoint must be a valid https:// URL when Provider is 'CloudflareR2'.");
            }

            if (string.IsNullOrWhiteSpace(options.R2.BucketName))
            {
                errors.Add("VenueMediaStorage:R2:BucketName is required when Provider is 'CloudflareR2'.");
            }

            if (string.IsNullOrWhiteSpace(options.R2.Region))
            {
                errors.Add("VenueMediaStorage:R2:Region is required when Provider is 'CloudflareR2'.");
            }

            if (string.IsNullOrWhiteSpace(options.R2.AccessKeyId))
            {
                errors.Add("VenueMediaStorage:R2:AccessKeyId is required when Provider is 'CloudflareR2'.");
            }

            if (string.IsNullOrWhiteSpace(options.R2.SecretAccessKey))
            {
                errors.Add("VenueMediaStorage:R2:SecretAccessKey is required when Provider is 'CloudflareR2'.");
            }
        }
        else
        {
            errors.Add($"VenueMediaStorage:Provider '{options.Provider}' is invalid. Supported values are 'Local' and 'CloudflareR2'.");
        }

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }
}
