using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CampusVenue.Api.Modules.Facilities.Features.Capabilities;

internal static class CapabilityValidationHelper
{
    public const int MaxNameLength = 200;
    public const int MaxCodeLength = 50;
    public const int MaxDescriptionLength = 500;
    public const int MaxNotesLength = 500;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public static IResult? ValidateCatalogInputs(
        string entityLabel,
        string? name,
        string? code,
        string? description,
        out string trimmedName,
        out string normalizedCode,
        out string? trimmedDescription)
    {
        trimmedName = name?.Trim() ?? string.Empty;
        normalizedCode = string.IsNullOrWhiteSpace(code) ? string.Empty : NormalizeCode(code);
        trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return Results.BadRequest(new { message = $"{entityLabel} name cannot be empty." });
        }

        if (trimmedName.Length > MaxNameLength)
        {
            return Results.BadRequest(new { message = $"{entityLabel} name cannot exceed {MaxNameLength} characters." });
        }

        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return Results.BadRequest(new { message = $"{entityLabel} code cannot be empty." });
        }

        if (normalizedCode.Length > MaxCodeLength)
        {
            return Results.BadRequest(new { message = $"{entityLabel} code cannot exceed {MaxCodeLength} characters." });
        }

        if (trimmedDescription is { Length: > MaxDescriptionLength })
        {
            return Results.BadRequest(new { message = $"{entityLabel} description cannot exceed {MaxDescriptionLength} characters." });
        }

        return null;
    }

    public static IResult? ValidateNotes(string? notes, out string? trimmedNotes)
    {
        trimmedNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmedNotes is { Length: > MaxNotesLength })
        {
            return Results.BadRequest(new { message = $"Assignment notes cannot exceed {MaxNotesLength} characters." });
        }

        return null;
    }

    public static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is PostgresException pgEx &&
               pgEx.SqlState == PostgresErrorCodes.UniqueViolation;
    }

    public static IResult ForbiddenVenueCapabilitiesResult() =>
        Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "You are not authorized to manage capabilities for this venue. Only assigned facility staff or university administrators with completed MFA can perform this action.");
}
