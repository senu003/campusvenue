using CampusVenue.Api.Common;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Capabilities;

public static class AccessibilityCatalogEndpoints
{
    public static IEndpointRouteBuilder MapAccessibilityCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/accessibility-features")
            .RequireAuthorization();

        group.MapGet("/", async (
            bool? includeInactive,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var query = dbContext.AccessibilityFeatures
                .Include(a => a.VenueAccessibilityFeatures)
                .AsNoTracking();

            if (includeInactive != true)
            {
                query = query.Where(a => a.IsActive);
            }

            var items = await query
                .OrderBy(a => a.Name)
                .ToListAsync(cancellationToken);

            return Results.Ok(items.Select(MapToDto).ToList());
        })
        .WithName("ListAccessibilityFeatures")
        .WithSummary("List accessibility catalog features")
        .Produces<List<AccessibilityFeatureDto>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", async (
            Guid id,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var item = await dbContext.AccessibilityFeatures
                .Include(a => a.VenueAccessibilityFeatures)
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

            if (item == null)
            {
                return Results.NotFound(new { message = $"Accessibility feature with ID '{id}' was not found." });
            }

            return Results.Ok(MapToDto(item));
        })
        .WithName("GetAccessibilityFeatureById")
        .WithSummary("Get accessibility catalog feature by ID")
        .Produces<AccessibilityFeatureDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/", async (
            CreateAccessibilityFeatureRequest request,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var validationError = CapabilityValidationHelper.ValidateCatalogInputs(
                "Accessibility feature",
                request.Name,
                request.Code,
                request.Description,
                out var trimmedName,
                out var normalizedCode,
                out var trimmedDescription);

            if (validationError != null)
            {
                return validationError;
            }

            var codeExists = await dbContext.AccessibilityFeatures
                .AnyAsync(a => a.Code == normalizedCode, cancellationToken);

            if (codeExists)
            {
                return Results.Conflict(new { message = $"An accessibility feature with code '{normalizedCode}' already exists." });
            }

            var now = DateTime.UtcNow;
            var entity = new AccessibilityFeature
            {
                Id = Guid.NewGuid(),
                Name = trimmedName,
                Code = normalizedCode,
                Description = trimmedDescription,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.AccessibilityFeatures.Add(entity);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (CapabilityValidationHelper.IsUniqueConstraintViolation(ex))
            {
                return Results.Conflict(new { message = $"An accessibility feature with code '{normalizedCode}' already exists." });
            }

            return Results.Created($"/api/accessibility-features/{entity.Id}", MapToDto(entity));
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("CreateAccessibilityFeature")
        .WithSummary("Create a new accessibility catalog feature")
        .Produces<AccessibilityFeatureDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", async (
            Guid id,
            UpdateAccessibilityFeatureRequest request,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var entity = await dbContext.AccessibilityFeatures
                .Include(a => a.VenueAccessibilityFeatures)
                .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

            if (entity == null)
            {
                return Results.NotFound(new { message = $"Accessibility feature with ID '{id}' was not found." });
            }

            var validationError = CapabilityValidationHelper.ValidateCatalogInputs(
                "Accessibility feature",
                request.Name,
                request.Code,
                request.Description,
                out var trimmedName,
                out var normalizedCode,
                out var trimmedDescription);

            if (validationError != null)
            {
                return validationError;
            }

            var codeExists = await dbContext.AccessibilityFeatures
                .AnyAsync(a => a.Code == normalizedCode && a.Id != id, cancellationToken);

            if (codeExists)
            {
                return Results.Conflict(new { message = $"An accessibility feature with code '{normalizedCode}' already exists." });
            }

            entity.Name = trimmedName;
            entity.Code = normalizedCode;
            entity.Description = trimmedDescription;
            entity.IsActive = request.IsActive;
            entity.UpdatedAtUtc = DateTime.UtcNow;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (CapabilityValidationHelper.IsUniqueConstraintViolation(ex))
            {
                return Results.Conflict(new { message = $"An accessibility feature with code '{normalizedCode}' already exists." });
            }

            return Results.Ok(MapToDto(entity));
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("UpdateAccessibilityFeature")
        .WithSummary("Update or activate/deactivate an accessibility catalog feature")
        .Produces<AccessibilityFeatureDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", async (
            Guid id,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var entity = await dbContext.AccessibilityFeatures
                .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

            if (entity == null)
            {
                return Results.NotFound(new { message = $"Accessibility feature with ID '{id}' was not found." });
            }

            var isAssigned = await dbContext.VenueAccessibilityFeatures
                .AnyAsync(va => va.AccessibilityFeatureId == id, cancellationToken);

            if (isAssigned)
            {
                return Results.Conflict(new
                {
                    message = $"Accessibility feature '{entity.Name}' is assigned to one or more venues and cannot be deleted. Deactivate it instead."
                });
            }

            dbContext.AccessibilityFeatures.Remove(entity);
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.NoContent();
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("DeleteAccessibilityFeature")
        .WithSummary("Delete an unassigned accessibility catalog feature")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static AccessibilityFeatureDto MapToDto(AccessibilityFeature entity) =>
        new(
            entity.Id,
            entity.Name,
            entity.Code,
            entity.Description,
            entity.IsActive,
            entity.VenueAccessibilityFeatures?.Count ?? 0,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc
        );
}
