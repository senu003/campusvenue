namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Stream result returned when opening a stored media object for reading.
/// </summary>
public sealed record MediaFileStreamResult(Stream Stream, long? ContentLength);

/// <summary>
/// Storage-provider-agnostic contract for persisting, reading, and deleting media binaries.
/// Designed for seamless replacement of local filesystem storage with cloud object storage (Cloudflare R2 / S3).
/// </summary>
public interface IMediaStorage
{
    Task SaveAsync(
        string storageKey,
        Stream content,
        string contentType,
        long? contentLength = null,
        CancellationToken cancellationToken = default);

    Task<MediaFileStreamResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken = default);
}
