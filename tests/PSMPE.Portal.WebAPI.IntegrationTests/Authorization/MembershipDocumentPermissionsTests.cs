using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;
using Xunit;

namespace PSMPE.Portal.WebAPI.IntegrationTests.Authorization;

/// <summary>ID card and certificate downloads are for Approval, Admin and Super Admin only - not for members,
/// nor for the other staff roles that can otherwise view the member list. Uses the real seeded grants.</summary>
public class MembershipDocumentPermissionsTests(CustomWebApplicationFactory factory)
    : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(RoleNames.SuperAdmin, true)]
    [InlineData(RoleNames.Admin, true)]
    [InlineData(RoleNames.Approval, true)]
    [InlineData(RoleNames.Manager, false)]
    [InlineData(RoleNames.Accounts, false)]
    [InlineData(RoleNames.Member, false)]
    public async Task Only_approval_and_admins_can_download(string role, bool allowed)
    {
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var (_, token) = await client.CreatePrivilegedUserAsync(userManager, role);

        foreach (var document in new[] { "id-card", "certificate" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/api/members/{Guid.NewGuid()}/{document}").WithBearer(token);
            var status = (await client.SendAsync(request)).StatusCode;

            // Allowed roles get past authorization and then 404 on the unknown member.
            Assert.Equal(allowed ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden, status);
        }
    }
}
