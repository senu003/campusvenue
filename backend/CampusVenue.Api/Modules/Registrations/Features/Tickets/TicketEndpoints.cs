using CampusVenue.Api.Modules.Registrations.Services;

namespace CampusVenue.Api.Modules.Registrations.Features.Tickets;

public static class TicketEndpoints
{
    public static IEndpointRouteBuilder MapTicketEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/tickets")
            .RequireAuthorization()
            .WithTags("Digital Tickets");

        group.MapGet("/my", async (
            TicketService ticketService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (RegistrationsAuthorizationService.GetCurrentUserId(httpContext.User) == null)
            {
                return Results.Unauthorized();
            }

            SetNoStoreHeaders(httpContext);
            var items = await ticketService.ListMyTicketsAsync(httpContext.User, cancellationToken);
            return Results.Ok(items);
        })
        .WithName("GetMyTickets")
        .WithSummary("Retrieve all digital tickets issued to the authenticated participant")
        .Produces<IReadOnlyList<TicketSummaryDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized);

        group.MapGet("/{ticketReference}", async (
            string ticketReference,
            TicketService ticketService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            SetNoStoreHeaders(httpContext);
            var result = await ticketService.GetTicketByReferenceAsync(ticketReference, httpContext.User, cancellationToken);
            return result.Status switch
            {
                TicketAccessStatus.Success => Results.Ok(result.Ticket),
                TicketAccessStatus.Unauthorized => Results.Unauthorized(),
                TicketAccessStatus.NotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Ticket Not Found",
                    detail: result.ErrorDetail),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: result.ErrorDetail)
            };
        })
        .WithName("GetTicketByReference")
        .WithSummary("Retrieve an individual digital ticket and protected QR code strictly for its owner")
        .Produces<TicketDetailDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static void SetNoStoreHeaders(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
    }
}
