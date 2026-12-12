namespace CampusVenue.Api.Infrastructure.Storage;

/// <summary>
/// Provider-agnostic durable deletion outbox contract for media objects across modules.
/// </summary>
public interface IMediaDeletionService
{
    Task<Guid> QueueOutboxInCurrentTransactionAsync(
        string storageKey,
        string reason,
        CancellationToken cancellationToken = default);

    Task<bool> TryExecuteImmediateDeletionAsync(
        Guid pendingDeletionId,
        string storageKey,
        CancellationToken cancellationToken = default);

    Task TryCleanupRollbackAsync(
        IEnumerable<string> storageKeys,
        string reason);
}
