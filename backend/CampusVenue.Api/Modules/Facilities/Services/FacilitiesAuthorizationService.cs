using System.Security.Claims;
using CampusVenue.Api.Common;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Modules.Identity.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CampusVenue.Api.Modules.Facilities.Services;

/// <summary>
/// Centralized server-side authorization helper for the Facilities module.
/// Evaluates global UniversityAdmin (with completed MFA) governance and venue-scoped FacilityAdmin assignments.
/// </summary>
public sealed class FacilitiesAuthorizationService
{
    private readonly CampusVenueDbContext _dbContext;
    private readonly IAuthorizationService _authorizationService;

    public FacilitiesAuthorizationService(
        CampusVenueDbContext dbContext,
        IAuthorizationService authorizationService)
    {
        _dbContext = dbContext;
        _authorizationService = authorizationService;
    }

    public async Task<bool> IsUniversityAdminWithMfaAsync(ClaimsPrincipal user)
    {
        var authResult = await _authorizationService.AuthorizeAsync(user, AuthorizationPolicies.UniversityAdminWithMfa);
        return authResult.Succeeded;
    }

    public async Task<bool> CanManageVenueAsync(
        ClaimsPrincipal user,
        Guid venueId,
        CancellationToken cancellationToken = default)
    {
        if (await IsUniversityAdminWithMfaAsync(user))
        {
            return true;
        }

        if (user.IsInRole(CampusRoles.FacilityAdmin))
        {
            var currentUserId = GetCurrentUserId(user);
            if (currentUserId.HasValue)
            {
                return await _dbContext.VenueManagers
                    .AnyAsync(vm => vm.VenueId == venueId && vm.UserId == currentUserId.Value, cancellationToken);
            }
        }

        return false;
    }

    public static Guid? GetCurrentUserId(ClaimsPrincipal user)
    {
        var idStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(idStr, out var id) ? id : null;
    }
}
