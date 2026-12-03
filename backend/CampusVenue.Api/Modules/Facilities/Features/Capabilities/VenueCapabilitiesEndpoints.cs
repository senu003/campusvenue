using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Facilities.Services;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Capabilities;

public static class VenueCapabilitiesEndpoints
{
    public static IEndpointRouteBuilder MapVenueCapabilitiesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/venues/{venueId:guid}")
            .RequireAuthorization();

        // 1. Get structured capabilities for a venue
        group.MapGet("/capabilities", async (
            Guid venueId,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            var equipment = await dbContext.VenueEquipments
                .Include(e => e.EquipmentType)
                .Where(e => e.VenueId == venueId)
                .OrderBy(e => e.EquipmentType.Name)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var accessibility = await dbContext.VenueAccessibilityFeatures
                .Include(a => a.AccessibilityFeature)
                .Where(a => a.VenueId == venueId)
                .OrderBy(a => a.AccessibilityFeature.Name)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var dto = new VenueCapabilitiesDto(
                venueId,
                equipment.Select(VenueMappingHelpers.MapToEquipmentDto).ToList(),
                accessibility.Select(VenueMappingHelpers.MapToAccessibilityDto).ToList()
            );

            return Results.Ok(dto);
        })
        .WithName("GetVenueCapabilities")
        .WithSummary("Get structured equipment and accessibility capabilities for a venue")
        .Produces<VenueCapabilitiesDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        // 2. Idempotent atomic replacement of a venue's capabilities
        group.MapPut("/capabilities", async (
            Guid venueId,
            ReplaceVenueCapabilitiesRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            if (request.Equipment == null || request.AccessibilityFeatures == null)
            {
                return Results.BadRequest(new { message = "Equipment and accessibility feature lists must be provided." });
            }

            // Validate incoming equipment items
            var seenEquipmentIds = new HashSet<Guid>();
            foreach (var item in request.Equipment)
            {
                if (item.EquipmentTypeId == Guid.Empty)
                {
                    return Results.BadRequest(new { message = "EquipmentTypeId cannot be empty." });
                }

                if (item.Quantity <= 0)
                {
                    return Results.BadRequest(new { message = "Equipment quantity must be strictly greater than zero." });
                }

                if (!seenEquipmentIds.Add(item.EquipmentTypeId))
                {
                    return Results.BadRequest(new { message = $"Duplicate equipment type ID '{item.EquipmentTypeId}' in request." });
                }

                var notesError = CapabilityValidationHelper.ValidateNotes(item.Notes, out _);
                if (notesError != null)
                {
                    return notesError;
                }
            }

            // Validate incoming accessibility items
            var seenFeatureIds = new HashSet<Guid>();
            foreach (var item in request.AccessibilityFeatures)
            {
                if (item.AccessibilityFeatureId == Guid.Empty)
                {
                    return Results.BadRequest(new { message = "AccessibilityFeatureId cannot be empty." });
                }

                if (!seenFeatureIds.Add(item.AccessibilityFeatureId))
                {
                    return Results.BadRequest(new { message = $"Duplicate accessibility feature ID '{item.AccessibilityFeatureId}' in request." });
                }

                var notesError = CapabilityValidationHelper.ValidateNotes(item.Notes, out _);
                if (notesError != null)
                {
                    return notesError;
                }
            }

            // Verify all referenced catalog items exist and are active
            if (seenEquipmentIds.Count > 0)
            {
                var catalogEquipment = await dbContext.EquipmentTypes
                    .Where(et => seenEquipmentIds.Contains(et.Id))
                    .ToDictionaryAsync(et => et.Id, cancellationToken);

                foreach (var eqId in seenEquipmentIds)
                {
                    if (!catalogEquipment.TryGetValue(eqId, out var eqType))
                    {
                        return Results.BadRequest(new { message = $"Equipment type with ID '{eqId}' was not found." });
                    }

                    if (!eqType.IsActive)
                    {
                        return Results.BadRequest(new { message = $"Equipment type '{eqType.Name}' ({eqType.Code}) is inactive and cannot be assigned." });
                    }
                }
            }

            if (seenFeatureIds.Count > 0)
            {
                var catalogFeatures = await dbContext.AccessibilityFeatures
                    .Where(af => seenFeatureIds.Contains(af.Id))
                    .ToDictionaryAsync(af => af.Id, cancellationToken);

                foreach (var featId in seenFeatureIds)
                {
                    if (!catalogFeatures.TryGetValue(featId, out var feature))
                    {
                        return Results.BadRequest(new { message = $"Accessibility feature with ID '{featId}' was not found." });
                    }

                    if (!feature.IsActive)
                    {
                        return Results.BadRequest(new { message = $"Accessibility feature '{feature.Name}' ({feature.Code}) is inactive and cannot be assigned." });
                    }
                }
            }

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                var now = DateTime.UtcNow;
                var existingEquipments = await dbContext.VenueEquipments
                    .Where(ve => ve.VenueId == venueId)
                    .ToListAsync(cancellationToken);

                var incomingEquipmentMap = request.Equipment.ToDictionary(e => e.EquipmentTypeId);
                var existingEquipmentMap = existingEquipments.ToDictionary(e => e.EquipmentTypeId);

                var changed = false;

                // Remove deleted equipment assignments
                foreach (var existing in existingEquipments)
                {
                    if (!incomingEquipmentMap.ContainsKey(existing.EquipmentTypeId))
                    {
                        dbContext.VenueEquipments.Remove(existing);
                        changed = true;
                    }
                }

                // Update or insert equipment assignments
                foreach (var item in request.Equipment)
                {
                    var trimmedNotes = string.IsNullOrWhiteSpace(item.Notes) ? null : item.Notes.Trim();
                    if (existingEquipmentMap.TryGetValue(item.EquipmentTypeId, out var existing))
                    {
                        if (existing.Quantity != item.Quantity || existing.Notes != trimmedNotes)
                        {
                            existing.Quantity = item.Quantity;
                            existing.Notes = trimmedNotes;
                            existing.UpdatedAtUtc = now;
                            changed = true;
                        }
                    }
                    else
                    {
                        dbContext.VenueEquipments.Add(new VenueEquipment
                        {
                            Id = Guid.NewGuid(),
                            VenueId = venueId,
                            EquipmentTypeId = item.EquipmentTypeId,
                            Quantity = item.Quantity,
                            Notes = trimmedNotes,
                            AssignedAtUtc = now,
                            UpdatedAtUtc = now
                        });
                        changed = true;
                    }
                }

                var existingFeatures = await dbContext.VenueAccessibilityFeatures
                    .Where(va => va.VenueId == venueId)
                    .ToListAsync(cancellationToken);

                var incomingFeatureMap = request.AccessibilityFeatures.ToDictionary(a => a.AccessibilityFeatureId);
                var existingFeatureMap = existingFeatures.ToDictionary(a => a.AccessibilityFeatureId);

                // Remove deleted accessibility assignments
                foreach (var existing in existingFeatures)
                {
                    if (!incomingFeatureMap.ContainsKey(existing.AccessibilityFeatureId))
                    {
                        dbContext.VenueAccessibilityFeatures.Remove(existing);
                        changed = true;
                    }
                }

                // Update or insert accessibility assignments
                foreach (var item in request.AccessibilityFeatures)
                {
                    var trimmedNotes = string.IsNullOrWhiteSpace(item.Notes) ? null : item.Notes.Trim();
                    if (existingFeatureMap.TryGetValue(item.AccessibilityFeatureId, out var existing))
                    {
                        if (existing.Notes != trimmedNotes)
                        {
                            existing.Notes = trimmedNotes;
                            existing.UpdatedAtUtc = now;
                            changed = true;
                        }
                    }
                    else
                    {
                        dbContext.VenueAccessibilityFeatures.Add(new VenueAccessibilityFeature
                        {
                            Id = Guid.NewGuid(),
                            VenueId = venueId,
                            AccessibilityFeatureId = item.AccessibilityFeatureId,
                            Notes = trimmedNotes,
                            AssignedAtUtc = now,
                            UpdatedAtUtc = now
                        });
                        changed = true;
                    }
                }

                if (changed)
                {
                    venue.UpdatedAtUtc = now;
                }

                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });

