using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyMemberMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);

    private static LegacyMemberRow Row()
    {
        var row = new LegacyMemberRow
        {
            MembershipNo = "PE0565", JoinedOn = new DateOnly(2017, 3, 6), FullNameAsListed = "SANTOS, JUAN P.",
            LastName = "Santos", FirstName = "Juan", MiddleInitial = "P.", Suffix = "Jr.",
            Email = "juan@example.com", Mobile = "0917-0000000", HousePhone = "(02) 123-4567",
            OfficePhone = "(02) 765-4321", Fax = "", Birthdate = new DateOnly(1978, 5, 21),
            PrcLicenseNo = "9952", OtherLicenses = "ME 57419", MemberClass = "Full",
            ResidenceAddress = "195 Magsaysay, Castillejos, Zambales 2206", OfficeAddress = "Unit 1, Makati",
            Status = "", Keep = true, SourceSheet = "pspe 2010 directory", SourceRow = 2921,
        };
        return row;
    }

    [Fact]
    public void MapsCoreFields()
    {
        var userId = Guid.NewGuid();
        var chapterId = Guid.NewGuid();

        var m = LegacyMemberMapper.ToMember(Row(), userId, chapterId, Now);

        Assert.Equal(userId, m.UserId);
        Assert.Equal("Juan", m.FirstName);
        Assert.Equal("P.", m.MiddleName);
        Assert.Equal("Santos", m.LastName);
        Assert.Equal("Jr.", m.Suffix);
        Assert.Equal("SANTOS, JUAN P.", m.LegacyFullName);
        Assert.Equal("PE0565", m.MembershipNo);
        Assert.Equal("9952", m.PrcLicenseNo);
        Assert.True(m.PrcIdVerified);
        Assert.Equal(MemberTypes.Regular, m.MemberType);
        Assert.Equal(chapterId, m.ChapterId);
        Assert.Equal("195 Magsaysay, Castillejos, Zambales 2206", m.Street);
        Assert.Equal("Philippines", m.Country);
        Assert.Equal("Unit 1, Makati", m.BusinessAddress);
        Assert.Equal("Full", m.LegacyMemberClass);
        Assert.Equal(MembershipStatus.Expired, m.Status);
        Assert.Null(m.RenewalDueDate);
        Assert.False(m.HasPortalAccess);
        Assert.Equal(new DateTimeOffset(2017, 3, 6, 0, 0, 0, TimeSpan.Zero), m.SubmittedAt);
        Assert.Equal(m.SubmittedAt, m.ApprovedAt);
        Assert.Contains("Other licenses: ME 57419", m.LegacyNotes);
        Assert.Contains("Office phone: (02) 765-4321", m.LegacyNotes);
    }

    [Fact]
    public void ActiveStatusCarriesRenewalDate_DeceasedAlwaysDeactivated()
    {
        var active = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE1", FirstName = "A", LastName = "B", Status = "Active", RenewalDueDate = new DateOnly(2026, 12, 31) },
            Guid.NewGuid(), null, Now);
        Assert.Equal(MembershipStatus.Active, active.Status);
        Assert.Equal(new DateOnly(2026, 12, 31), active.RenewalDueDate);

        var deceased = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE2", FirstName = "A", LastName = "B", Status = "Active", RenewalDueDate = new DateOnly(2026, 12, 31), Deceased = true, DeceasedOn = "9/29/12" },
            Guid.NewGuid(), null, Now);
        Assert.Equal(MembershipStatus.Deactivated, deceased.Status);
        Assert.Contains("Deceased: 9/29/12", deceased.LegacyNotes);
    }

    [Fact]
    public void LongResidenceIsTruncatedIntoStreet_FullTextKeptInNotes_NoJoinDateUsesNow()
    {
        var longAddress = new string('A', 200);
        var m = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE3", FirstName = "A", LastName = "B", ResidenceAddress = longAddress },
            Guid.NewGuid(), null, Now);
        Assert.Equal(128, m.Street!.Length);
        Assert.Contains($"Residence (full): {longAddress}", m.LegacyNotes);
        Assert.Equal(Now, m.SubmittedAt);
    }

    [Fact]
    public void TwoMobileNumbers_KeepFirstAndFullTextInNotes()
    {
        var m = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE4", FirstName = "A", LastName = "B", Mobile = "0917-1234567/0918-7654321" },
            Guid.NewGuid(), null, Now);
        Assert.Equal("0917-1234567", m.MobileNumber);
        Assert.Contains("Mobile (full): 0917-1234567/0918-7654321", m.LegacyNotes);
    }

    [Fact]
    public void SingleMobile_HasNoFullMobileNote()
    {
        var m = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE5", FirstName = "A", LastName = "B", Mobile = "0917-1234567" },
            Guid.NewGuid(), null, Now);
        Assert.Equal("0917-1234567", m.MobileNumber);
        Assert.DoesNotContain("Mobile (full)", m.LegacyNotes ?? "");
    }

    [Fact]
    public void OverLongFields_AreTruncatedToColumnLimits()
    {
        string L(int n) => new('x', n);
        var m = LegacyMemberMapper.ToMember(
            new LegacyMemberRow
            {
                MembershipNo = "PE6", FirstName = L(300), LastName = L(300), MiddleInitial = L(300), Suffix = L(100),
                HousePhone = L(100), PrcLicenseNo = L(100), FullNameAsListed = L(400), MemberClass = L(100),
            },
            Guid.NewGuid(), null, Now);
        Assert.True(m.FirstName.Length <= 128);
        Assert.True(m.LastName.Length <= 128);
        Assert.True(m.MiddleName!.Length <= 128);
        Assert.True(m.Suffix!.Length <= 32);
        Assert.True(m.HousePhone!.Length <= 32);
        Assert.True(m.PrcLicenseNo!.Length <= 64);
        Assert.True(m.LegacyFullName!.Length <= 256);
        Assert.True(m.LegacyMemberClass!.Length <= 32);
    }
}
