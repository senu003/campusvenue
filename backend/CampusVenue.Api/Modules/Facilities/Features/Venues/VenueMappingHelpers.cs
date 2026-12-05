using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Capabilities;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Venues;

internal static class VenueMappingHelpers
{
    public static IQueryable<Venue> IncludeDetails(this IQueryable<Venue> query)
    {
        return query
            .Include(v => v.Building)
            .Include(v => v.Managers)
                .ThenInclude(m => m.User)
            .Include(v => v.Equipments)
                .ThenInclude(e => e.EquipmentType)
            .Include(v => v.AccessibilityFeatures)
                .ThenInclude(a => a.AccessibilityFeature)
            .Include(v => v.Media)
            .AsSplitQuery();
    }

    public static VenueDto MapToVenueDto(Venue venue) =>
        MapToVenueDto(venue, includeUnpublishedMedia: false);

    public static VenueDto MapToVenueDto(Venue venue, bool includeUnpublishedMedia)
    {
        var equipment = venue.Equipments?
            .OrderBy(e => e.EquipmentType?.Name ?? string.Empty)
            .Select(MapToEquipmentDto)
            .ToList() ?? [];

        var accessibility = venue.AccessibilityFeatures?
            .OrderBy(a => a.AccessibilityFeature?.Name ?? string.Empty)
            .Select(MapToAccessibilityDto)
            .ToList() ?? [];

        var media = venue.Media?
            .Where(m => includeUnpublishedMedia || string.Equals(m.PublicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal))
            .OrderBy(m => m.SortOrder)
            .Select(MapToMediaDto)
            .ToList() ?? [];

        return new VenueDto(
            venue.Id,
            venue.Name,
            venue.Code,
            venue.Type,
            venue.ManagingUnit,
            venue.Capacity,
            venue.OperatingHoursStart.ToString("HH:mm"),
            venue.OperatingHoursEnd.ToString("HH:mm"),
            venue.MinNoticeHours,
            venue.DefaultSetupMinutes,
            venue.DefaultCleanupMinutes,
            venue.MaxBookingHours,
            venue.RequiresEventApproval,
            venue.GeneralRules,
            venue.IsActive,
            venue.CreatedAtUtc,
            venue.UpdatedAtUtc,
            venue.Managers?.Select(m => new VenueManagerDto(
                m.UserId,
                m.User?.Email ?? string.Empty,
                m.User?.UserName,
                m.AssignedAtUtc
            )).ToList() ?? [],
            venue.BuildingId,
            venue.Building?.Name,
            venue.Building?.Code,
            equipment,
            accessibility,
            media
        );
    }

    public static VenueMediaDto MapToMediaDto(VenueMedia media) =>
        new(
            media.Id,
            media.VenueId,
            media.OriginalFileName,
            media.ContentType,
            media.SizeBytes,
            media.Width,
            media.Height,
            media.SortOrder,
            media.IsCover,
            media.Caption,
            media.AltText,
            media.Category,
            media.PublicationStatus,
            media.UploadedAtUtc,
            media.UpdatedAtUtc,
            $"/api/venues/{media.VenueId}/media/{media.Id}/content"
        );

    public static VenueEquipmentDto MapToEquipmentDto(VenueEquipment item) =>
        new(
            item.Id,
            item.EquipmentTypeId,
            item.EquipmentType?.Name ?? string.Empty,
            item.EquipmentType?.Code ?? string.Empty,
            item.EquipmentType?.Description,
            item.EquipmentType?.IsActive ?? true,
            item.Quantity,
            item.Notes,
            item.AssignedAtUtc,
            item.UpdatedAtUtc
        );

    public static VenueAccessibilityFeatureDto MapToAccessibilityDto(VenueAccessibilityFeature item) =>
        new(
            item.Id,
            item.AccessibilityFeatureId,
            item.AccessibilityFeature?.Name ?? string.Empty,
            item.AccessibilityFeature?.Code ?? string.Empty,
            item.AccessibilityFeature?.Description,
            item.AccessibilityFeature?.IsActive ?? true,
            item.Notes,
            item.AssignedAtUtc,
            item.UpdatedAtUtc
        );
}