            var updatedVenue = await dbContext.Venues
                .IncludeDetails()
                .AsNoTracking()
                .FirstAsync(v => v.Id == venueId, cancellationToken);

            return Results.Ok(VenueMappingHelpers.MapToVenueDto(updatedVenue));
        })
        .WithName("ReplaceVenueCapabilities")
        .WithSummary("Atomically replace structured equipment and accessibility capabilities for a venue")
        .Produces<VenueDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 3. Assign equipment item to a venue
        group.MapPost("/equipment", async (
            Guid venueId,
            AssignVenueEquipmentRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            if (request.EquipmentTypeId == Guid.Empty)
            {
                return Results.BadRequest(new { message = "EquipmentTypeId cannot be empty." });
            }

            if (request.Quantity <= 0)
            {
                return Results.BadRequest(new { message = "Equipment quantity must be strictly greater than zero." });
            }

            var notesError = CapabilityValidationHelper.ValidateNotes(request.Notes, out var trimmedNotes);
            if (notesError != null)
            {
                return notesError;
            }

            var equipmentType = await dbContext.EquipmentTypes
                .AsNoTracking()
                .FirstOrDefaultAsync(et => et.Id == request.EquipmentTypeId, cancellationToken);

            if (equipmentType == null)
            {
                return Results.BadRequest(new { message = $"Equipment type with ID '{request.EquipmentTypeId}' was not found." });
            }

            if (!equipmentType.IsActive)
            {
                return Results.BadRequest(new { message = $"Equipment type '{equipmentType.Name}' ({equipmentType.Code}) is inactive and cannot be assigned." });
            }

            var duplicateExists = await dbContext.VenueEquipments
                .AnyAsync(ve => ve.VenueId == venueId && ve.EquipmentTypeId == request.EquipmentTypeId, cancellationToken);

            if (duplicateExists)
            {
                return Results.Conflict(new { message = $"Equipment type '{equipmentType.Name}' is already assigned to this venue." });
            }

            var now = DateTime.UtcNow;
            var assignment = new VenueEquipment
            {
                Id = Guid.NewGuid(),
                VenueId = venueId,
                EquipmentTypeId = request.EquipmentTypeId,
                Quantity = request.Quantity,
                Notes = trimmedNotes,
                AssignedAtUtc = now,
                UpdatedAtUtc = now
            };

            venue.UpdatedAtUtc = now;
            dbContext.VenueEquipments.Add(assignment);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (CapabilityValidationHelper.IsUniqueConstraintViolation(ex))
            {
                return Results.Conflict(new { message = $"Equipment type '{equipmentType.Name}' is already assigned to this venue." });
            }

            assignment.EquipmentType = equipmentType;
            var dto = VenueMappingHelpers.MapToEquipmentDto(assignment);

            return Results.Created($"/api/venues/{venueId}/equipment/{request.EquipmentTypeId}", dto);
        })
        .WithName("AssignVenueEquipment")
        .WithSummary("Assign an equipment item with a positive quantity to a venue")
        .Produces<VenueEquipmentDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 4. Update assigned equipment quantity/notes
        group.MapPut("/equipment/{equipmentTypeId:guid}", async (
            Guid venueId,
            Guid equipmentTypeId,
            UpdateVenueEquipmentRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            if (request.Quantity <= 0)
            {
                return Results.BadRequest(new { message = "Equipment quantity must be strictly greater than zero." });
            }

            var notesError = CapabilityValidationHelper.ValidateNotes(request.Notes, out var trimmedNotes);
            if (notesError != null)
            {
                return notesError;
            }

            var assignment = await dbContext.VenueEquipments
                .Include(ve => ve.EquipmentType)
                .FirstOrDefaultAsync(ve => ve.VenueId == venueId && ve.EquipmentTypeId == equipmentTypeId, cancellationToken);

            if (assignment == null)
            {
                return Results.NotFound(new { message = "Venue equipment assignment not found." });
            }

            var now = DateTime.UtcNow;
            assignment.Quantity = request.Quantity;
            assignment.Notes = trimmedNotes;
            assignment.UpdatedAtUtc = now;
            venue.UpdatedAtUtc = now;

            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.Ok(VenueMappingHelpers.MapToEquipmentDto(assignment));
        })
        .WithName("UpdateVenueEquipment")
        .WithSummary("Update equipment quantity or notes for a venue")
        .Produces<VenueEquipmentDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 5. Remove equipment assignment from a venue
        group.MapDelete("/equipment/{equipmentTypeId:guid}", async (
            Guid venueId,
            Guid equipmentTypeId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            var assignment = await dbContext.VenueEquipments
                .FirstOrDefaultAsync(ve => ve.VenueId == venueId && ve.EquipmentTypeId == equipmentTypeId, cancellationToken);

            if (assignment == null)
            {
                return Results.NotFound(new { message = "Venue equipment assignment not found." });
            }

            venue.UpdatedAtUtc = DateTime.UtcNow;
            dbContext.VenueEquipments.Remove(assignment);
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.NoContent();
        })
        .WithName("RemoveVenueEquipment")
        .WithSummary("Remove an equipment assignment from a venue")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 6. Assign accessibility feature to a venue
        group.MapPost("/accessibility-features", async (
            Guid venueId,
            AssignVenueAccessibilityFeatureRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            if (request.AccessibilityFeatureId == Guid.Empty)
            {
                return Results.BadRequest(new { message = "AccessibilityFeatureId cannot be empty." });
            }

            var notesError = CapabilityValidationHelper.ValidateNotes(request.Notes, out var trimmedNotes);
            if (notesError != null)
            {
                return notesError;
            }

            var feature = await dbContext.AccessibilityFeatures
                .AsNoTracking()
                .FirstOrDefaultAsync(af => af.Id == request.AccessibilityFeatureId, cancellationToken);

            if (feature == null)
            {
                return Results.BadRequest(new { message = $"Accessibility feature with ID '{request.AccessibilityFeatureId}' was not found." });
            }

            if (!feature.IsActive)
            {
                return Results.BadRequest(new { message = $"Accessibility feature '{feature.Name}' ({feature.Code}) is inactive and cannot be assigned." });
            }

            var duplicateExists = await dbContext.VenueAccessibilityFeatures
                .AnyAsync(va => va.VenueId == venueId && va.AccessibilityFeatureId == request.AccessibilityFeatureId, cancellationToken);

            if (duplicateExists)
            {
                return Results.Conflict(new { message = $"Accessibility feature '{feature.Name}' is already assigned to this venue." });
            }

            var now = DateTime.UtcNow;
            var assignment = new VenueAccessibilityFeature
            {
                Id = Guid.NewGuid(),
                VenueId = venueId,
                AccessibilityFeatureId = request.AccessibilityFeatureId,
                Notes = trimmedNotes,
                AssignedAtUtc = now,
                UpdatedAtUtc = now
            };

            venue.UpdatedAtUtc = now;
            dbContext.VenueAccessibilityFeatures.Add(assignment);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (CapabilityValidationHelper.IsUniqueConstraintViolation(ex))
            {
                return Results.Conflict(new { message = $"Accessibility feature '{feature.Name}' is already assigned to this venue." });
            }

            assignment.AccessibilityFeature = feature;
            var dto = VenueMappingHelpers.MapToAccessibilityDto(assignment);

            return Results.Created($"/api/venues/{venueId}/accessibility-features/{request.AccessibilityFeatureId}", dto);
        })
        .WithName("AssignVenueAccessibilityFeature")
        .WithSummary("Assign an accessibility feature to a venue")
        .Produces<VenueAccessibilityFeatureDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 7. Remove accessibility feature assignment from a venue
        group.MapDelete("/accessibility-features/{accessibilityFeatureId:guid}", async (
            Guid venueId,
            Guid accessibilityFeatureId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues.FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);
            if (venue == null)
            {
                return Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return CapabilityValidationHelper.ForbiddenVenueCapabilitiesResult();
            }

            var assignment = await dbContext.VenueAccessibilityFeatures
                .FirstOrDefaultAsync(va => va.VenueId == venueId && va.AccessibilityFeatureId == accessibilityFeatureId, cancellationToken);

            if (assignment == null)
            {
                return Results.NotFound(new { message = "Venue accessibility feature assignment not found." });
            }

            venue.UpdatedAtUtc = DateTime.UtcNow;
            dbContext.VenueAccessibilityFeatures.Remove(assignment);
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.NoContent();
        })
        .WithName("RemoveVenueAccessibilityFeature")
        .WithSummary("Remove an accessibility feature assignment from a venue")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }
}
