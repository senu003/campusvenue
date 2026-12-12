using CampusVenue.Api.Infrastructure.Storage;

namespace CampusVenue.Api.Modules.Facilities.Features.Media;

internal static class ImageValidationHelper
{
    public static Task<(ValidatedImageUpload? Validated, IResult? ErrorResult)> ValidateUploadedFileAsync(
        IFormFile? file,
        Guid venueId,
        MediaStorageOptions options,
        CancellationToken cancellationToken) =>
        ImageUploadValidator.ValidateUploadedImageAsync(
            file,
            "venues",
            venueId,
            "venue-photo",
            options,
            cancellationToken);

    public static string GenerateStorageKey(Guid venueId, string canonicalExtension) =>
        ImageUploadValidator.GenerateStorageKey("venues", venueId, canonicalExtension);

    public static string SanitizeOriginalFileName(string? rawFileName, string canonicalExtension) =>
        ImageUploadValidator.SanitizeOriginalFileName(rawFileName, "venue-photo", canonicalExtension);

    public static string FormatMegabytes(long bytes) =>
        ImageUploadValidator.FormatMegabytes(bytes);
}
