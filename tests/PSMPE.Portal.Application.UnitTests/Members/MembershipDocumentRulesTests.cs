using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.Members.Dtos;
using PSMPE.Portal.Application.UnitTests.TestSupport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class MembershipDocumentRulesTests
{
    /// <summary>Seeds a member (active, numbered, not expired) and reads it back through the real DTO mapping.</summary>
    private static async Task<MemberDto> DtoAsync(Action<Member>? tweak = null)
    {
        using var db = TestDbContext.CreateInMemory();
        var member = new Member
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
            CertificateNo = "MC0001",
            CertificateIssuedOn = new DateOnly(2026, 11, 23),
        };
        tweak?.Invoke(member);
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (await new MemberService(db).GetByIdAsync(member.Id))!;
    }

    [Fact]
    public async Task Blockers_are_null_for_an_active_numbered_member()
    {
        var dto = await DtoAsync();

        Assert.Null(MembershipDocumentRules.IdCardBlocker(dto));
        Assert.Null(MembershipDocumentRules.CertificateBlocker(dto));
    }

    [Theory]
    [InlineData(MembershipStatus.Pending, 200)]
    [InlineData(MembershipStatus.Expired, -40)]
    [InlineData(MembershipStatus.Deactivated, 200)]
    [InlineData(MembershipStatus.Active, -40)] // still flagged Active but past renewal + grace: IsExpired is true
    public async Task Blockers_reject_anyone_who_is_not_active_and_current(MembershipStatus status, int renewalInDays)
    {
        var dto = await DtoAsync(m =>
        {
            m.Status = status;
            m.RenewalDueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(renewalInDays);
        });

        Assert.Equal("Only active members can have an ID card or certificate.", MembershipDocumentRules.IdCardBlocker(dto));
        Assert.Equal("Only active members can have an ID card or certificate.", MembershipDocumentRules.CertificateBlocker(dto));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task IdCardBlocker_requires_a_membership_number(string? number)
    {
        var dto = await DtoAsync(m => m.MembershipNo = number);

        Assert.Equal("This member has no Membership ID yet.", MembershipDocumentRules.IdCardBlocker(dto));
    }

    [Fact]
    public async Task CertificateBlocker_requires_an_issue_date()
    {
        var dto = await DtoAsync(m => m.CertificateIssuedOn = null);

        Assert.Null(MembershipDocumentRules.IdCardBlocker(dto));
        Assert.Equal("Enter the certificate issue date on the member's edit form first.", MembershipDocumentRules.CertificateBlocker(dto));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task CertificateBlocker_requires_a_certificate_number_but_the_id_card_does_not(string? number)
    {
        var dto = await DtoAsync(m => m.CertificateNo = number);

        Assert.Null(MembershipDocumentRules.IdCardBlocker(dto));
        Assert.Equal("Enter the certificate number on the member's edit form first.", MembershipDocumentRules.CertificateBlocker(dto));
    }

    [Fact]
    public async Task ClassLabel_prefers_the_legacy_class_else_regular_member()
    {
        var migrated = await DtoAsync(m => m.LegacyMemberClass = "  Associate ");
        var portal = await DtoAsync();

        Assert.Equal("Associate", MembershipDocumentRules.ClassLabel(migrated));
        Assert.Equal("Regular Member", MembershipDocumentRules.ClassLabel(portal));
    }

    [Fact]
    public async Task AddressLines_are_uppercase_and_skip_blank_parts()
    {
        var full = await DtoAsync(m =>
        {
            m.HouseNo = "12"; m.Street = "Mabini St"; m.Barangay = "San Roque";
            m.CityMunicipality = "Quezon City"; m.Province = "Metro Manila"; m.ZipCode = "1016";
        });
        var legacy = await DtoAsync(m => m.Street = "San Francisco del Monte, Quezon City 1016"); // migrated: whole address in Street
        var partial = await DtoAsync(m => { m.Province = "Cebu"; });
        var none = await DtoAsync();

        Assert.Equal(["12, MABINI ST, SAN ROQUE", "QUEZON CITY, METRO MANILA 1016"], MembershipDocumentRules.AddressLines(full));
        Assert.Equal(["SAN FRANCISCO DEL MONTE, QUEZON CITY 1016"], MembershipDocumentRules.AddressLines(legacy));
        Assert.Equal(["CEBU"], MembershipDocumentRules.AddressLines(partial));
        Assert.Empty(MembershipDocumentRules.AddressLines(none));
    }

    [Fact]
    public async Task CertificateName_is_first_last_and_suffix_in_uppercase_without_the_middle_name()
    {
        var plain = await DtoAsync(m => m.MiddleName = "Santos");
        var suffixed = await DtoAsync(m => { m.FirstName = "Juan"; m.LastName = "Dela Cruz"; m.Suffix = "Jr."; });

        Assert.Equal("JUAN DELA CRUZ", MembershipDocumentRules.CertificateName(plain));
        Assert.Equal("JUAN DELA CRUZ JR.", MembershipDocumentRules.CertificateName(suffixed));
    }

    [Fact]
    public void IdDate_formats_day_month_year_and_dash_when_missing()
    {
        Assert.Equal("07/02/2029", MembershipDocumentRules.IdDate(new DateOnly(2029, 2, 7)));
        Assert.Equal("-", MembershipDocumentRules.IdDate(null));
    }

    [Theory]
    [InlineData(1, "1st")]
    [InlineData(2, "2nd")]
    [InlineData(3, "3rd")]
    [InlineData(4, "4th")]
    [InlineData(11, "11th")]
    [InlineData(12, "12th")]
    [InlineData(13, "13th")]
    [InlineData(21, "21st")]
    [InlineData(22, "22nd")]
    [InlineData(23, "23rd")]
    [InlineData(31, "31st")]
    public void OrdinalIssueDate_uses_the_right_suffix(int day, string ordinal)
    {
        var issued = new DateOnly(2026, 12, day);

        Assert.Equal($"Issued this {ordinal} day of December, 2026", MembershipDocumentRules.OrdinalIssueDate(issued));
    }

    [Fact]
    public void ManilaDate_uses_the_Philippine_calendar_day()
    {
        // 20:00 UTC on 23 Nov is already 24 Nov in Manila (UTC+8, no DST) - the day an admin would expect as "today".
        var instant = new DateTimeOffset(2026, 11, 23, 20, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 11, 24), MembershipDocumentRules.ManilaDate(instant));
        Assert.Null(MembershipDocumentRules.ManilaDate(null));
    }
}
