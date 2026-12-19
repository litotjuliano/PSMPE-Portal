using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.UnitTests.TestSupport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

/// <summary>The admin-typed Certificate No. - stored, exposed on the DTO, validated on edit/approve.</summary>
public class CertificateNoTests
{
    private static Member BuildMember(string? certificateNo = null, string? legacyClass = null) => new()
    {
        UserId = Guid.NewGuid(),
        User = new ApplicationUser { UserName = $"{Guid.NewGuid()}@example.com", Email = $"{Guid.NewGuid()}@example.com" },
        FirstName = "Juan",
        LastName = "Dela Cruz",
        ChapterId = TestChapters.Ncr,
        MemberType = MemberTypes.Regular,
        Status = MembershipStatus.Active,
        SubmittedAt = DateTimeOffset.UtcNow.AddYears(-1),
        ApprovedAt = DateTimeOffset.UtcNow.AddYears(-1),
        RenewalDueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(200),
        MembershipNo = "PE0001",
        CertificateNo = certificateNo,
        LegacyMemberClass = legacyClass,
    };

    [Fact]
    public async Task MemberDto_exposes_CertificateNo_and_LegacyMemberClass()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = BuildMember("MC0001", "Associate");
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var dto = await new MemberService(db).GetByIdAsync(member.Id);

        Assert.Equal("MC0001", dto!.CertificateNo);
        Assert.Equal("Associate", dto.LegacyMemberClass);
    }
}
