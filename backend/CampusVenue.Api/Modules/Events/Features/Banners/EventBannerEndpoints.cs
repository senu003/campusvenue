using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Events.Domain;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusVenue.Api.Modules.Events.Features.Banners;

public record UpdateEventBannerMetadataRequest(string? AltText);

public static class EventBannerEndpoints
{
    public static IEndpointRouteBuilder MapEventBannerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/events/{eventId:guid}/banner")
            .WithTags("Event Banners");

        // 1. Stream banner image binary content (public for Published events; coordinator/MFA-admin only for Draft)
        group.MapGet("/", async (
            Guid eventId,
            CampusVenueDbContext dbContext,
            EventsAuthorizationService eventsAuth,
            IMediaStorage mediaStorage,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var eventEntity = await dbContext.Events
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (eventEntity == null || string.IsNullOrWhiteSpace(eventEntity.BannerStorageKey))
            {
                return Results.NotFound(new { message = "Event banner not found." });
            }

            var isPublished = string.Equals(eventEntity.Status, EventStatus.Published, StringComparison.Ordinal);
            if (!isPublished)
            {
                if (httpContext.User.Identity?.IsAuthenticated != true)
                {
                    return Results.Unauthorized();
                }

                if (!await eventsAuth.CanManageEventAsync(httpContext.User, eventEntity.CoordinatorId))
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Forbidden",
                        detail: "You are not authorized to view the banner of an unpublished Draft event.");
                }
            }

            var fileResult = await mediaStorage.OpenReadAsync(eventEntity.BannerStorageKey, cancellationToken);
            if (fileResult == null)
            {
                return Results.NotFound(new { message = "Event banner content could not be located in storage." });
            }

            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers["Cache-Control"] = isPublished
                ? "public, max-age=3600"
                : "no-store";
            if (!fileResult.Stream.CanSeek && fileResult.ContentLength.HasValue)
            {
                httpContext.Response.ContentLength = fileResult.ContentLength.Value;
            }

