using CampusVenue.Api.Modules.Events.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace CampusVenue.Api.Modules.Events.Features.Management;

public static class EventManagementEndpoints
{
    public static IEndpointRouteBuilder MapEventManagementEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/events")
            .RequireAuthorization()
            .WithTags("Events Management");

        // 1. List confirmed reservations eligible for event creation
        group.MapGet("/eligible-reservations", async (
            bool? includeAll,
            EventsAuthorizationService eventsAuth,
            EventManagementService eventService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await eventsAuth.CanCreateEventsAsync(httpContext.User))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Only event coordinators or MFA-verified university administrators can access confirmed reservations for event creation.");
            }

            if (includeAll == true && !await eventsAuth.IsUniversityAdminWithMfaAsync(httpContext.User))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Viewing all coordinators' confirmed reservations requires UniversityAdmin role with completed MFA.");
            }

            var items = await eventService.ListEligibleReservationsAsync(
                httpContext.User,
                includeAll == true,
                cancellationToken);

            return Results.Ok(items);
        })
        .WithName("ListEligibleReservationsForEvents")
        .WithSummary("List confirmed reservations owned by the current coordinator (or all for MFA admin)")
        .Produces<IReadOnlyList<EligibleReservationDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden);

        // 2. List managed events for current coordinator (or all for MFA admin)
        group.MapGet("/my", async (
            bool? includeAll,
            string? status,
            EventsAuthorizationService eventsAuth,
            EventManagementService eventService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await eventsAuth.CanCreateEventsAsync(httpContext.User))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Only event coordinators or MFA-verified university administrators can manage events.");
            }

            if (includeAll == true && !await eventsAuth.IsUniversityAdminWithMfaAsync(httpContext.User))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Viewing all coordinators' events requires UniversityAdmin role with completed MFA.");
            }

            var items = await eventService.ListManagedEventsAsync(
                httpContext.User,
                includeAll == true,
                status,
                cancellationToken);

            return Results.Ok(items);
        })
        .WithName("ListMyEvents")
        .WithSummary("List Draft and Published events owned by the coordinator (or all for MFA admin)")
        .Produces<IReadOnlyList<ManagedEventDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden);

        // 3. Get single managed event detail (including Draft events and linked reservation references)
        group.MapGet("/{id:guid}/manage", async (
            Guid id,
            EventManagementService eventService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await eventService.GetManagedEventAsync(id, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Ok(result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("GetManagedEvent")
        .WithSummary("Get full coordinator management details for an event")
        .Produces<ManagedEventDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 4. Create event from confirmed reservation (starts in Draft)
        group.MapPost("/", async (
            CreateEventRequest request,
            EventManagementService eventService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await eventService.CreateEventAsync(request, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Created($"/api/events/{result.Event!.Id}", result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("CreateEvent")
        .WithSummary("Create a new Draft event backed by a confirmed venue reservation")
        .Produces<ManagedEventDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 5. Update event metadata
        group.MapPut("/{id:guid}", async (
            Guid id,
            UpdateEventRequest request,
            EventManagementService eventService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await eventService.UpdateEventAsync(id, request, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Ok(result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("UpdateEvent")
        .WithSummary("Update event title, description, category, and organizing unit")
        .Produces<ManagedEventDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 6. Publish Draft event
        group.MapPost("/{id:guid}/publish", async (
            Guid id,
            EventManagementService eventService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await eventService.PublishEventAsync(id, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Ok(result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("PublishEvent")
        .WithSummary("Publish a Draft event to the public listing and calendar")
        .Produces<ManagedEventDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 7. Unpublish event back to Draft
        group.MapPost("/{id:guid}/unpublish", async (
            Guid id,
            EventManagementService eventService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await eventService.UnpublishEventAsync(id, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Ok(result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("UnpublishEvent")
        .WithSummary("Revert a Published event back to Draft status")
        .Produces<ManagedEventDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 8. Delete Draft event (frees linked confirmed reservations and cleans up banner storage)
        group.MapDelete("/{id:guid}", async (
            Guid id,
            EventManagementService eventService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await eventService.DeleteDraftEventAsync(id, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.NoContent()
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("DeleteDraftEvent")
        .WithSummary("Delete a Draft event and release its attached confirmed reservations")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }
}
