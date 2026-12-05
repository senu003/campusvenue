using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Facilities.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Media;

/// <summary>
/// Manages durable deletion outbox records so failed storage object deletions are tracked,
/// surfaced to administrators, and retried idempotently without blocking user requests.
/// </summary>
public sealed class MediaDeletionService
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

    public async Task<bool> TryExecuteImmediateDeletionAsync(
        Guid pendingDeletionId,
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _mediaStorage.DeleteAsync(storageKey, cancellationToken);

            var entry = await _dbContext.PendingMediaDeletions
                .FirstOrDefaultAsync(p => p.Id == pendingDeletionId, cancellationToken);
            if (entry != null)
            {
                _dbContext.PendingMediaDeletions.Remove(entry);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            return true;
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

            await RecordFailureAsync(_dbContext, pendingDeletionId, ex.Message, cancellationToken);
            return false;
        }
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
        var now = DateTime.UtcNow;
        var query = _dbContext.PendingMediaDeletions.AsQueryable();
        if (!forceAll)
        {
            query = query.Where(p => p.NextRetryAtUtc <= now);
        }

        var dueItems = await query
            .OrderBy(p => p.NextRetryAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var succeeded = 0;
        var failed = 0;

        foreach (var item in dueItems)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await _mediaStorage.DeleteAsync(item.StorageKey, cancellationToken);
                _dbContext.PendingMediaDeletions.Remove(item);
                await _dbContext.SaveChangesAsync(cancellationToken);
                succeeded++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(
                    ex,
                    "Retry deletion attempt {Attempt} failed for pending deletion {PendingDeletionId}.",
                    item.AttemptCount + 1,
                    item.Id);

                ApplyFailureBackoff(item, ex.Message);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return new RetryPendingDeletionsResponse(dueItems.Count, succeeded, failed);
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

    private static async Task RecordFailureAsync(
        CampusVenueDbContext dbContext,
        Guid pendingDeletionId,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        var entry = await dbContext.PendingMediaDeletions
            .FirstOrDefaultAsync(p => p.Id == pendingDeletionId, cancellationToken);

        if (entry == null)
        {
            return;
        }

        ApplyFailureBackoff(entry, errorMessage);
        await dbContext.SaveChangesAsync(cancellationToken);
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
