using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace CampusVenue.Api.Modules.Registrations.Features.Register;

public static class RegisterForEventEndpoints
{
    public static IEndpointRouteBuilder MapRegisterForEventEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/events/{eventId:guid}/registrations", async (
            Guid eventId,
            RegisterForEventService registerService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await RegistrationsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return RegistrationsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await registerService.RegisterAsync(eventId, httpContext.User, cancellationToken);
            return result.Status == RegistrationOperationStatus.Success
                ? Results.Created($"/api/registrations/{result.Registration!.Id}", result.Registration)
                : RegisterForEventService.ToErrorResult(result);
        })
        .RequireAuthorization()
        .WithTags("Registrations")
        .WithName("RegisterForEvent")
        .WithSummary("Register the authenticated user for a published GeneralAdmission or AssignedSeating event")
        .Produces<RegistrationDetailDto>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }
}
