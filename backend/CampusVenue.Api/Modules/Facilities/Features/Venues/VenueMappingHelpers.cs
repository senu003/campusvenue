using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Capabilities;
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
            .AsSplitQuery();
    }

    public static VenueDto MapToVenueDto(Venue venue)
    {
        var equipment = venue.Equipments?
            .OrderBy(e => e.EquipmentType?.Name ?? string.Empty)
            .Select(MapToEquipmentDto)
            .ToList() ?? [];

        var accessibility = venue.AccessibilityFeatures?
            .OrderBy(a => a.AccessibilityFeature?.Name ?? string.Empty)
            .Select(MapToAccessibilityDto)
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
            accessibility
        );
    }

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
