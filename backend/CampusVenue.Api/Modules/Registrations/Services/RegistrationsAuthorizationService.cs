using System.Security.Claims;
using CampusVenue.Api.Common;
using CampusVenue.Api.Modules.Identity.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;

namespace CampusVenue.Api.Modules.Registrations.Services;

/// <summary>
/// Centralized server-side authorization and CSRF validation helper for the Registrations module.
/// Derives participant and coordinator identities strictly from authenticated server claims.
/// </summary>
public sealed class RegistrationsAuthorizationService(IAuthorizationService authorizationService)
{
    public async Task<bool> IsUniversityAdminWithMfaAsync(ClaimsPrincipal user)
    {
        var authResult = await authorizationService.AuthorizeAsync(user, AuthorizationPolicies.UniversityAdminWithMfa);
        return authResult.Succeeded;
    }

    public async Task<bool> CanManageEventRegistrationsAsync(ClaimsPrincipal user, Guid eventCoordinatorId)
    {
        if (await IsUniversityAdminWithMfaAsync(user))
        {
            return true;
        }

        if (user.IsInRole(CampusRoles.EventCoordinator))
        {
            var currentUserId = GetCurrentUserId(user);
            return currentUserId.HasValue && currentUserId.Value == eventCoordinatorId;
        }

        return false;
    }

    public async Task<bool> CanCancelRegistrationAsync(ClaimsPrincipal user, Guid participantUserId)
    {
        var currentUserId = GetCurrentUserId(user);
        if (currentUserId.HasValue && currentUserId.Value == participantUserId)
        {
            return true;
        }

        return await IsUniversityAdminWithMfaAsync(user);
    }

    public static Guid? GetCurrentUserId(ClaimsPrincipal user)
    {
        var idStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(idStr, out var id) ? id : null;
    }

    public static async Task<bool> TryValidateAntiforgeryAsync(IAntiforgery antiforgery, HttpContext httpContext)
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

    public static IResult AntiforgeryFailedResult() =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Antiforgery Validation Failed",
            detail: "The required CSRF header or cookie was missing or invalid.");
}
