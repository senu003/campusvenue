namespace CampusVenue.Api.Modules.Registrations.Features.Availability;

public static class RegistrationAvailabilityEndpoints
{
    public static IEndpointRouteBuilder MapRegistrationAvailabilityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/events/{eventId:guid}/registration-availability", async (
            Guid eventId,
            RegistrationAvailabilityService availabilityService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await availabilityService.GetAvailabilityAsync(eventId, httpContext.User, cancellationToken);
            return result.Status switch
            {
                AvailabilityAccessStatus.Success => Results.Ok(result.Availability),
                AvailabilityAccessStatus.NotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Event Not Found",
                    detail: result.ErrorDetail),
                AvailabilityAccessStatus.Unauthorized => Results.Unauthorized(),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: result.ErrorDetail)
            };
        })
        .AllowAnonymous()
        .WithTags("Registrations")
        .WithName("GetEventRegistrationAvailability")
        .WithSummary("Retrieve admission mode, registration window status, remaining capacity, and current user registration summary for an event")
        .Produces<EventRegistrationAvailabilityDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }
}
