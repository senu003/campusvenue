using CampusVenue.Api.Modules.Registrations.Services;

namespace CampusVenue.Api.Modules.Registrations.Features.MyRegistrations;

public static class MyRegistrationsEndpoints
{
    public static IEndpointRouteBuilder MapMyRegistrationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/registrations/my", async (
            string? status,
            MyRegistrationsService myRegistrationsService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (RegistrationsAuthorizationService.GetCurrentUserId(httpContext.User) == null)
            {
                return Results.Unauthorized();
            }

            var (items, validationError) = await myRegistrationsService.ListMineAsync(
                httpContext.User,
                status,
                cancellationToken);

            if (validationError != null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: validationError);
            }

            return Results.Ok(items);
        })
        .RequireAuthorization()
        .WithTags("Registrations")
        .WithName("GetMyRegistrations")
        .WithSummary("Retrieve the authenticated participant's active and historical event registrations")
        .Produces<IReadOnlyList<MyRegistrationDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }
}
