using System.Security.Claims;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Facilities.Services;
using CampusVenue.Api.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Recommendations;

public sealed record RecommendationServiceResult(
    RecommendVenuesResponse? Response = null,
    string? ValidationError = null
);

public class VenueRecommendationService(
    CampusVenueDbContext dbContext,
    AvailabilityService availabilityService,
    FacilitiesAuthorizationService facilitiesAuth)
{
    private const int MaxBufferMinutes = 480;
    private const int MaxPreferredVenueTypeLength = 50;

    public async Task<RecommendationServiceResult> RecommendAsync(
        RecommendVenuesRequest request,
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(user);

        var eventStartUtc = NormalizeUtc(request.EventStartUtc);
        var eventEndUtc = NormalizeUtc(request.EventEndUtc);

        if (eventEndUtc <= eventStartUtc)
        {
            return new RecommendationServiceResult(ValidationError: "Event end time must be strictly after event start time.");
        }

        if (request.ExpectedAttendance <= 0)
        {
            return new RecommendationServiceResult(ValidationError: "Expected attendance must be greater than zero.");
        }

        if (request.SetupMinutes is < 0 or > MaxBufferMinutes)
        {
            return new RecommendationServiceResult(ValidationError: $"Setup buffer minutes must be between 0 and {MaxBufferMinutes}.");
        }

        if (request.CleanupMinutes is < 0 or > MaxBufferMinutes)
        {
            return new RecommendationServiceResult(ValidationError: $"Cleanup buffer minutes must be between 0 and {MaxBufferMinutes}.");
        }

        if (request.MaxResults is <= 0)
        {
            return new RecommendationServiceResult(ValidationError: "MaxResults must be greater than zero when specified.");
        }

        string? trimmedPreferredType = null;
        if (!string.IsNullOrWhiteSpace(request.PreferredVenueType))
        {
            trimmedPreferredType = request.PreferredVenueType.Trim();
            if (trimmedPreferredType.Length > MaxPreferredVenueTypeLength)
            {
                return new RecommendationServiceResult(ValidationError: $"Preferred venue type cannot exceed {MaxPreferredVenueTypeLength} characters.");
            }
        }

        if (request.PreferredBuildingId.HasValue)
        {
            if (request.PreferredBuildingId.Value == Guid.Empty)
            {
                return new RecommendationServiceResult(ValidationError: "PreferredBuildingId cannot be empty.");
            }

            var buildingExists = await dbContext.Buildings
                .AsNoTracking()
                .AnyAsync(b => b.Id == request.PreferredBuildingId.Value, cancellationToken);

            if (!buildingExists)
            {
                return new RecommendationServiceResult(ValidationError: $"Preferred building with ID '{request.PreferredBuildingId.Value}' was not found.");
            }
        }

        // Validate and resolve required equipment items
        var resolvedEquipment = new List<ResolvedEquipmentRequirement>();
        var requestedEquipmentItems = request.RequiredEquipment ?? [];
        if (requestedEquipmentItems.Count > 0)
        {
            var seenEquipmentIds = new HashSet<Guid>();
            foreach (var item in requestedEquipmentItems)
            {
                if (item.EquipmentTypeId == Guid.Empty)
                {
                    return new RecommendationServiceResult(ValidationError: "EquipmentTypeId cannot be empty.");
                }

                if (item.MinQuantity <= 0)
                {
                    return new RecommendationServiceResult(ValidationError: "Required equipment minimum quantity must be greater than zero.");
                }

                if (!seenEquipmentIds.Add(item.EquipmentTypeId))
                {
                    return new RecommendationServiceResult(ValidationError: $"Duplicate equipment type ID '{item.EquipmentTypeId}' in request.");
                }
            }

            var catalogEquipment = await dbContext.EquipmentTypes
                .AsNoTracking()
                .Where(et => seenEquipmentIds.Contains(et.Id))
                .ToDictionaryAsync(et => et.Id, cancellationToken);

            foreach (var item in requestedEquipmentItems)
            {
                if (!catalogEquipment.TryGetValue(item.EquipmentTypeId, out var eqType))
                {
                    return new RecommendationServiceResult(ValidationError: $"Equipment type with ID '{item.EquipmentTypeId}' was not found.");
                }

                if (!eqType.IsActive)
                {
                    return new RecommendationServiceResult(ValidationError: $"Equipment type '{eqType.Name}' ({eqType.Code}) is inactive and cannot be requested.");
                }

                resolvedEquipment.Add(new ResolvedEquipmentRequirement(
                    eqType.Id,
                    eqType.Name,
                    eqType.Code,
                    item.MinQuantity
                ));
            }
        }

        // Validate and resolve required accessibility features
        var resolvedAccessibility = new List<ResolvedAccessibilityRequirement>();
        var requestedAccIds = request.RequiredAccessibilityFeatureIds ?? [];
        if (requestedAccIds.Count > 0)
        {
            var seenFeatureIds = new HashSet<Guid>();
            foreach (var featId in requestedAccIds)
            {
                if (featId == Guid.Empty)
                {
                    return new RecommendationServiceResult(ValidationError: "AccessibilityFeatureId cannot be empty.");
                }

                if (!seenFeatureIds.Add(featId))
                {
                    return new RecommendationServiceResult(ValidationError: $"Duplicate accessibility feature ID '{featId}' in request.");
                }
            }

            var catalogFeatures = await dbContext.AccessibilityFeatures
                .AsNoTracking()
                .Where(af => seenFeatureIds.Contains(af.Id))
                .ToDictionaryAsync(af => af.Id, cancellationToken);

            foreach (var featId in requestedAccIds)
            {
                if (!catalogFeatures.TryGetValue(featId, out var feature))
                {
                    return new RecommendationServiceResult(ValidationError: $"Accessibility feature with ID '{featId}' was not found.");
                }

                if (!feature.IsActive)
                {
                    return new RecommendationServiceResult(ValidationError: $"Accessibility feature '{feature.Name}' ({feature.Code}) is inactive and cannot be requested.");
                }

                resolvedAccessibility.Add(new ResolvedAccessibilityRequirement(
                    feature.Id,
                    feature.Name,
                    feature.Code
                ));
            }
        }

        // Reuse FacilitiesAuthorizationService for media Draft isolation and user context
        var isMfaAdmin = await facilitiesAuth.IsUniversityAdminWithMfaAsync(user);
        var currentUserId = FacilitiesAuthorizationService.GetCurrentUserId(user);
        var isFacilityAdmin = user.IsInRole(CampusRoles.FacilityAdmin);
        var canUserSubmitBookingRequest =
            user.IsInRole(CampusRoles.EventCoordinator) ||
            user.IsInRole(CampusRoles.UniversityAdmin);

        // Evaluate active venues only (inactive venues are never open for booking)
        var venues = await dbContext.Venues
            .IncludeDetails()
            .Where(v => v.IsActive)
            .OrderBy(v => v.Name)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var availRequest = new CheckAvailabilityRequest(
            eventStartUtc,
            eventEndUtc,
            request.SetupMinutes,
            request.CleanupMinutes
        );

        var candidates = new List<RecommendationCandidate>(venues.Count);
        foreach (var venue in venues)
        {
            // Reuse AvailabilityService sequentially on the scoped DbContext (zero duplicated interval math)
            var availability = await availabilityService.CheckAvailabilityAsync(
                venue,
                availRequest,
                dbContext,
                cancellationToken
            );

            var canManageVenue = isMfaAdmin || (
                isFacilityAdmin &&
                currentUserId.HasValue &&
                venue.Managers.Any(m => m.UserId == currentUserId.Value));

            var venueDto = VenueMappingHelpers.MapToVenueDto(venue, includeUnpublishedMedia: canManageVenue);

            candidates.Add(new RecommendationCandidate(
                venue,
                availability,
                venueDto,
                canUserSubmitBookingRequest
            ));
        }

        var criteria = new RecommendationCriteria(
            eventStartUtc,
            eventEndUtc,
            request.ExpectedAttendance,
            request.SetupMinutes,
            request.CleanupMinutes,
            resolvedEquipment
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Code, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            resolvedAccessibility
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            request.PreferredBuildingId,
            trimmedPreferredType,
            request.IncludeRejected,
            request.MaxResults
        );

        var response = VenueRecommendationScorer.Recommend(candidates, criteria);
        return new RecommendationServiceResult(Response: response);
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
