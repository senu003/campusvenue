namespace CampusVenue.Api.Modules.Facilities.Features.Media;

public record VenueMediaDto(
    Guid Id,
    Guid VenueId,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height,
    int SortOrder,
    bool IsCover,
    string? Caption,
    string? AltText,
    string Category,
    string PublicationStatus,
    DateTime UploadedAtUtc,
    DateTime UpdatedAtUtc,
    string ContentUrl
);

public record ReorderVenueMediaRequest(
    IReadOnlyList<Guid> OrderedMediaIds
);

public record UpdateVenueMediaMetadataRequest(
    string? Caption,
    string? AltText,
    string Category,
    string PublicationStatus
);

public record PendingMediaDeletionDto(
    Guid Id,
    string Reason,
    int AttemptCount,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptedAtUtc,
    DateTime NextRetryAtUtc
);

public record RetryPendingDeletionsResponse(
    int ProcessedCount,
    int SucceededCount,
    int FailedCount
);
