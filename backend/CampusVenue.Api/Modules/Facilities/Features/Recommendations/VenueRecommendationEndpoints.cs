namespace CampusVenue.Api.Modules.Facilities.Features.Recommendations;

public static class VenueRecommendationEndpoints
{
    public static IEndpointRouteBuilder MapVenueRecommendationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/venues/recommendations", async (
            RecommendVenuesRequest request,
            VenueRecommendationService recommendationService,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var result = await recommendationService.RecommendAsync(
                request,
                httpContext.User,
                cancellationToken
            );

            if (result.ValidationError != null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid recommendation request",
                    detail: result.ValidationError
                );
            }

            return Results.Ok(result.Response);
        })
        .RequireAuthorization()
        .WithTags("Venue Recommendations")
        .WithName("RecommendVenues")
        .WithSummary("Evaluate, filter, score, and rank active venues with explainable criteria and rejection reasons")
        .Produces<RecommendVenuesResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }
}
