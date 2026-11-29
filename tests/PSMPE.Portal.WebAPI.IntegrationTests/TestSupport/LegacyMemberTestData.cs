using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

/// <summary>Creates an unclaimed legacy account the way the importer does: no password,
/// unconfirmed email, Member role, approved Member row with a PE number.</summary>
public static class LegacyMemberTestData
{
    private static int _next = 7000;

    public static async Task<(ApplicationUser User, Member Member)> CreateUnclaimedAsync(
        IServiceProvider services, string? email = null, MembershipStatus status = MembershipStatus.Expired)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        email ??= $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser
        {
            UserName = email, Email = email, DisplayName = "Legacy Tester",
            IsLegacyImport = true, LegacyImportBatch = "test",
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, RoleNames.Member);

        var member = new Member
        {
            UserId = user.Id, FirstName = "Legacy", LastName = "Tester",
            MembershipNo = "PE" + Interlocked.Increment(ref _next),
            MemberType = MemberTypes.Regular, Status = status, PrcIdVerified = true,
            SubmittedAt = DateTimeOffset.UtcNow.AddYears(-5), ApprovedAt = DateTimeOffset.UtcNow.AddYears(-5),
            LegacyFullName = "TESTER, LEGACY", LegacyMemberClass = "Full",
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (user, member);
    }
}
