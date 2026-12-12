using CampusVenue.Api.Modules.Registrations.Features.Register;
using CampusVenue.Api.Modules.Registrations.Services;
using Microsoft.AspNetCore.Antiforgery;

namespace CampusVenue.Api.Modules.Registrations.Features.Cancel;

public static class CancelRegistrationEndpoints
{
    public static IEndpointRouteBuilder MapCancelRegistrationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/registrations/{registrationId:guid}/cancel", async (
            Guid registrationId,
            CancelRegistrationService cancelService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await RegistrationsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return RegistrationsAuthorizationService.AntiforgeryFailedResult();
            }

            var result = await cancelService.CancelAsync(registrationId, httpContext.User, cancellationToken);
            return result.Status == RegistrationOperationStatus.Success
                ? Results.Ok(result.Registration)
                : RegisterForEventService.ToErrorResult(result);
        })
        .RequireAuthorization()
        .WithTags("Registrations")
        .WithName("CancelRegistration")
        .WithSummary("Cancel an active registration, revoke any issued digital ticket, and release capacity")
        .Produces<RegistrationDetailDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict);

        return app;
    }
}
