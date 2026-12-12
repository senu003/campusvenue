using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Registrations.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Services;

/// <summary>
/// Authoritative query and quota synchronization service for the Registrations module.
/// </summary>
public sealed class EventRegistrationQueryService(CampusVenueDbContext dbContext)
    : IEventRegistrationQueryService
{
    public async Task<EventRegistrationCounts> GetCountsForEventAsync(
        Guid eventId,
        CancellationToken cancellationToken = default)
    {
        var map = await GetCountsForEventsAsync([eventId], cancellationToken);
        return map.TryGetValue(eventId, out var counts) ? counts : EventRegistrationCounts.Empty;
    }

    public async Task<IReadOnlyDictionary<Guid, EventRegistrationCounts>> GetCountsForEventsAsync(
        IEnumerable<Guid> eventIds,
        CancellationToken cancellationToken = default)
    {
        var ids = eventIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, EventRegistrationCounts>();
        }

        var regGroups = await dbContext.EventRegistrations
            .AsNoTracking()
            .Where(r => ids.Contains(r.EventId))
            .GroupBy(r => new { r.EventId, r.Status })
            .Select(g => new { g.Key.EventId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var ticketGroups = await dbContext.EventTickets
            .AsNoTracking()
            .Where(t => ids.Contains(t.EventId))
            .GroupBy(t => new { t.EventId, t.Status })
            .Select(g => new { g.Key.EventId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, EventRegistrationCounts>(ids.Count);
        foreach (var id in ids)
        {
            var confirmed = regGroups
                .Where(g => g.EventId == id && g.Status == RegistrationStatus.Confirmed)
                .Sum(g => g.Count);
            var awaitingSeat = regGroups
                .Where(g => g.EventId == id && g.Status == RegistrationStatus.AwaitingSeatSelection)
                .Sum(g => g.Count);
            var cancelled = regGroups
                .Where(g => g.EventId == id && g.Status == RegistrationStatus.Cancelled)
                .Sum(g => g.Count);
            var validTickets = ticketGroups
                .Where(g => g.EventId == id && g.Status == TicketStatus.Valid)
                .Sum(g => g.Count);
            var revokedTickets = ticketGroups
                .Where(g => g.EventId == id && g.Status == TicketStatus.Revoked)
                .Sum(g => g.Count);

            var active = confirmed + awaitingSeat;
            var total = active + cancelled;

            result[id] = new EventRegistrationCounts(
                active,
                confirmed,
                awaitingSeat,
                cancelled,
                total,
                validTickets,
                revokedTickets);
        }

        return result;
    }

    public async Task SyncQuotaInCurrentTransactionAsync(
        Guid eventId,
        string admissionMode,
        int? maxCapacity,
        CancellationToken cancellationToken = default)
    {
        var existingQuota = await dbContext.EventRegistrationQuotas
            .FirstOrDefaultAsync(q => q.EventId == eventId, cancellationToken);

        if (string.Equals(admissionMode, EventAdmissionMode.Open, StringComparison.Ordinal))
        {
            if (existingQuota != null)
            {
                dbContext.EventRegistrationQuotas.Remove(existingQuota);
            }
            return;
        }

        if (!maxCapacity.HasValue || maxCapacity.Value <= 0)
        {
            throw new InvalidOperationException("A positive maxCapacity is required when syncing capacity-capped event quota.");
        }

        var now = DateTime.UtcNow;
        if (existingQuota == null)
        {
            var activeCount = await dbContext.EventRegistrations
                .CountAsync(
                    r => r.EventId == eventId && r.Status != RegistrationStatus.Cancelled,
                    cancellationToken);

            dbContext.EventRegistrationQuotas.Add(new EventRegistrationQuota
            {
                EventId = eventId,
                MaxCapacity = maxCapacity.Value,
                ActiveCount = activeCount,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }
        else
        {
            existingQuota.MaxCapacity = maxCapacity.Value;
            existingQuota.UpdatedAtUtc = now;
        }
    }
}
