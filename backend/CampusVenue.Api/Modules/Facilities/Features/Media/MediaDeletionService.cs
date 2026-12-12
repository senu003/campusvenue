using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Facilities.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Media;

/// <summary>
/// Manages durable deletion outbox records so failed storage object deletions are tracked,
/// surfaced to administrators, and retried idempotently without blocking user requests.
/// </summary>
public sealed class MediaDeletionService : IMediaDeletionService
{
    private readonly CampusVenueDbContext _dbContext;
    private readonly IMediaStorage _mediaStorage;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MediaDeletionService> _logger;

    public MediaDeletionService(
        CampusVenueDbContext dbContext,
        IMediaStorage mediaStorage,
        IServiceScopeFactory scopeFactory,
        ILogger<MediaDeletionService> logger)
    {
        _dbContext = dbContext;
        _mediaStorage = mediaStorage;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public static PendingMediaDeletion CreateOutboxEntry(string storageKey, string reason)
    {
        var now = DateTime.UtcNow;
        return new PendingMediaDeletion
        {
            Id = Guid.NewGuid(),
            StorageKey = storageKey,
            Reason = reason,
            AttemptCount = 0,
            CreatedAtUtc = now,
            NextRetryAtUtc = now
        };
    }

    public async Task<Guid> QueueOutboxInCurrentTransactionAsync(
        string storageKey,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var existing = await _dbContext.PendingMediaDeletions
            .FirstOrDefaultAsync(p => p.StorageKey == storageKey, cancellationToken);

        if (existing != null)
        {
            return existing.Id;
        }

        var entry = CreateOutboxEntry(storageKey, reason);
        _dbContext.PendingMediaDeletions.Add(entry);
        return entry.Id;
    }

    public async Task<bool> TryExecuteImmediateDeletionAsync(
        Guid pendingDeletionId,
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        var deleted = false;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            deleted = false;
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            var entry = (await _dbContext.PendingMediaDeletions
                .FromSqlInterpolated($"""
                    SELECT id, storage_key, reason, attempt_count, last_error, created_at_utc, last_attempted_at_utc, next_retry_at_utc
                    FROM pending_media_deletions
                    WHERE id = {pendingDeletionId}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken))
                .SingleOrDefault();

            if (entry == null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            try
            {
                await _mediaStorage.DeleteAsync(entry.StorageKey, cancellationToken);
                _dbContext.PendingMediaDeletions.Remove(entry);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                deleted = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Immediate media deletion failed for pending deletion {PendingDeletionId}; scheduled for retry.",
                    pendingDeletionId);

                ApplyFailureBackoff(entry, ex.Message);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                deleted = false;
            }
        });

        return deleted;
    }

    public async Task TryCleanupRollbackAsync(
        IEnumerable<string> storageKeys,
        string reason)
    {
        foreach (var key in storageKeys)
        {
            try
            {
                await _mediaStorage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Rollback deletion failed; recording durable retry entry.");
                await PersistOutboxInIsolatedScopeAsync(key, reason, ex.Message);
            }
        }
    }

    public async Task<RetryPendingDeletionsResponse> RetryPendingDeletionsAsync(
        bool forceAll,
        int batchSize = 25,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
        {
            return new RetryPendingDeletionsResponse(0, 0, 0);
        }

        var succeeded = 0;
        var failed = 0;
        var attemptedIds = new List<Guid>();

        for (var i = 0; i < batchSize; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var outcome = await TryClaimAndProcessNextPendingDeletionAsync(
                forceAll,
                attemptedIds,
                cancellationToken);

            if (outcome == ClaimedDeletionOutcome.NoneAvailable)
            {
                break;
            }

            if (outcome == ClaimedDeletionOutcome.Succeeded)
            {
                succeeded++;
            }
            else
            {
                failed++;
            }
        }

        return new RetryPendingDeletionsResponse(succeeded + failed, succeeded, failed);
    }

    private async Task<ClaimedDeletionOutcome> TryClaimAndProcessNextPendingDeletionAsync(
        bool forceAll,
        List<Guid> attemptedIds,
        CancellationToken cancellationToken)
    {
        var outcome = ClaimedDeletionOutcome.NoneAvailable;
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            outcome = ClaimedDeletionOutcome.NoneAvailable;
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var excludedIds = attemptedIds.ToArray();

            var item = (await _dbContext.PendingMediaDeletions
                .FromSqlInterpolated($"""
                    SELECT id, storage_key, reason, attempt_count, last_error, created_at_utc, last_attempted_at_utc, next_retry_at_utc
                    FROM pending_media_deletions
                    WHERE ({forceAll} OR next_retry_at_utc <= {now})
                      AND NOT (id = ANY({excludedIds}))
                    ORDER BY next_retry_at_utc ASC
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken))
                .SingleOrDefault();

            if (item == null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return;
            }

            try
            {
                await _mediaStorage.DeleteAsync(item.StorageKey, cancellationToken);
                _dbContext.PendingMediaDeletions.Remove(item);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                outcome = ClaimedDeletionOutcome.Succeeded;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Retry deletion attempt {Attempt} failed for pending deletion {PendingDeletionId}.",
                    item.AttemptCount + 1,
                    item.Id);

                ApplyFailureBackoff(item, ex.Message);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                if (!attemptedIds.Contains(item.Id))
                {
                    attemptedIds.Add(item.Id);
                }

                outcome = ClaimedDeletionOutcome.Failed;
            }
        });

        return outcome;
    }

    private enum ClaimedDeletionOutcome
    {
        NoneAvailable = 0,
        Succeeded = 1,
        Failed = 2
    }

    private async Task PersistOutboxInIsolatedScopeAsync(string storageKey, string reason, string errorMessage)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CampusVenueDbContext>();
            var existing = await db.PendingMediaDeletions
                .FirstOrDefaultAsync(p => p.StorageKey == storageKey, CancellationToken.None);

            if (existing == null)
            {
                existing = CreateOutboxEntry(storageKey, reason);
                ApplyFailureBackoff(existing, errorMessage);
                db.PendingMediaDeletions.Add(existing);
            }
            else
            {
                ApplyFailureBackoff(existing, errorMessage);
            }

            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception persistEx)
        {
            _logger.LogError(persistEx, "Failed to persist durable deletion retry record during rollback.");
        }
    }

    private static void ApplyFailureBackoff(PendingMediaDeletion entry, string errorMessage)
    {
        var now = DateTime.UtcNow;
        entry.AttemptCount += 1;
        entry.LastAttemptedAtUtc = now;
        entry.LastError = SanitizeError(errorMessage);
        var delayMinutes = Math.Min(60, Math.Pow(2, Math.Min(entry.AttemptCount - 1, 6)));
        entry.NextRetryAtUtc = now.AddMinutes(delayMinutes);
    }

    private static string SanitizeError(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Storage deletion error.";
        }

        var trimmed = message.Trim();
        return trimmed.Length <= 1000 ? trimmed : trimmed[..1000];
    }
}
