namespace CampusVenue.Api.Modules.Facilities.Features.Media;

/// <summary>
/// Lightweight background worker that periodically retries failed media storage deletions
/// tracked in PostgreSQL without requiring Redis or external message brokers.
/// </summary>
public sealed class PendingMediaDeletionWorker : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PendingMediaDeletionWorker> _logger;

    public PendingMediaDeletionWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<PendingMediaDeletionWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var hasNext = await timer.WaitForNextTickAsync(stoppingToken);
                if (!hasNext)
                {
                    break;
                }

                using var scope = _scopeFactory.CreateScope();
                var deletionService = scope.ServiceProvider.GetRequiredService<MediaDeletionService>();
                var result = await deletionService.RetryPendingDeletionsAsync(forceAll: false, batchSize: 25, stoppingToken);

                if (result.ProcessedCount > 0)
                {
                    _logger.LogInformation(
                        "Processed {Processed} pending media deletions ({Succeeded} succeeded, {Failed} failed).",
                        result.ProcessedCount,
                        result.SucceededCount,
                        result.FailedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Pending media deletion sweep encountered an error.");
            }
        }
    }
}
