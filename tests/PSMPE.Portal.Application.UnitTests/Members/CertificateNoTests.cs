using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Models;
using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.Members.Dtos;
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

    private static UpdateMemberRequest BuildUpdate(string? certificateNo, DateOnly? issuedOn = null) => new(
        FirstName: "Juan", MiddleName: null, LastName: "Dela Cruz", Suffix: null, Birthdate: null, Gender: null, CivilStatus: null,
        EducationLevel: null, SchoolName: null, CourseYearGraduated: null, SpecifiedProfession: null, MobileNumber: null,
        HouseNo: null, Street: null, Barangay: null, CityMunicipality: null, Province: null, ZipCode: null, Country: null,
        MailingHouseNo: null, MailingStreet: null, MailingBarangay: null, MailingCityMunicipality: null, MailingProvince: null,
        MailingZipCode: null, MailingCountry: null, HousePhone: null,
        PrcLicenseNo: null, PrcRegistrationDate: null, PrcValidUntilDate: null, PtrNumber: null, PtrPlaceIssued: null, PtrDateIssued: null, Tin: null,
        ChapterId: TestChapters.Ncr, ChapterYear: null, ChapterPosition: null,
        EmploymentStatus: null, Company: null, Position: null, BusinessAddress: null, YearsOfPractice: null, Specialization: null, Skills: null,
        MemberType: MemberTypes.Regular, Status: MembershipStatus.Active, RenewalDueDate: null, NationalDuesReferenceNo: null,
        MembershipNo: null, CertificateNo: certificateNo, CertificateIssuedOn: issuedOn);

    private static async Task<Member> SeedAsync(TestDbContext db, string? certificateNo = null)
    {
        var member = BuildMember(certificateNo);
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<Member> SeedSubmittedAsync(TestDbContext db)
    {
        var member = BuildMember();
        member.Status = MembershipStatus.Pending;
        member.ApprovedAt = null;
        member.RenewalDueDate = null;
        member.MembershipNo = null;
        member.PrcIdVerified = true;
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static RecordPaymentRequest Payment() =>
        new(500m, "REF-001", DateOnly.FromDateTime(DateTime.UtcNow), "uploads/proof.jpg");

    [Fact]
    public async Task Update_sets_CertificateNo_when_supplied()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db);

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate("  MC0042 "));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("MC0042", (await db.Members.SingleAsync()).CertificateNo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Update_blank_CertificateNo_leaves_existing_value(string? blank)
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db, "MC0001");

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate(blank));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("MC0001", (await db.Members.SingleAsync()).CertificateNo);
    }

    [Fact]
    public async Task Update_rejects_duplicate_CertificateNo_case_insensitively()
    {
        using var db = TestDbContext.CreateInMemory();
        await SeedAsync(db, "MC0001");
        var other = await SeedAsync(db);

        var result = await new MemberService(db).UpdateAsync(other.Id, BuildUpdate("mc0001"));

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Conflict, result.ErrorType);
        Assert.Null((await db.Members.SingleAsync(m => m.Id == other.Id)).CertificateNo);
    }

    [Fact]
    public async Task Update_rejects_CertificateNo_over_32_chars()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db);

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate(new string('9', 33)));

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
    }

    [Fact]
    public async Task Approve_stores_CertificateNo()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), "MC0100"), Guid.NewGuid());

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("MC0100", (await db.Members.SingleAsync()).CertificateNo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Approve_requires_CertificateNo(string? blank)
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), blank), Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
        Assert.Equal("A Certificate No. is required to approve this application.", result.Error);
        var stored = await db.Members.SingleAsync();
        Assert.Null(stored.ApprovedAt);
        Assert.Empty(db.Payments);
    }

    [Fact]
    public async Task Approve_rejects_duplicate_CertificateNo()
    {
        using var db = TestDbContext.CreateInMemory();
        await SeedAsync(db, "MC0100");
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), "mc0100"), Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Conflict, result.ErrorType);
        Assert.Null((await db.Members.SingleAsync(m => m.Id == member.Id)).ApprovedAt);
    }

    private static DateOnly TodayManila() => MembershipDocumentRules.ManilaDate(DateTimeOffset.UtcNow)!.Value;

    [Fact]
    public async Task Update_sets_CertificateIssuedOn_and_the_DTO_exposes_it()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db);

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate(null, new DateOnly(2026, 11, 23)));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(new DateOnly(2026, 11, 23), (await new MemberService(db).GetByIdAsync(member.Id))!.CertificateIssuedOn);
    }

    [Fact]
    public async Task Update_without_an_issue_date_leaves_the_existing_one()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = BuildMember();
        member.CertificateIssuedOn = new DateOnly(2026, 1, 5);
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate(null));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(new DateOnly(2026, 1, 5), (await db.Members.SingleAsync()).CertificateIssuedOn);
    }

    [Fact]
    public async Task Update_rejects_a_future_issue_date()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db);

        var result = await new MemberService(db).UpdateAsync(member.Id, BuildUpdate(null, TodayManila().AddDays(2)));

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
        Assert.Null((await db.Members.SingleAsync()).CertificateIssuedOn);
    }

    [Fact]
    public async Task Approve_stores_the_supplied_issue_date()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), "MC0100", new DateOnly(2026, 11, 20)), Guid.NewGuid());

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(new DateOnly(2026, 11, 20), (await db.Members.SingleAsync()).CertificateIssuedOn);
    }

    [Fact]
    public async Task Approve_defaults_the_issue_date_to_today_in_Manila()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), "MC0100"), Guid.NewGuid());

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(TodayManila(), (await db.Members.SingleAsync()).CertificateIssuedOn);
    }

    [Fact]
    public async Task Approve_rejects_a_future_issue_date_and_changes_nothing()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedSubmittedAsync(db);

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0100", Payment(), "MC0100", TodayManila().AddDays(2)), Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal(ResultErrorType.Validation, result.ErrorType);
        Assert.Null((await db.Members.SingleAsync()).ApprovedAt);
        Assert.Empty(db.Payments);
    }

    [Fact]
    public async Task Reapproving_an_already_approved_member_without_CertificateNo_still_succeeds()
    {
        using var db = TestDbContext.CreateInMemory();
        var member = await SeedAsync(db); // already approved, as every migrated member is

        var result = await new MemberService(db).ApproveAsync(
            member.Id, new ApproveMemberRequest("PE0001", null), Guid.NewGuid());

        Assert.True(result.Succeeded, result.Error);
    }
}
