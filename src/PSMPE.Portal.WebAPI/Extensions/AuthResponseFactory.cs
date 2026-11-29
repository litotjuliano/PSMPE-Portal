using Microsoft.AspNetCore.Identity;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.WebAPI.Extensions;

/// <summary>Builds the sign-in response (JWT + roles + permission claims) for a user. Same logic as
/// AuthController's private helper, shared so the claim flow can sign a member in.</summary>
public class AuthResponseFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IJwtTokenGenerator jwtTokenGenerator)
{
    public async Task<AuthResponse> CreateAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var permissions = new HashSet<string>();
        foreach (var roleName in roles)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role is null)
            {
                continue;
            }

            foreach (var claim in (await roleManager.GetClaimsAsync(role)).Where(c => c.Type == Permissions.ClaimType))
            {
                permissions.Add(claim.Value);
            }
        }

        var permissionList = permissions.ToList();
        var (token, expiresAt) = jwtTokenGenerator.GenerateToken(user, roles, permissionList);
        return new AuthResponse(token, expiresAt, user.Email!, user.DisplayName, roles.ToList(), permissionList, user.MustChangePassword);
    }
}