            return Results.File(
                fileResult.Stream,
                contentType: eventEntity.BannerContentType ?? "image/jpeg",
                fileDownloadName: null,
                enableRangeProcessing: true);
        })
        .AllowAnonymous()
        .WithName("GetEventBannerContent")
        .WithSummary("Stream the banner image content for a published event (or draft for authorized owner)")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 2. Upload or replace an event banner image using existing IMediaStorage abstraction
        group.MapPost("/", async (
            Guid eventId,
            CampusVenueDbContext dbContext,
            EventsAuthorizationService eventsAuth,
            IMediaStorage mediaStorage,
            IMediaDeletionService deletionService,
            IOptions<MediaStorageOptions> storageOptions,
            IAntiforgery antiforgery,
            ILogger<Event> logger,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var existingEvent = await dbContext.Events
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (existingEvent == null)
            {
                return Results.NotFound(new { message = $"Event with ID '{eventId}' was not found." });
            }

            if (!await eventsAuth.CanManageEventAsync(httpContext.User, existingEvent.CoordinatorId))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Only the owning event coordinator or an MFA-verified university administrator can upload an event banner.");
            }

            if (!httpContext.Request.HasFormContentType)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid Request Format",
                    detail: "Banner upload requests must use multipart/form-data.");
            }

            IFormCollection form;
            try
            {
                form = await httpContext.Request.ReadFormAsync(cancellationToken);
            }
            catch (InvalidDataException)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid Multipart Payload",
                    detail: "Malformed multipart form upload payload.");
            }

            if (form.Files.Count != 1)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid File Count",
                    detail: "Provide exactly one valid JPEG, PNG, or WebP banner image.");
            }

            var rawAltText = form["altText"].FirstOrDefault();
            var altText = string.IsNullOrWhiteSpace(rawAltText) ? null : rawAltText.Trim();
            if (altText is { Length: > EventValidationHelper.MaxBannerAltTextLength })
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: $"Banner alternative text cannot exceed {EventValidationHelper.MaxBannerAltTextLength} characters.");
            }

            var options = storageOptions.Value;
            var (validated, errorResult) = await ImageUploadValidator.ValidateUploadedImageAsync(
                form.Files[0],
                "events",
                eventId,
                "event-banner",
                options,
                cancellationToken);

            if (errorResult != null)
            {
                return errorResult;
            }

            await using var upload = validated!;

            try
            {
                await mediaStorage.SaveAsync(
                    upload.StorageKey,
                    upload.ContentStream,
                    upload.DetectedContentType,
                    upload.DeclaredLength > 0 ? upload.DeclaredLength : null,
                    cancellationToken);
            }
            catch (MediaPayloadTooLargeException)
            {
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "File Too Large",
                    detail: $"Banner exceeds the maximum allowed size of {ImageUploadValidator.FormatMegabytes(options.MaxFileSizeBytes)}.");
            }
            catch (OperationCanceledException)
            {
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Storage failure while uploading banner for event {EventId}", eventId);
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Media Storage Error",
                    detail: "Failed to persist uploaded event banner to storage.");
            }

            string? oldStorageKey = null;
            Guid? pendingDeletionId = null;
            Event? updatedEvent = null;
            var notFound = false;
            var forbidden = false;

            try
            {
                var strategy = dbContext.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    oldStorageKey = null;
                    pendingDeletionId = null;
                    notFound = false;
                    forbidden = false;
                    dbContext.ChangeTracker.Clear();

                    await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                    await dbContext.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                        cancellationToken);

                    var tracked = await dbContext.Events.FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);
                    if (tracked == null)
                    {
                        notFound = true;
                        await transaction.RollbackAsync(cancellationToken);
                        return;
                    }

                    if (!await eventsAuth.CanManageEventAsync(httpContext.User, tracked.CoordinatorId))
                    {
                        forbidden = true;
                        await transaction.RollbackAsync(cancellationToken);
                        return;
                    }

                    oldStorageKey = tracked.BannerStorageKey;
                    if (!string.IsNullOrEmpty(oldStorageKey) && oldStorageKey != upload.StorageKey)
                    {
                        pendingDeletionId = await deletionService.QueueOutboxInCurrentTransactionAsync(
                            oldStorageKey,
                            "EventBannerReplaced",
                            cancellationToken);
                    }

                    var verifiedSizeBytes = upload.ContentStream.TotalBytesRead > 0
                        ? upload.ContentStream.TotalBytesRead
                        : upload.DeclaredLength;

                    var now = DateTime.UtcNow;
                    tracked.BannerStorageKey = upload.StorageKey;
                    tracked.BannerOriginalFileName = upload.SanitizedOriginalFileName;
                    tracked.BannerContentType = upload.DetectedContentType;
                    tracked.BannerSizeBytes = verifiedSizeBytes;
                    tracked.BannerWidth = upload.Width;
                    tracked.BannerHeight = upload.Height;
                    tracked.BannerAltText = altText ?? tracked.BannerAltText;
                    tracked.UpdatedAtUtc = now;

                    await dbContext.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    updatedEvent = tracked;
                });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Database persistence failure while recording banner metadata for event {EventId}", eventId);
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Database Persistence Error",
                    detail: "Failed to save event banner metadata. Uploaded file has been rolled back.");
            }

            if (notFound)
            {
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                return Results.NotFound(new { message = $"Event with ID '{eventId}' was not found." });
            }

            if (forbidden || updatedEvent == null)
            {
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "EventBannerRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "You are not authorized to update this event's banner.");
            }

            if (pendingDeletionId.HasValue && !string.IsNullOrEmpty(oldStorageKey))
            {
                await deletionService.TryExecuteImmediateDeletionAsync(pendingDeletionId.Value, oldStorageKey, cancellationToken);
            }

            return Results.Ok(EventMappingHelpers.MapBannerDto(updatedEvent)!);
        })
        .RequireAuthorization()
        .WithMetadata(new RequestSizeLimitAttribute(15 * 1024 * 1024))
        .WithName("UploadEventBanner")
        .WithSummary("Upload or replace an event's banner image")
        .Produces<EventBannerDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status413PayloadTooLarge)
        .Produces(StatusCodes.Status415UnsupportedMediaType)
        .Produces(StatusCodes.Status422UnprocessableEntity);

        // 3. Update banner alt text metadata
        group.MapPut("/metadata", async (
            Guid eventId,
            UpdateEventBannerMetadataRequest request,
            CampusVenueDbContext dbContext,
            EventsAuthorizationService eventsAuth,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var altText = string.IsNullOrWhiteSpace(request.AltText) ? null : request.AltText.Trim();
            if (altText is { Length: > EventValidationHelper.MaxBannerAltTextLength })
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Validation Error",
                    detail: $"Banner alternative text cannot exceed {EventValidationHelper.MaxBannerAltTextLength} characters.");
            }

            var eventEntity = await dbContext.Events.FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);
            if (eventEntity == null)
            {
                return Results.NotFound(new { message = $"Event with ID '{eventId}' was not found." });
            }

            if (!await eventsAuth.CanManageEventAsync(httpContext.User, eventEntity.CoordinatorId))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "You are not authorized to update banner metadata for this event.");
            }

            if (string.IsNullOrWhiteSpace(eventEntity.BannerStorageKey))
            {
                return Results.NotFound(new { message = "No banner image is currently attached to this event." });
            }

            eventEntity.BannerAltText = altText;
            eventEntity.UpdatedAtUtc = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            return Results.Ok(EventMappingHelpers.MapBannerDto(eventEntity)!);
        })
        .RequireAuthorization()
        .WithName("UpdateEventBannerMetadata")
        .WithSummary("Update alternative text metadata for an event banner")
        .Produces<EventBannerDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 4. Delete event banner
        group.MapDelete("/", async (
            Guid eventId,
            CampusVenueDbContext dbContext,
            EventsAuthorizationService eventsAuth,
            IMediaDeletionService deletionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await EventsAuthorizationService.TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return EventsAuthorizationService.AntiforgeryFailedResult();
            }

            var existingEvent = await dbContext.Events
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);

            if (existingEvent == null)
            {
                return Results.NotFound(new { message = $"Event with ID '{eventId}' was not found." });
            }

            if (!await eventsAuth.CanManageEventAsync(httpContext.User, existingEvent.CoordinatorId))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "You are not authorized to remove the banner from this event.");
            }

            string? deletedKey = null;
            Guid? pendingDeletionId = null;
            var noBanner = false;
            var notFound = false;

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                deletedKey = null;
                pendingDeletionId = null;
                noBanner = false;
                notFound = false;
                dbContext.ChangeTracker.Clear();

                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT id FROM events WHERE id = {eventId} FOR UPDATE",
                    cancellationToken);

                var tracked = await dbContext.Events.FirstOrDefaultAsync(e => e.Id == eventId, cancellationToken);
                if (tracked == null)
                {
                    notFound = true;
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                if (string.IsNullOrWhiteSpace(tracked.BannerStorageKey))
                {
                    noBanner = true;
                    await transaction.RollbackAsync(cancellationToken);
                    return;
                }

                deletedKey = tracked.BannerStorageKey;
                pendingDeletionId = await deletionService.QueueOutboxInCurrentTransactionAsync(
                    deletedKey,
                    "EventBannerDeleted",
                    cancellationToken);

                tracked.BannerStorageKey = null;
                tracked.BannerOriginalFileName = null;
                tracked.BannerContentType = null;
                tracked.BannerSizeBytes = null;
                tracked.BannerWidth = null;
                tracked.BannerHeight = null;
                tracked.BannerAltText = null;
                tracked.UpdatedAtUtc = DateTime.UtcNow;

                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });

            if (notFound)
            {
                return Results.NotFound(new { message = $"Event with ID '{eventId}' was not found." });
            }

            if (noBanner)
            {
                return Results.NotFound(new { message = "Event does not have an attached banner image." });
            }

            if (pendingDeletionId.HasValue && !string.IsNullOrEmpty(deletedKey))
            {
                await deletionService.TryExecuteImmediateDeletionAsync(pendingDeletionId.Value, deletedKey, cancellationToken);
            }

            return Results.NoContent();
        })
        .RequireAuthorization()
        .WithName("DeleteEventBanner")
        .WithSummary("Remove the banner image from an event")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }
}
