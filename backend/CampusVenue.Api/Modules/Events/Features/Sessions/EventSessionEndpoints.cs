using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace CampusVenue.Api.Modules.Events.Features.Sessions;

public static class EventSessionEndpoints
{
    public static IEndpointRouteBuilder MapEventSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/events/{eventId:guid}")
            .RequireAuthorization()
            .WithTags("Event Sessions");

        // 1. Add a scheduled session to an event
        group.MapPost("/sessions", async (
            Guid eventId,
            AddEventSessionRequest request,
            EventSessionService sessionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await sessionService.AddSessionAsync(eventId, request, httpContext.User, cancellationToken);
            if (result.Status != EventOperationStatus.Success)
            {
                return EventManagementService.ToErrorResult(result);
            }

            var createdSession = result.Event!.Sessions
                .OrderByDescending(s => s.CreatedAtUtc)
                .FirstOrDefault();

            var location = createdSession != null
                ? $"/api/events/{eventId}/sessions/{createdSession.Id}"
                : $"/api/events/{eventId}";

            return Results.Created(location, result.Event);
        })
        .WithName("AddEventSession")
        .WithSummary("Add a session to an event backed by an owned confirmed reservation")
        .Produces<ManagedEventDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 2. Update an existing session
        group.MapPut("/sessions/{sessionId:guid}", async (
            Guid eventId,
            Guid sessionId,
            UpdateEventSessionRequest request,
            EventSessionService sessionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await sessionService.UpdateSessionAsync(eventId, sessionId, request, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.Ok(result.Event)
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("UpdateEventSession")
        .WithSummary("Update an event session's schedule or details")
        .Produces<ManagedEventDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 3. Delete a session
        group.MapDelete("/sessions/{sessionId:guid}", async (
            Guid eventId,
            Guid sessionId,
            EventSessionService sessionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await sessionService.DeleteSessionAsync(eventId, sessionId, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.NoContent()
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("DeleteEventSession")
        .WithSummary("Remove a session from an event")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        // 4. Detach an unused secondary confirmed reservation from an event
        group.MapDelete("/reservations/{confirmedReservationId:guid}", async (
            Guid eventId,
            Guid confirmedReservationId,
            EventSessionService sessionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await sessionService.DetachReservationAsync(eventId, confirmedReservationId, httpContext.User, cancellationToken);
            return result.Status == EventOperationStatus.Success
                ? Results.NoContent()
                : EventManagementService.ToErrorResult(result);
        })
        .WithName("DetachEventReservation")
        .WithSummary("Detach an unused secondary confirmed reservation from an event")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }
}
