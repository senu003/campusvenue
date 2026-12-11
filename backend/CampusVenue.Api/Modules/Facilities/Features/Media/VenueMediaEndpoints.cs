using CampusVenue.Api.Common;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Facilities.Domain;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Facilities.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusVenue.Api.Modules.Facilities.Features.Media;

public static class VenueMediaEndpoints
{
    private const int MaxCaptionLength = 500;
    private const int MaxAltTextLength = 300;

    public static IEndpointRouteBuilder MapVenueMediaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/venues/{venueId:guid}/media")
            .RequireAuthorization()
            .WithTags("Venue Media");

        // 1. List venue media photographs (ordered by SortOrder; Draft photos hidden from non-managers)
        group.MapGet("/", async (
            Guid venueId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var venue = await dbContext.Venues
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == venueId, cancellationToken);

            if (venue == null)
            {
                return NotFoundVenueResult(venueId);
            }

            var canManage = await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken);
            if (!venue.IsActive && !canManage)
            {
                return ForbiddenMediaViewResult();
            }

            var query = dbContext.VenueMedia
                .Where(m => m.VenueId == venueId);

            if (!canManage)
            {
                query = query.Where(m => m.PublicationStatus == VenueMediaPublicationStatuses.Published);
            }

            var items = await query
                .OrderBy(m => m.SortOrder)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return Results.Ok(items.Select(VenueMappingHelpers.MapToMediaDto).ToList());
        })
        .WithName("ListVenueMedia")
        .WithSummary("List photographs for a venue ordered by gallery sort order")
        .Produces<List<VenueMediaDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 2. Stream secure image binary content (never exposing internal storage keys or paths)
        group.MapGet("/{mediaId:guid}/content", async (
            Guid venueId,
            Guid mediaId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IMediaStorage mediaStorage,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var media = await dbContext.VenueMedia
                .Include(m => m.Venue)
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == mediaId && m.VenueId == venueId, cancellationToken);

            if (media == null)
            {
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            var isPublishedMedia = media.Venue.IsActive &&
                string.Equals(media.PublicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal);

            if (!isPublishedMedia && !await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaViewResult();
            }

            var fileResult = await mediaStorage.OpenReadAsync(media.StorageKey, cancellationToken);
            if (fileResult == null)
            {
                return Results.NotFound(new { message = "Photograph content could not be located in storage." });
            }

            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers["Cache-Control"] = isPublishedMedia
                ? "private, max-age=3600"
                : "no-store";
            if (!fileResult.Stream.CanSeek && fileResult.ContentLength.HasValue)
            {
                httpContext.Response.ContentLength = fileResult.ContentLength.Value;
            }

            return Results.File(
                fileResult.Stream,
                contentType: media.ContentType,
                fileDownloadName: null,
                enableRangeProcessing: true);
        })
        .WithName("GetVenueMediaContent")
        .WithSummary("Stream the binary image content for a venue photograph")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 3. Upload one or more venue photographs (streamed without full-file heap buffering)
        group.MapPost("/", async (
            Guid venueId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IMediaStorage mediaStorage,
            MediaDeletionService deletionService,
            IOptions<MediaStorageOptions> storageOptions,
            IAntiforgery antiforgery,
            ILogger<VenueMedia> logger,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            var currentUserId = FacilitiesAuthorizationService.GetCurrentUserId(httpContext.User);
            if (!currentUserId.HasValue)
            {
                return Results.Unauthorized();
            }

            if (!httpContext.Request.HasFormContentType)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid Request Format",
                    detail: "Upload requests must use multipart/form-data.");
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

            if (form.Files.Count == 0)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "No Files Provided",
                    detail: "Select at least one valid JPEG, PNG, or WebP image to upload.");
            }

            var metadataError = ValidateAndNormalizeMetadata(
                form["caption"].FirstOrDefault(),
                form["altText"].FirstOrDefault(),
                form["category"].FirstOrDefault(),
                form["publicationStatus"].FirstOrDefault(),
                out var caption,
                out var altText,
                out var category,
                out var publicationStatus);

            if (metadataError != null)
            {
                return metadataError;
            }

            var options = storageOptions.Value;
            if (form.Files.Count > options.MaxFilesPerUpload)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Too Many Files",
                    detail: $"A maximum of {options.MaxFilesPerUpload} photographs may be uploaded in a single request.");
            }

            var existingCount = await dbContext.VenueMedia.CountAsync(m => m.VenueId == venueId, cancellationToken);
            if (existingCount + form.Files.Count > options.MaxMediaPerVenue)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Gallery Limit Exceeded",
                    detail: $"A venue can have at most {options.MaxMediaPerVenue} photographs.");
            }

            var validatedUploads = new List<ValidatedImageUpload>(form.Files.Count);
            var savedKeys = new List<string>(form.Files.Count);

            try
            {
                foreach (var file in form.Files)
                {
                    var (validated, errorResult) = await ImageValidationHelper.ValidateUploadedFileAsync(
                        file,
                        venueId,
                        options,
                        cancellationToken);

                    if (errorResult != null)
                    {
                        return errorResult;
                    }

                    validatedUploads.Add(validated!);
                }

                // Stream files directly to storage, rolling back previously written objects on failure
                try
                {
                    foreach (var upload in validatedUploads)
                    {
                        await mediaStorage.SaveAsync(
                            upload.StorageKey,
                            upload.ContentStream,
                            upload.DetectedContentType,
                            upload.DeclaredLength > 0 ? upload.DeclaredLength : null,
                            cancellationToken);
                        savedKeys.Add(upload.StorageKey);
                    }
                }
                catch (MediaPayloadTooLargeException)
                {
                    await deletionService.TryCleanupRollbackAsync(savedKeys, "UploadRollback");
                    return Results.Problem(
                        statusCode: StatusCodes.Status413PayloadTooLarge,
                        title: "File Too Large",
                        detail: $"File exceeds the maximum allowed size of {ImageValidationHelper.FormatMegabytes(options.MaxFileSizeBytes)}.");
                }
                catch (OperationCanceledException)
                {
                    await deletionService.TryCleanupRollbackAsync(savedKeys, "UploadRollback");
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Storage failure while uploading media for venue {VenueId}", venueId);
                    await deletionService.TryCleanupRollbackAsync(savedKeys, "UploadRollback");
                    return Results.Problem(
                        statusCode: StatusCodes.Status500InternalServerError,
                        title: "Media Storage Error",
                        detail: "Failed to persist uploaded photographs to storage.");
                }

                // Persist metadata in PostgreSQL under a venue row lock; clean up files if DB fails
                var createdEntities = new List<VenueMedia>(validatedUploads.Count);
                var limitExceededDuringConcurrency = false;

                try
                {
                    var strategy = dbContext.Database.CreateExecutionStrategy();
                    await strategy.ExecuteAsync(async () =>
                    {
                        createdEntities.Clear();
                        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                        await dbContext.Database.ExecuteSqlInterpolatedAsync(
                            $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                            cancellationToken);

                        var existingMedia = await dbContext.VenueMedia
                            .Where(m => m.VenueId == venueId)
                            .OrderBy(m => m.SortOrder)
                            .ToListAsync(cancellationToken);

                        if (existingMedia.Count + validatedUploads.Count > options.MaxMediaPerVenue)
                        {
                            limitExceededDuringConcurrency = true;
                            return;
                        }

                        var nextSortOrder = existingMedia.Count == 0
                            ? 0
                            : existingMedia.Max(m => m.SortOrder) + 1;

                        var hasCover = existingMedia.Any(m => m.IsCover);
                        var isPublishedUpload = string.Equals(publicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal);
                        var now = DateTime.UtcNow;

                        for (var i = 0; i < validatedUploads.Count; i++)
                        {
                            var upload = validatedUploads[i];
                            var verifiedSizeBytes = upload.ContentStream.TotalBytesRead > 0
                                ? upload.ContentStream.TotalBytesRead
                                : upload.DeclaredLength;

                            var entity = new VenueMedia
                            {
                                Id = Guid.NewGuid(),
                                VenueId = venueId,
                                OriginalFileName = upload.SanitizedOriginalFileName,
                                StorageKey = upload.StorageKey,
                                ContentType = upload.DetectedContentType,
                                SizeBytes = verifiedSizeBytes,
                                Width = upload.Width,
                                Height = upload.Height,
                                SortOrder = nextSortOrder + i,
                                IsCover = isPublishedUpload && !hasCover && i == 0,
                                Caption = caption,
                                AltText = altText,
                                Category = category,
                                PublicationStatus = publicationStatus,
                                UploadedByUserId = currentUserId.Value,
                                UploadedAtUtc = now,
                                UpdatedAtUtc = now
                            };

                            dbContext.VenueMedia.Add(entity);
                            createdEntities.Add(entity);
                        }

                        var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                        trackedVenue.UpdatedAtUtc = now;

                        await dbContext.SaveChangesAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                    });
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Database persistence failure while recording media metadata for venue {VenueId}", venueId);
                    await deletionService.TryCleanupRollbackAsync(savedKeys, "UploadRollback");
                    return Results.Problem(
                        statusCode: StatusCodes.Status500InternalServerError,
                        title: "Database Persistence Error",
                        detail: "Failed to save photograph metadata. Uploaded files have been rolled back.");
                }

                if (limitExceededDuringConcurrency)
                {
                    await deletionService.TryCleanupRollbackAsync(savedKeys, "UploadRollback");
                    return Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Gallery Limit Exceeded",
                        detail: $"A venue can have at most {options.MaxMediaPerVenue} photographs.");
                }

                var dtos = createdEntities.Select(VenueMappingHelpers.MapToMediaDto).ToList();
                return Results.Created($"/api/venues/{venueId}/media", dtos);
            }
            finally
            {
                foreach (var upload in validatedUploads)
                {
                    await upload.DisposeAsync();
                }
            }
        })
        .WithMetadata(new RequestSizeLimitAttribute(60 * 1024 * 1024))
        .WithName("UploadVenueMedia")
        .WithSummary("Upload one or more validated photographs for a venue")
        .Produces<List<VenueMediaDto>>(StatusCodes.Status201Created)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status413PayloadTooLarge)
        .Produces(StatusCodes.Status415UnsupportedMediaType)
        .Produces(StatusCodes.Status422UnprocessableEntity);

        // 4. Update caption, alt text, category, and publication status
        group.MapPut("/{mediaId:guid}/metadata", async (
            Guid venueId,
            Guid mediaId,
            UpdateVenueMediaMetadataRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            var metadataError = ValidateAndNormalizeMetadata(
                request.Caption,
                request.AltText,
                request.Category,
                request.PublicationStatus,
                out var caption,
                out var altText,
                out var category,
                out var publicationStatus);

            if (metadataError != null)
            {
                return metadataError;
            }

            VenueMedia? updatedMedia = null;
            var notFound = false;

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                    cancellationToken);

                var allMedia = await dbContext.VenueMedia
                    .Where(m => m.VenueId == venueId)
                    .OrderBy(m => m.SortOrder)
                    .ToListAsync(cancellationToken);

                var target = allMedia.FirstOrDefault(m => m.Id == mediaId);
                if (target == null)
                {
                    notFound = true;
                    return;
                }

                var now = DateTime.UtcNow;
                target.Caption = caption;
                target.AltText = altText;
                target.Category = category;
                target.PublicationStatus = publicationStatus;
                target.UpdatedAtUtc = now;

                // Unpublished drafts cannot remain active cover images
                if (target.IsCover && string.Equals(publicationStatus, VenueMediaPublicationStatuses.Draft, StringComparison.Ordinal))
                {
                    target.IsCover = false;
                    await dbContext.SaveChangesAsync(cancellationToken);

                    var nextPublished = allMedia.FirstOrDefault(m =>
                        m.Id != mediaId &&
                        string.Equals(m.PublicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal));
                    if (nextPublished != null)
                    {
                        nextPublished.IsCover = true;
                        nextPublished.UpdatedAtUtc = now;
                    }
                }

                var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                trackedVenue.UpdatedAtUtc = now;

                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                updatedMedia = target;
            });

            if (notFound || updatedMedia == null)
            {
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            return Results.Ok(VenueMappingHelpers.MapToMediaDto(updatedMedia));
        })
        .WithName("UpdateVenueMediaMetadata")
        .WithSummary("Update caption, alternative text, category, and publication status for a venue photograph")
        .Produces<VenueMediaDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 5. Set cover photograph for a venue (must be Published)
        group.MapPut("/{mediaId:guid}/cover", async (
            Guid venueId,
            Guid mediaId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            var notFound = false;
            var isDraftTarget = false;
            List<VenueMedia> updatedList = [];

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                notFound = false;
                isDraftTarget = false;
                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                    cancellationToken);

                var allMedia = await dbContext.VenueMedia
                    .Where(m => m.VenueId == venueId)
                    .OrderBy(m => m.SortOrder)
                    .ToListAsync(cancellationToken);

                var target = allMedia.FirstOrDefault(m => m.Id == mediaId);
                if (target == null)
                {
                    notFound = true;
                    return;
                }

                if (!string.Equals(target.PublicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal))
                {
                    isDraftTarget = true;
                    return;
                }

                var now = DateTime.UtcNow;
                var changed = false;

                foreach (var item in allMedia.Where(m => m.IsCover && m.Id != mediaId))
                {
                    item.IsCover = false;
                    item.UpdatedAtUtc = now;
                    changed = true;
                }

                if (changed)
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                if (!target.IsCover)
                {
                    target.IsCover = true;
                    target.UpdatedAtUtc = now;
                    var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                    trackedVenue.UpdatedAtUtc = now;
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                updatedList = allMedia;
            });

            if (notFound)
            {
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            if (isDraftTarget)
            {
                return Results.BadRequest(new { message = "Draft photographs cannot be set as the venue cover image. Publish the photograph first." });
            }

            return Results.Ok(updatedList.Select(VenueMappingHelpers.MapToMediaDto).ToList());
        })
        .WithName("SetVenueCoverMedia")
        .WithSummary("Set a published photograph as the unique cover image for a venue")
        .Produces<List<VenueMediaDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 6. Reorder venue photographs
        group.MapPut("/reorder", async (
            Guid venueId,
            ReorderVenueMediaRequest request,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            if (request.OrderedMediaIds == null || request.OrderedMediaIds.Count == 0)
            {
                return Results.BadRequest(new { message = "OrderedMediaIds must contain all venue media identifiers." });
            }

            if (request.OrderedMediaIds.Distinct().Count() != request.OrderedMediaIds.Count)
            {
                return Results.BadRequest(new { message = "OrderedMediaIds cannot contain duplicate identifiers." });
            }

            string? validationError = null;
            List<VenueMedia> orderedResult = [];

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                validationError = null;
                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                    cancellationToken);

                var allMedia = await dbContext.VenueMedia
                    .Where(m => m.VenueId == venueId)
                    .OrderBy(m => m.SortOrder)
                    .ToListAsync(cancellationToken);

                if (allMedia.Count != request.OrderedMediaIds.Count)
                {
                    validationError = $"Expected {allMedia.Count} media identifiers for reordering, but received {request.OrderedMediaIds.Count}.";
                    return;
                }

                var mediaById = allMedia.ToDictionary(m => m.Id);
                foreach (var id in request.OrderedMediaIds)
                {
                    if (!mediaById.ContainsKey(id))
                    {
                        validationError = $"Media ID '{id}' does not belong to venue '{venueId}'.";
                        return;
                    }
                }

                var now = DateTime.UtcNow;
                const int temporaryOffset = 1_000_000;

                for (var i = 0; i < request.OrderedMediaIds.Count; i++)
                {
                    var item = mediaById[request.OrderedMediaIds[i]];
                    item.SortOrder = temporaryOffset + i;
                }
                await dbContext.SaveChangesAsync(cancellationToken);

                for (var i = 0; i < request.OrderedMediaIds.Count; i++)
                {
                    var item = mediaById[request.OrderedMediaIds[i]];
                    item.SortOrder = i;
                    item.UpdatedAtUtc = now;
                }

                var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                trackedVenue.UpdatedAtUtc = now;

                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                orderedResult = allMedia.OrderBy(m => m.SortOrder).ToList();
            });

            if (validationError != null)
            {
                return Results.BadRequest(new { message = validationError });
            }

            return Results.Ok(orderedResult.Select(VenueMappingHelpers.MapToMediaDto).ToList());
        })
        .WithName("ReorderVenueMedia")
        .WithSummary("Reorder photographs in a venue's gallery")
        .Produces<List<VenueMediaDto>>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 7. Replace an existing venue photograph
        group.MapPut("/{mediaId:guid}", async (
            Guid venueId,
            Guid mediaId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            IMediaStorage mediaStorage,
            MediaDeletionService deletionService,
            IOptions<MediaStorageOptions> storageOptions,
            IAntiforgery antiforgery,
            ILogger<VenueMedia> logger,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            var existingExists = await dbContext.VenueMedia
                .AnyAsync(m => m.Id == mediaId && m.VenueId == venueId, cancellationToken);

            if (!existingExists)
            {
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            if (!httpContext.Request.HasFormContentType)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid Request Format",
                    detail: "Replacement requests must use multipart/form-data.");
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
                    detail: "Replacement requires exactly one image file.");
            }

            var options = storageOptions.Value;
            var (validated, errorResult) = await ImageValidationHelper.ValidateUploadedFileAsync(
                form.Files[0],
                venueId,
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
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "ReplaceRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "File Too Large",
                    detail: $"File exceeds the maximum allowed size of {ImageValidationHelper.FormatMegabytes(options.MaxFileSizeBytes)}.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Storage failure while replacing media {MediaId} for venue {VenueId}", mediaId, venueId);
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "ReplaceRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Media Storage Error",
                    detail: "Failed to persist replacement photograph to storage.");
            }

            string? oldStorageKey = null;
            Guid? pendingDeletionId = null;
            VenueMedia? updatedMedia = null;
            var notFound = false;

            try
            {
                var strategy = dbContext.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    oldStorageKey = null;
                    pendingDeletionId = null;
                    await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                    await dbContext.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                        cancellationToken);

                    var media = await dbContext.VenueMedia
                        .FirstOrDefaultAsync(m => m.Id == mediaId && m.VenueId == venueId, cancellationToken);

                    if (media == null)
                    {
                        notFound = true;
                        return;
                    }

                    oldStorageKey = media.StorageKey;
                    var verifiedSizeBytes = upload.ContentStream.TotalBytesRead > 0
                        ? upload.ContentStream.TotalBytesRead
                        : upload.DeclaredLength;

                    var now = DateTime.UtcNow;
                    media.OriginalFileName = upload.SanitizedOriginalFileName;
                    media.StorageKey = upload.StorageKey;
                    media.ContentType = upload.DetectedContentType;
                    media.SizeBytes = verifiedSizeBytes;
                    media.Width = upload.Width;
                    media.Height = upload.Height;
                    media.UpdatedAtUtc = now;

                    if (!string.IsNullOrEmpty(oldStorageKey) && oldStorageKey != upload.StorageKey)
                    {
                        var existingOutbox = await dbContext.PendingMediaDeletions
                            .FirstOrDefaultAsync(p => p.StorageKey == oldStorageKey, cancellationToken);
                        if (existingOutbox == null)
                        {
                            var outbox = MediaDeletionService.CreateOutboxEntry(oldStorageKey, "Replaced");
                            dbContext.PendingMediaDeletions.Add(outbox);
                            pendingDeletionId = outbox.Id;
                        }
                        else
                        {
                            pendingDeletionId = existingOutbox.Id;
                        }
                    }

                    var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                    trackedVenue.UpdatedAtUtc = now;

                    await dbContext.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    updatedMedia = media;
                });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Database persistence failure while replacing media {MediaId} for venue {VenueId}", mediaId, venueId);
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "ReplaceRollback");
                return Results.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "Database Persistence Error",
                    detail: "Failed to update photograph metadata. Replacement upload has been rolled back.");
            }

            if (notFound || updatedMedia == null)
            {
                await deletionService.TryCleanupRollbackAsync([upload.StorageKey], "ReplaceRollback");
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            if (pendingDeletionId.HasValue && !string.IsNullOrEmpty(oldStorageKey))
            {
                await deletionService.TryExecuteImmediateDeletionAsync(pendingDeletionId.Value, oldStorageKey, cancellationToken);
            }

            return Results.Ok(VenueMappingHelpers.MapToMediaDto(updatedMedia));
        })
        .WithMetadata(new RequestSizeLimitAttribute(15 * 1024 * 1024))
        .WithName("ReplaceVenueMedia")
        .WithSummary("Replace an existing venue photograph while preserving gallery position and metadata")
        .Produces<VenueMediaDto>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status413PayloadTooLarge)
        .Produces(StatusCodes.Status415UnsupportedMediaType)
        .Produces(StatusCodes.Status422UnprocessableEntity);

        // 8. Delete a venue photograph (durably queues storage deletion outbox for retry if storage fails)
        group.MapDelete("/{mediaId:guid}", async (
            Guid venueId,
            Guid mediaId,
            CampusVenueDbContext dbContext,
            FacilitiesAuthorizationService facilitiesAuth,
            MediaDeletionService deletionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var venueExists = await dbContext.Venues.AnyAsync(v => v.Id == venueId, cancellationToken);
            if (!venueExists)
            {
                return NotFoundVenueResult(venueId);
            }

            if (!await facilitiesAuth.CanManageVenueAsync(httpContext.User, venueId, cancellationToken))
            {
                return ForbiddenMediaManageResult();
            }

            string? deletedStorageKey = null;
            Guid? pendingDeletionId = null;
            var notFound = false;

            var strategy = dbContext.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                deletedStorageKey = null;
                pendingDeletionId = null;
                await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT id FROM venues WHERE id = {venueId} FOR UPDATE",
                    cancellationToken);

                var allMedia = await dbContext.VenueMedia
                    .Where(m => m.VenueId == venueId)
                    .OrderBy(m => m.SortOrder)
                    .ToListAsync(cancellationToken);

                var target = allMedia.FirstOrDefault(m => m.Id == mediaId);
                if (target == null)
                {
                    notFound = true;
                    return;
                }

                deletedStorageKey = target.StorageKey;
                var wasCover = target.IsCover;

                var existingOutbox = await dbContext.PendingMediaDeletions
                    .FirstOrDefaultAsync(p => p.StorageKey == deletedStorageKey, cancellationToken);
                if (existingOutbox == null)
                {
                    var outbox = MediaDeletionService.CreateOutboxEntry(deletedStorageKey, "Deleted");
                    dbContext.PendingMediaDeletions.Add(outbox);
                    pendingDeletionId = outbox.Id;
                }
                else
                {
                    pendingDeletionId = existingOutbox.Id;
                }

                dbContext.VenueMedia.Remove(target);
                await dbContext.SaveChangesAsync(cancellationToken);

                var remaining = allMedia
                    .Where(m => m.Id != mediaId)
                    .OrderBy(m => m.SortOrder)
                    .ToList();

                var now = DateTime.UtcNow;
                for (var i = 0; i < remaining.Count; i++)
                {
                    if (remaining[i].SortOrder != i)
                    {
                        remaining[i].SortOrder = i;
                        remaining[i].UpdatedAtUtc = now;
                    }
                }

                if (wasCover && remaining.Count > 0 && !remaining.Any(m => m.IsCover))
                {
                    var nextPublished = remaining.FirstOrDefault(m =>
                        string.Equals(m.PublicationStatus, VenueMediaPublicationStatuses.Published, StringComparison.Ordinal));
                    if (nextPublished != null)
                    {
                        nextPublished.IsCover = true;
                        nextPublished.UpdatedAtUtc = now;
                    }
                }

                var trackedVenue = await dbContext.Venues.FirstAsync(v => v.Id == venueId, cancellationToken);
                trackedVenue.UpdatedAtUtc = now;

                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });

            if (notFound)
            {
                return Results.NotFound(new { message = "Venue photograph not found." });
            }

            if (pendingDeletionId.HasValue && !string.IsNullOrEmpty(deletedStorageKey))
            {
                await deletionService.TryExecuteImmediateDeletionAsync(pendingDeletionId.Value, deletedStorageKey, cancellationToken);
            }

            return Results.NoContent();
        })
        .WithName("DeleteVenueMedia")
        .WithSummary("Delete a photograph from a venue's gallery")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

        // 9. Admin endpoints for inspecting and retrying failed storage deletions
        var adminDeletionGroup = app.MapGroup("/api/media/pending-deletions")
            .RequireAuthorization(AuthorizationPolicies.UniversityAdminWithMfa)
            .WithTags("Venue Media Maintenance");

        adminDeletionGroup.MapGet("/", async (
            CampusVenueDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var items = await dbContext.PendingMediaDeletions
                .OrderBy(d => d.NextRetryAtUtc)
                .AsNoTracking()
                .Select(d => new PendingMediaDeletionDto(
                    d.Id,
                    d.Reason,
                    d.AttemptCount,
                    d.LastError,
                    d.CreatedAtUtc,
                    d.LastAttemptedAtUtc,
                    d.NextRetryAtUtc))
                .ToListAsync(cancellationToken);

            return Results.Ok(items);
        })
        .WithName("ListPendingMediaDeletions")
        .WithSummary("List pending storage object deletions awaiting retry (UniversityAdmin with MFA)")
        .Produces<List<PendingMediaDeletionDto>>(StatusCodes.Status200OK);

        adminDeletionGroup.MapPost("/retry", async (
            MediaDeletionService deletionService,
            IAntiforgery antiforgery,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!await TryValidateAntiforgeryAsync(antiforgery, httpContext))
            {
                return AntiforgeryFailedResult();
            }

            var result = await deletionService.RetryPendingDeletionsAsync(forceAll: true, batchSize: 100, cancellationToken);
            return Results.Ok(result);
        })
        .WithName("RetryPendingMediaDeletions")
        .WithSummary("Immediately retry pending storage object deletions (UniversityAdmin with MFA)")
        .Produces<RetryPendingDeletionsResponse>(StatusCodes.Status200OK);

        return app;
    }

    private static IResult? ValidateAndNormalizeMetadata(
        string? rawCaption,
        string? rawAltText,
        string? rawCategory,
        string? rawPublicationStatus,
        out string? caption,
        out string? altText,
        out string category,
        out string publicationStatus)
    {
        caption = string.IsNullOrWhiteSpace(rawCaption) ? null : rawCaption.Trim();
        altText = string.IsNullOrWhiteSpace(rawAltText) ? null : rawAltText.Trim();
        category = string.Empty;
        publicationStatus = string.Empty;

        if (caption is { Length: > MaxCaptionLength })
        {
            return Results.BadRequest(new { message = $"Caption cannot exceed {MaxCaptionLength} characters." });
        }

        if (altText is { Length: > MaxAltTextLength })
        {
            return Results.BadRequest(new { message = $"Alternative text cannot exceed {MaxAltTextLength} characters." });
        }

        if (!VenueMediaCategories.TryNormalize(rawCategory, out category))
        {
            return Results.BadRequest(new
            {
                message = $"Invalid category '{rawCategory}'. Supported categories: {string.Join(", ", VenueMediaCategories.All)}."
            });
        }

        if (!VenueMediaPublicationStatuses.TryNormalize(rawPublicationStatus, out publicationStatus))
        {
            return Results.BadRequest(new
            {
                message = $"Invalid publication status '{rawPublicationStatus}'. Supported statuses: {string.Join(", ", VenueMediaPublicationStatuses.All)}."
            });
        }

        return null;
    }

    private static async Task<bool> TryValidateAntiforgeryAsync(IAntiforgery antiforgery, HttpContext httpContext)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static IResult AntiforgeryFailedResult() =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Antiforgery Validation Failed",
            detail: "The required CSRF header or cookie was missing or invalid.");

    private static IResult NotFoundVenueResult(Guid venueId) =>
        Results.NotFound(new { message = $"Venue with ID '{venueId}' was not found." });

    private static IResult ForbiddenMediaManageResult() =>
        Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "You are not authorized to manage media for this venue. Only assigned facility staff or university administrators with completed MFA can perform this action.");

    private static IResult ForbiddenMediaViewResult() =>
        Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "You are not authorized to view media for an unpublished venue or draft photograph.");
}
