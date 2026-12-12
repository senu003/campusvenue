using System.Security.Claims;
using CampusVenue.Api.Common;
using CampusVenue.Api.Modules.Identity.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;

namespace CampusVenue.Api.Modules.Events.Services;

/// <summary>
/// Centralized server-side authorization and CSRF validation service for the Events module.
/// Enforces coordinator ownership and MFA-verified UniversityAdmin governance.
/// </summary>
public sealed class EventsAuthorizationService(IAuthorizationService authorizationService)
{
    public async Task<bool> IsUniversityAdminWithMfaAsync(ClaimsPrincipal user)
    {
        var authResult = await authorizationService.AuthorizeAsync(user, AuthorizationPolicies.UniversityAdminWithMfa);
        return authResult.Succeeded;
    }

    public async Task<bool> CanCreateEventsAsync(ClaimsPrincipal user)
    {
        if (await IsUniversityAdminWithMfaAsync(user))
        {
            return true;
        }

        return user.IsInRole(CampusRoles.EventCoordinator) && GetCurrentUserId(user).HasValue;
    }

    public async Task<bool> CanManageEventAsync(ClaimsPrincipal user, Guid coordinatorId)
    {
        if (await IsUniversityAdminWithMfaAsync(user))
        {
            return true;
        }

        if (user.IsInRole(CampusRoles.EventCoordinator))
        {
            var currentUserId = GetCurrentUserId(user);
            return currentUserId.HasValue && currentUserId.Value == coordinatorId;
        }

        return false;
    }

    public async Task<bool> CanUseReservationAsync(ClaimsPrincipal user, Guid reservationRequesterId)
    {
        return await CanManageEventAsync(user, reservationRequesterId);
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
