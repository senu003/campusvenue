namespace CampusVenue.Api.Modules.Facilities.Domain;

/// <summary>
/// Durable outbox entry tracking storage objects whose deletion failed and must be retried idempotently.
/// </summary>
public class PendingMediaDeletion
{
    public Guid Id { get; set; }

    public string StorageKey { get; set; } = string.Empty;

    public string Reason { get; set; } = "Deleted";

    public int AttemptCount { get; set; }

    public string? LastError { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? LastAttemptedAtUtc { get; set; }

    public DateTime NextRetryAtUtc { get; set; } = DateTime.UtcNow;
}
