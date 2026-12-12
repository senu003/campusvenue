using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Domain;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Registrations.Features.MyRegistrations;

public sealed class MyRegistrationsService(
    CampusVenueDbContext dbContext,
    IEventLookupService eventLookupService)
{
    public async Task<(IReadOnlyList<MyRegistrationDto>? Items, string? ValidationError)> ListMineAsync(
        ClaimsPrincipal user,
        string? statusFilter,
        CancellationToken cancellationToken = default)
    {
        var currentUserId = RegistrationsAuthorizationService.GetCurrentUserId(user);
        if (!currentUserId.HasValue)
        {
            return (null, "Authenticated user identifier is missing.");
        }

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(statusFilter))
        {
            if (!RegistrationStatus.TryNormalize(statusFilter, out var s))
            {
                return (null, $"Invalid status '{statusFilter}'. Supported statuses: {string.Join(", ", RegistrationStatus.All)}.");
            }
            normalizedStatus = s;
        }

        var query = dbContext.EventRegistrations
            .AsNoTracking()
            .Include(r => r.Ticket)
            .Where(r => r.ParticipantUserId == currentUserId.Value);

        if (normalizedStatus != null)
        {
            query = query.Where(r => r.Status == normalizedStatus);
        }

        var registrations = await query
            .OrderByDescending(r => r.RegisteredAtUtc)
            .ThenByDescending(r => r.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        if (registrations.Count == 0)
        {
            return ([], null);
        }

        var eventLookup = await eventLookupService.GetForRegistrationsAsync(
            registrations.Select(r => r.EventId).Distinct(),
            cancellationToken);

        var items = registrations.Select(r =>
        {
            eventLookup.TryGetValue(r.EventId, out var ev);
            var seatPending = string.Equals(r.Status, RegistrationStatus.AwaitingSeatSelection, StringComparison.Ordinal);

            return new MyRegistrationDto(
                r.Id,
                r.EventId,
                ev?.Title ?? string.Empty,
                ev?.Category ?? "General",
                ev?.OrganizingUnit,
                ev?.Status ?? string.Empty,
                r.AdmissionModeSnapshot,
                r.Status,
                seatPending,
                seatPending
                    ? "Your place is reserved against event capacity. Seat selection will be available in a later phase."
                    : null,
                r.RegisteredAtUtc,
                r.CancelledAtUtc,
                ev?.FirstSessionStartUtc,
                ev?.LastSessionEndUtc,
                ev?.Sessions ?? [],
                RegistrationMappingHelpers.MapTicketSummary(r.Ticket));
        }).ToList();

        return (items, null);
    }
}
