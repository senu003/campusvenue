using CampusVenue.Api.Common;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Facilities.Domain;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Features.Capabilities;

public static class EquipmentCatalogEndpoints
{
    public static IEndpointRouteBuilder MapEquipmentCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/equipment-types")
            .RequireAuthorization();

        group.MapGet("/", async (
            bool? includeInactive,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var query = dbContext.EquipmentTypes
                .Include(e => e.VenueEquipments)
                .AsNoTracking();

            if (includeInactive != true)
            {
                query = query.Where(e => e.IsActive);
            }

            var items = await query
                .OrderBy(e => e.Name)
                .ToListAsync(cancellationToken);

            return Results.Ok(items.Select(MapToDto).ToList());
        })
        .WithName("ListEquipmentTypes")
        .WithSummary("List equipment catalog items")
        .Produces<List<EquipmentTypeDto>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", async (
            Guid id,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var item = await dbContext.EquipmentTypes
                .Include(e => e.VenueEquipments)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

            if (item == null)
            {
                return Results.NotFound(new { message = $"Equipment type with ID '{id}' was not found." });
            }

            return Results.Ok(MapToDto(item));
        })
        .WithName("GetEquipmentTypeById")
        .WithSummary("Get equipment catalog item by ID")
        .Produces<EquipmentTypeDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/", async (
            CreateEquipmentTypeRequest request,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var validationError = CapabilityValidationHelper.ValidateCatalogInputs(
                "Equipment type",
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

            var codeExists = await dbContext.EquipmentTypes
                .AnyAsync(e => e.Code == normalizedCode, cancellationToken);

            if (codeExists)
            {
                return Results.Conflict(new { message = $"An equipment type with code '{normalizedCode}' already exists." });
            }

            var now = DateTime.UtcNow;
            var entity = new EquipmentType
            {
                Id = Guid.NewGuid(),
                Name = trimmedName,
                Code = normalizedCode,
                Description = trimmedDescription,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.EquipmentTypes.Add(entity);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (CapabilityValidationHelper.IsUniqueConstraintViolation(ex))
            {
                return Results.Conflict(new { message = $"An equipment type with code '{normalizedCode}' already exists." });
            }

            return Results.Created($"/api/equipment-types/{entity.Id}", MapToDto(entity));
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("CreateEquipmentType")
        .WithSummary("Create a new equipment catalog item")
        .Produces<EquipmentTypeDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", async (
            Guid id,
            UpdateEquipmentTypeRequest request,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var entity = await dbContext.EquipmentTypes
                .Include(e => e.VenueEquipments)
                .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

            if (entity == null)
            {
                return Results.NotFound(new { message = $"Equipment type with ID '{id}' was not found." });
            }

            var validationError = CapabilityValidationHelper.ValidateCatalogInputs(
                "Equipment type",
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

            var codeExists = await dbContext.EquipmentTypes
                .AnyAsync(e => e.Code == normalizedCode && e.Id != id, cancellationToken);

            if (codeExists)
            {
                return Results.Conflict(new { message = $"An equipment type with code '{normalizedCode}' already exists." });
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
                return Results.Conflict(new { message = $"An equipment type with code '{normalizedCode}' already exists." });
            }

            return Results.Ok(MapToDto(entity));
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("UpdateEquipmentType")
        .WithSummary("Update or activate/deactivate an equipment catalog item")
        .Produces<EquipmentTypeDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", async (
            Guid id,
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var entity = await dbContext.EquipmentTypes
                .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

            if (entity == null)
            {
                return Results.NotFound(new { message = $"Equipment type with ID '{id}' was not found." });
            }

            var isAssigned = await dbContext.VenueEquipments
                .AnyAsync(ve => ve.EquipmentTypeId == id, cancellationToken);

            if (isAssigned)
            {
                return Results.Conflict(new
                {
                    message = $"Equipment type '{entity.Name}' is assigned to one or more venues and cannot be deleted. Deactivate it instead."
                });
            }

            dbContext.EquipmentTypes.Remove(entity);
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.NoContent();
        })
        .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
        .WithName("DeleteEquipmentType")
        .WithSummary("Delete an unassigned equipment catalog item")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static EquipmentTypeDto MapToDto(EquipmentType entity) =>
        new(
            entity.Id,
            entity.Name,
            entity.Code,
            entity.Description,
            entity.IsActive,
            entity.VenueEquipments?.Count ?? 0,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc
        );
}
