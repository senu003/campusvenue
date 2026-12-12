namespace CampusVenue.Api.Modules.Events.Features.PublicCatalog;

public static class PublicEventsEndpoints
{
    public static IEndpointRouteBuilder MapPublicEventsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/events")
            .AllowAnonymous()
            .WithTags("Public Events & Calendar");

        // 1. Paginated public listing of Published events
        group.MapGet("/", async (
            string? search,
            string? category,
            Guid? venueId,
            Guid? buildingId,
            DateTime? fromUtc,
            DateTime? toUtc,
            bool? upcomingOnly,
            int? page,
            int? pageSize,
            PublicEventsService publicService,
            CancellationToken cancellationToken) =>
        {
            var (response, validationError) = await publicService.ListPublicEventsAsync(
                search,
                category,
                venueId,
                buildingId,
                fromUtc,
                toUtc,
                upcomingOnly ?? false,
                page ?? 1,
                pageSize ?? 12,
                cancellationToken);

            if (validationError != null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: validationError);
            }

            return Results.Ok(response);
        })
        .WithName("ListPublicEvents")
        .WithSummary("List published university events with search, category, venue, building, and date filters")
        .Produces<PagedPublicEventsResponse>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest);

        // 2. Public campus calendar (session-level occurrences within a UTC window)
        group.MapGet("/calendar", async (
            DateTime? fromUtc,
            DateTime? toUtc,
            string? category,
            Guid? venueId,
            Guid? buildingId,
            string? search,
            PublicEventsService publicService,
            CancellationToken cancellationToken) =>
        {
            var (response, validationError) = await publicService.GetPublicCalendarAsync(
                fromUtc,
                toUtc,
                category,
                venueId,
                buildingId,
                search,
                cancellationToken);

            if (validationError != null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: validationError);
            }

            return Results.Ok(response);
        })
        .WithName("GetPublicEventCalendar")
        .WithSummary("Query published event sessions across a date range for the public campus calendar")
        .Produces<PublicCalendarResponse>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest);

        // 3. Public catalog filter facets (categories + venues with published sessions)
        group.MapGet("/filters", async (
            PublicEventsService publicService,
            CancellationToken cancellationToken) =>
        {
            var filters = await publicService.GetPublicFiltersAsync(cancellationToken);
            return Results.Ok(filters);
        })
        .WithName("GetPublicEventFilters")
        .WithSummary("Retrieve available categories and venues represented in published events")
        .Produces<PublicEventFiltersResponse>(StatusCodes.Status200OK);

        // 4. Public event detail (Published visible to all; Draft visible only to owner coordinator / MFA admin)
        group.MapGet("/{id:guid}", async (
            Guid id,
            PublicEventsService publicService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await publicService.GetPublicEventDetailAsync(id, httpContext.User, cancellationToken);

            return result.Status switch
            {
                PublicEventAccessStatus.Success => Results.Ok(result.Event),
                PublicEventAccessStatus.NotFound => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Event Not Found",
                    detail: result.ErrorDetail),
                PublicEventAccessStatus.Unauthorized => Results.Unauthorized(),
                PublicEventAccessStatus.Forbidden => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: result.ErrorDetail),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Bad Request",
                    detail: result.ErrorDetail)
            };
        })
        .WithName("GetPublicEventDetail")
        .WithSummary("Get event details and scheduled sessions (public for Published; coordinator/admin-only for Draft)")
        .Produces<PublicEventDetailDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }
}
