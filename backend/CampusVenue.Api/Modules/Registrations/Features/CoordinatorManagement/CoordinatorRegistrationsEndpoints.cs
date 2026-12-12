namespace CampusVenue.Api.Modules.Registrations.Features.CoordinatorManagement;

public static class CoordinatorRegistrationsEndpoints
{
    public static IEndpointRouteBuilder MapCoordinatorRegistrationsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/events/{eventId:guid}/registrations")
            .RequireAuthorization()
            .WithTags("Coordinator Registrations");

        group.MapGet("/summary", async (
            Guid eventId,
            CoordinatorRegistrationsService coordinatorService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await coordinatorService.GetSummaryAsync(eventId, httpContext.User, cancellationToken);
            return result.Status switch
            {
                CoordinatorQueryStatus.Success => Results.Ok(result.Summary),
                CoordinatorQueryStatus.Unauthorized => Results.Unauthorized(),
                CoordinatorQueryStatus.NotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Event Not Found",
                    detail: result.ErrorDetail),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: result.ErrorDetail)
            };
        })
        .WithName("GetEventRegistrationSummary")
        .WithSummary("Retrieve registration counts and capacity summary for an authorized event coordinator or MFA admin")
        .Produces<EventRegistrationSummaryDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/", async (
            Guid eventId,
            string? status,
            string? search,
            int? page,
            int? pageSize,
            CoordinatorRegistrationsService coordinatorService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await coordinatorService.GetAttendeesAsync(
                eventId,
                status,
                search,
                page ?? 1,
                pageSize ?? 25,
                httpContext.User,
                cancellationToken);

            return result.Status switch
            {
                CoordinatorQueryStatus.Success => Results.Ok(result.Response),
                CoordinatorQueryStatus.Unauthorized => Results.Unauthorized(),
                CoordinatorQueryStatus.NotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Event Not Found",
                    detail: result.ErrorDetail),
                CoordinatorQueryStatus.ValidationError => Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: result.ErrorDetail),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: result.ErrorDetail)
            };
        })
        .WithName("GetEventAttendees")
        .WithSummary("Retrieve paginated attendee list for an authorized event coordinator or MFA admin")
        .Produces<EventAttendeesResponse>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }
}
